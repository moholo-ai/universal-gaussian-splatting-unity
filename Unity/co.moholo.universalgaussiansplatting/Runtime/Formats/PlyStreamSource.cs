// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// A binary 3DGS PLY read from a stream in pieces: the file is never in memory whole, so files larger than 2 GB open.
    /// Opening reads and checks only the header; the rows are read when the frame or the packing is asked for, in pieces of
    /// at most <see cref="SplatParallel.Chunk"/> rows on several threads, each with its own stream.
    ///
    /// The frame equals the one PlyLoader builds from the whole file (the same conversions, then the same
    /// <see cref="GaussianFrame.Sanitize"/>). <see cref="PackDirect"/> writes the renderer's packing without building the
    /// frame: every piece is converted and sanitised as a small frame and packed at once, so the memory needed is that of the
    /// packing plus one piece per thread. That packing holds its texels in unmanaged memory (SplatPacking.Native), which the
    /// renderer frees after the upload.
    /// RepairedCount in <see cref="Info"/> is known once the rows were read (after OpenFrame or PackDirect).
    /// </summary>
    public sealed unsafe class PlyStreamSource : IGaussianSource, IDirectPackSource
    {
        readonly ISplatStreamStorage _storage;
        readonly long _start;        // byte offset of the first vertex row
        readonly int _rowSize, _count, _degree, _keep;
        readonly bool _be, _hasScale, _hasRot, _hasDc, _hasRgb, _rgbBytes;
        readonly int _cx, _cy, _cz, _cs0, _cs1, _cs2, _cr0, _cr1, _cr2, _cr3, _co, _cd0, _cd1, _cd2, _cred, _cgreen, _cblue;
        readonly int[] _restCols;
        readonly int[] _restOff;                // byte offset of every kept SH coefficient inside a row (fast path)
        readonly bool _fast;                    // every property read is a little-endian float on a little-endian machine
        readonly int[] _offset;                 // byte offset of every property inside a row
        readonly PlyHeader.Scalar[] _type;
        readonly object _lock = new object();
        GaussianFrame _frame;

        public GaussianSourceInfo Info { get; private set; }

        /// <summary>Rows per piece (at most SplatParallel.Chunk, so that sanitising a piece stays on its thread). For tests.</summary>
        public static int PieceRows = SplatParallel.Chunk;

        /// <summary>
        /// Opens the file when it is a binary PLY whose gaussians can be read in pieces, or returns null when the whole-file
        /// loader must take it (ASCII, the compressed layout, list elements before the gaussians). Errors in the header are
        /// the whole-file loader's errors, word for word.
        /// </summary>
        public static PlyStreamSource TryOpen(ISplatStreamStorage storage, string formatName, SplatLoadOptions options)
        {
            long length = storage.MainLength;
            // the header parser looks at most 1 MiB deep; a little more covers the line that crosses that mark
            byte[] head = SplatLoaderRegistry.ReadHead(storage, (1 << 20) + 65536);
            PlyHeader h;
            try { h = PlyHeader.Parse(head); }
            catch (SplatFormatException) { if (head.Length < length) return null; throw; }
            if (h.Format == PlyHeader.Encoding.Ascii || CompressedPly.IsCompressed(h)) return null;
            PlyHeader.Element ve = h.Find("vertex");
            if (ve == null) throw new SplatFormatException("PLY: no 'vertex' element; this is not a gaussian-splat PLY.");
            SplatLoaderRegistry.CheckCount("PLY", ve.Count, Math.Max(1, ve.RowSize), length - h.BodyOffset, options);
            if (ve.RowSize < 0) throw new SplatFormatException("PLY: element '" + ve.Name + "' has list properties, which a gaussian element cannot have.");
            long off = h.BodyOffset;
            foreach (var e in h.Elements)
            {
                if (e == ve) break;
                if (e.RowSize < 0) return null; // list rows must be walked: the whole-file loader does that
                if (e.RowSize > 0)
                {
                    if (e.Count > (length - off) / e.RowSize) throw new SplatFormatException("PLY: element '" + e.Name + "' runs past the end of the file (truncated).");
                    off += e.Count * e.RowSize;
                }
                if (off > length) throw new SplatFormatException("PLY: element '" + e.Name + "' runs past the end of the file (truncated).");
            }
            if (ve.RowSize > 0 && ve.Count > (length - off) / ve.RowSize)
                throw new SplatFormatException("PLY: element '" + ve.Name + "' declares " + ve.Count + " rows but the file holds only " +
                    ((length - off) / Math.Max(1, ve.RowSize)) + " (file truncated).");
            return new PlyStreamSource(storage, h, ve, off, formatName, options);
        }

        static int Column(PlyHeader.Element e, string name)
        {
            for (int i = 0; i < e.Properties.Count; i++) if (e.Properties[i].Name == name && !e.Properties[i].IsList) return i;
            return -1;
        }

        PlyStreamSource(ISplatStreamStorage storage, PlyHeader h, PlyHeader.Element ve, long start, string formatName, SplatLoadOptions options)
        {
            _storage = storage; _start = start; _rowSize = ve.RowSize; _count = (int)ve.Count;
            _be = h.Format == PlyHeader.Encoding.BinaryBigEndian;
            _offset = new int[ve.Properties.Count]; _type = new PlyHeader.Scalar[ve.Properties.Count];
            for (int i = 0; i < _offset.Length; i++) { _offset[i] = ve.Properties[i].Offset; _type[i] = ve.Properties[i].Type; }
            _cx = Column(ve, "x"); _cy = Column(ve, "y"); _cz = Column(ve, "z");
            if (_cx < 0 || _cy < 0 || _cz < 0) throw new SplatFormatException("PLY: the vertex element has no x/y/z properties.");
            _cs0 = Column(ve, "scale_0"); _cs1 = Column(ve, "scale_1"); _cs2 = Column(ve, "scale_2");
            _cr0 = Column(ve, "rot_0"); _cr1 = Column(ve, "rot_1"); _cr2 = Column(ve, "rot_2"); _cr3 = Column(ve, "rot_3");
            _co = Column(ve, "opacity");
            _cd0 = Column(ve, "f_dc_0"); _cd1 = Column(ve, "f_dc_1"); _cd2 = Column(ve, "f_dc_2");
            _cred = Column(ve, "red"); _cgreen = Column(ve, "green"); _cblue = Column(ve, "blue");
            _hasScale = _cs0 >= 0 && _cs1 >= 0;
            _hasRot = _cr0 >= 0 && _cr1 >= 0 && _cr2 >= 0 && _cr3 >= 0;
            _hasDc = _cd0 >= 0 && _cd1 >= 0 && _cd2 >= 0;
            _hasRgb = _cred >= 0 && _cgreen >= 0 && _cblue >= 0;
            _rgbBytes = _hasRgb && ve.Properties[_cred].Type == PlyHeader.Scalar.U8;
            bool isGaussian = _hasScale && _hasRot;
            int restProps = 0;
            while (Column(ve, "f_rest_" + restProps) >= 0) restProps++;
            int fileRest = restProps / 3;
            int fileDegree = restProps > 0 ? (fileRest >= 15 ? 3 : fileRest >= 8 ? 2 : fileRest >= 3 ? 1 : 0) : 0;
            _degree = Math.Min(fileDegree, Math.Max(0, options.MaxShDegree));
            _keep = GaussianFrame.RestCoeffCount(_degree);
            _restCols = new int[_keep * 3];
            for (int k = 0; k < _keep; k++)
                for (int c = 0; c < 3; c++)
                    _restCols[k * 3 + c] = Column(ve, "f_rest_" + (c * fileRest + k));
            // the common layout (every property read is a 32-bit float, little endian) is read straight from the row
            _restOff = new int[_restCols.Length];
            bool fast = !_be && BitConverter.IsLittleEndian && _hasScale && _cs2 >= 0 && _hasRot && _co >= 0 && _hasDc;
            foreach (int col in new[] { _cx, _cy, _cz, _cs0, _cs1, _cs2, _cr0, _cr1, _cr2, _cr3, _co, _cd0, _cd1, _cd2 })
                if (col < 0 || _type[col] != PlyHeader.Scalar.F32) fast = false;
            for (int k = 0; k < _restCols.Length; k++)
            {
                if (_restCols[k] < 0 || _type[_restCols[k]] != PlyHeader.Scalar.F32) { fast = false; break; }
                _restOff[k] = _offset[_restCols[k]];
            }
            _fast = fast;
            string notes = h.Format.ToString() + (isGaussian ? "" : "; point cloud shown as isotropic splats");
            Info = new GaussianSourceInfo { Format = isGaussian ? formatName : "PLY point cloud", FrameCount = 1, FrameRate = 0, MaxCount = _count, ShDegree = _degree, Notes = notes };
        }

        float F(byte[] d, int row, int column)
        {
            int o = row + _offset[column];
            PlyHeader.Scalar t = _type[column];
            if (t == PlyHeader.Scalar.F32 && !_be) return Bits.F32(d, o);
            return (float)PlyHeader.ReadScalar(d, o, t, _be);
        }

        // one row (at byte o of d) into gaussian i of f: the conversions of PlyLoader, value for value
        void Convert(byte[] d, int o, GaussianFrame f, int i)
        {
            if (_fast) { fixed (byte* b = d) ConvertFloats(b + o, f, i); return; }
            long p = (long)i * 3, q = (long)i * 4;
            f.Positions[p] = F(d, o, _cx); f.Positions[p + 1] = F(d, o, _cy); f.Positions[p + 2] = F(d, o, _cz);
            if (_hasScale)
            {
                f.Scales[p] = (float)Math.Exp(F(d, o, _cs0));
                f.Scales[p + 1] = (float)Math.Exp(F(d, o, _cs1));
                f.Scales[p + 2] = _cs2 >= 0 ? (float)Math.Exp(F(d, o, _cs2)) : 1e-6f;
            }
            else { f.Scales[p] = f.Scales[p + 1] = f.Scales[p + 2] = 0.01f; }
            if (_hasRot)
            {
                f.Rotations[q + 3] = F(d, o, _cr0);
                f.Rotations[q] = F(d, o, _cr1); f.Rotations[q + 1] = F(d, o, _cr2); f.Rotations[q + 2] = F(d, o, _cr3);
            }
            else f.Rotations[q + 3] = 1f;
            f.Opacities[i] = _co >= 0 ? Bits.Sigmoid(F(d, o, _co)) : 1f;
            if (_hasDc)
            {
                f.ShDc[p] = F(d, o, _cd0); f.ShDc[p + 1] = F(d, o, _cd1); f.ShDc[p + 2] = F(d, o, _cd2);
            }
            else if (_hasRgb)
            {
                float div = _rgbBytes ? 255f : 1f;
                f.ShDc[p] = (F(d, o, _cred) / div - 0.5f) / GaussianFrame.ShC0;
                f.ShDc[p + 1] = (F(d, o, _cgreen) / div - 0.5f) / GaussianFrame.ShC0;
                f.ShDc[p + 2] = (F(d, o, _cblue) / div - 0.5f) / GaussianFrame.ShC0;
            }
            if (_keep > 0)
            {
                long r = (long)i * _keep * 3;
                for (int k = 0; k < _keep * 3; k++) f.ShRest[r + k] = F(d, o, _restCols[k]);
            }
        }

        // Convert for rows of little-endian floats only (_fast): the same values, read without per-property type checks
        void ConvertFloats(byte* row, GaussianFrame f, int i)
        {
            int[] off = _offset;
            long p = (long)i * 3, q = (long)i * 4;
            float[] pos = f.Positions, sc = f.Scales, rot = f.Rotations, dc = f.ShDc;
            pos[p] = *(float*)(row + off[_cx]); pos[p + 1] = *(float*)(row + off[_cy]); pos[p + 2] = *(float*)(row + off[_cz]);
            sc[p] = (float)Math.Exp(*(float*)(row + off[_cs0]));
            sc[p + 1] = (float)Math.Exp(*(float*)(row + off[_cs1]));
            sc[p + 2] = (float)Math.Exp(*(float*)(row + off[_cs2]));
            rot[q + 3] = *(float*)(row + off[_cr0]);
            rot[q] = *(float*)(row + off[_cr1]); rot[q + 1] = *(float*)(row + off[_cr2]); rot[q + 2] = *(float*)(row + off[_cr3]);
            f.Opacities[i] = Bits.Sigmoid(*(float*)(row + off[_co]));
            dc[p] = *(float*)(row + off[_cd0]); dc[p + 1] = *(float*)(row + off[_cd1]); dc[p + 2] = *(float*)(row + off[_cd2]);
            int n = _restOff.Length;
            if (n > 0)
            {
                float[] rest = f.ShRest; int[] ro = _restOff;
                long r = (long)i * n;
                for (int k = 0; k < n; k++) rest[r + k] = *(float*)(row + ro[k]);
            }
        }

        sealed class Worker
        {
            public Stream Stream; public byte[] Buffer; public GaussianFrame Piece;
        }

        /// <summary>Calls body(worker, first row, rows) for every piece, the rows already in worker.Buffer.</summary>
        void ForPieces(Action<Worker, int, int> body)
        {
            // pieces of about 512 KB (at least 4096 rows, at most 16 MB): a piece's row buffer and its small frame then stay in
            // the cache between reading, converting, sanitising and packing (32768-row pieces of SH3 rows were 16 MB per thread,
            // a third slower); a file with very wide rows still reads in bounded buffers
            int rowsForBytes = Math.Max(4096, (512 << 10) / Math.Max(1, _rowSize));
            int pieceRows = Math.Max(1, Math.Min(Math.Min(Math.Min(PieceRows, SplatParallel.Chunk), rowsForBytes), (16 << 20) / Math.Max(1, _rowSize)));
            int pieces = (int)(((long)_count + pieceRows - 1) / pieceRows);
            if (pieces == 0) return;
            var opened = new List<Stream>();
            Func<Worker> make = () =>
            {
                Stream s = _storage.OpenMain();
                lock (opened) opened.Add(s);
                return new Worker { Stream = s, Buffer = new byte[(long)Math.Min(pieceRows, _count) * _rowSize] };
            };
            Action<Worker, int> run = (w, c) =>
            {
                int first = c * pieceRows, rows = Math.Min(pieceRows, _count - first);
                SplatLoaderRegistry.ReadFully(w.Stream, _start + (long)first * _rowSize, w.Buffer, 0, rows * _rowSize);
                body(w, first, rows);
            };
            try
            {
                int threads = Math.Min(DepthSorter.MaxThreads, pieces);
                if (threads <= 1)
                {
                    Worker w = make();
                    for (int c = 0; c < pieces; c++) run(w, c);
                }
                else
                {
                    try
                    {
                        Parallel.For(0, pieces, new ParallelOptions { MaxDegreeOfParallelism = threads }, make,
                            (c, state, w) => { run(w, (int)c); return w; }, w => { });
                    }
                    catch (AggregateException e)
                    {
                        Exception inner = e.Flatten().InnerException;
                        if (inner != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
                        throw;
                    }
                }
            }
            finally
            {
                lock (opened) foreach (Stream s in opened) { try { s.Dispose(); } catch (Exception) { } }
            }
        }

        public GaussianFrame OpenFrame(double timeSeconds)
        {
            lock (_lock)
            {
                if (_frame != null) return _frame;
                var f = new GaussianFrame(_count, _degree);
                ForPieces((w, first, rows) => { for (int r = 0; r < rows; r++) Convert(w.Buffer, r * _rowSize, f, first + r); });
                Info.RepairedCount = f.Sanitize();
                _frame = f;
                return f;
            }
        }

        /// <summary>
        /// How PackDirect packs: true = the centres (and SH degrees) are read first and every row is packed straight into its
        /// final slot (SplatPacking.Placed); false = the rows are packed in file order and moved into their final places
        /// after (SplatPacking.Incremental). The same packing either way. Null (default) = placed for files with SH bands
        /// (moving their SH texels after costs more than the first read), file order without (Windows Mono player, 6.1M SH0:
        /// the first read and the scattered writes cost more than the move: 0.46-0.52 s placed against 0.43-0.48 s).
        /// </summary>
        public static bool? PackPlaced;

        public SplatPacking PackDirect(int width, int maxTextureSize, int maxShDegree, float bandTolerance, int maxShPages, int maxCount, out GaussianFrame centres)
        {
            if (!(PackPlaced ?? _degree > 0)) return PackInFileOrder(width, maxTextureSize, maxShDegree, bandTolerance, maxShPages, maxCount, out centres);
            var c = new GaussianFrame { Count = _count, ShDegree = 0, Positions = new float[(long)_count * 3] };
            // first read: the centres (sanitised as the frame's) and, with band detection, every gaussian's SH degree. With them the
            // final layout and the spatial order are known, and the second read packs each row straight into its final slot.
            bool detect = bandTolerance >= 0f && _degree > 0;
            byte[] degrees = detect ? new byte[_count] : null;
            int lower = 0;
            long t0 = SplatLoadProfile.Now;
            ForPieces((w, first, rows) =>
            {
                bool low = false;
                fixed (byte* b = w.Buffer)
                    for (int r = 0; r < rows; r++)
                    {
                        int o = r * _rowSize; byte* row = b + o;
                        long p = (long)(first + r) * 3;
                        float x, y, z;
                        if (_fast) { x = *(float*)(row + _offset[_cx]); y = *(float*)(row + _offset[_cy]); z = *(float*)(row + _offset[_cz]); }
                        else { x = F(w.Buffer, o, _cx); y = F(w.Buffer, o, _cy); z = F(w.Buffer, o, _cz); }
                        c.Positions[p] = Finite(x); c.Positions[p + 1] = Finite(y); c.Positions[p + 2] = Finite(z);
                        if (!detect) continue;
                        // GaussianFrame.DetectShDegrees on the sanitised coefficients (not finite = 0)
                        int d = _degree;
                        for (; d > 0; d--)
                        {
                            int from = GaussianFrame.RestCoeffCount(d - 1) * 3, to = GaussianFrame.RestCoeffCount(d) * 3; bool used = false;
                            for (int k = from; k < to; k++)
                            {
                                float v = _fast ? *(float*)(row + _restOff[k]) : F(w.Buffer, o, _restCols[k]);
                                if (!float.IsInfinity(v) && (v > bandTolerance || v < -bandTolerance)) { used = true; break; }
                            }
                            if (used) break;
                        }
                        degrees[first + r] = (byte)d;
                        if (d < _degree) low = true;
                    }
                if (low) System.Threading.Interlocked.Exchange(ref lower, 1);
            });
            SplatLoadProfile.Mark(SplatLoadProfile.Stage.Centres, t0);
            var packer = new SplatPacking.Placed(c, _degree, lower != 0 ? degrees : null, width, maxTextureSize, maxShDegree, maxShPages, maxCount, SplatPacking.SpatialDirect);
            int repaired = 0;
            t0 = SplatLoadProfile.Now;
            ForPieces((w, first, rows) =>
            {
                // a piece is a small frame of its own: converted, sanitised and packed like the whole frame would be
                if (w.Piece == null || w.Piece.Count != rows) w.Piece = new GaussianFrame(rows, _degree);
                GaussianFrame piece = w.Piece;
                if (!_hasRot) Array.Clear(piece.Rotations, 0, piece.Rotations.Length);
                if (!_hasDc && !_hasRgb) Array.Clear(piece.ShDc, 0, piece.ShDc.Length);
                for (int r = 0; r < rows; r++) Convert(w.Buffer, r * _rowSize, piece, r);
                int bad = piece.Sanitize();
                if (bad != 0) System.Threading.Interlocked.Add(ref repaired, bad);
                packer.Add(piece, first);
            });
            SplatLoadProfile.Mark(SplatLoadProfile.Stage.Rows, t0);
            Info.RepairedCount = repaired;
            centres = c;
            return packer.Finish();
        }

        SplatPacking PackInFileOrder(int width, int maxTextureSize, int maxShDegree, float bandTolerance, int maxShPages, int maxCount, out GaussianFrame centres)
        {
            var c = new GaussianFrame { Count = _count, ShDegree = 0, Positions = new float[(long)_count * 3] };
            var packer = new SplatPacking.Incremental(_count, _degree, width, maxTextureSize, maxShDegree, bandTolerance, maxShPages, maxCount, true, SplatPacking.SpatialDirect);
            int repaired = 0;
            long t0 = SplatLoadProfile.Now;
            ForPieces((w, first, rows) =>
            {
                if (w.Piece == null || w.Piece.Count != rows) w.Piece = new GaussianFrame(rows, _degree);
                GaussianFrame piece = w.Piece;
                if (!_hasRot) Array.Clear(piece.Rotations, 0, piece.Rotations.Length);
                if (!_hasDc && !_hasRgb) Array.Clear(piece.ShDc, 0, piece.ShDc.Length);
                for (int r = 0; r < rows; r++) Convert(w.Buffer, r * _rowSize, piece, r);
                int bad = piece.Sanitize();
                if (bad != 0) System.Threading.Interlocked.Add(ref repaired, bad);
                Array.Copy(piece.Positions, 0, c.Positions, (long)first * 3, (long)rows * 3);
                packer.Add(piece, first);
            });
            SplatLoadProfile.Mark(SplatLoadProfile.Stage.Rows, t0);
            Info.RepairedCount = repaired;
            centres = c;
            return packer.Finish(c, true);
        }

        static float Finite(float v) { return float.IsNaN(v) || float.IsInfinity(v) ? 0f : v; }

        public void Dispose() { lock (_lock) _frame = null; }
    }
}
