// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// ".splat": a headerless array of 32-byte records.
    ///   bytes  0..11  position, 3 x float32
    ///   bytes 12..23  scale, 3 x float32, linear
    ///   bytes 24..27  colour r, g, b and alpha, 4 x uint8 (colour = 0.5 + C0 * dc, alpha linear)
    ///   bytes 28..31  rotation w, x, y, z as uint8, value = (byte - 128) / 128
    /// Degree-0 colour only. There is no magic number, so detection is by extension plus a
    /// plausibility test of the first records.
    /// </summary>
    public sealed class SplatLoader : ISplatLoader
    {
        public const int Stride = 32;
        public string Name { get { return ".splat"; } }
        public string[] Extensions { get { return new[] { ".splat" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            bool ext = fileName.EndsWith(".splat", StringComparison.OrdinalIgnoreCase);
            if (!ext) return 0;
            return 60;
        }

        /// <summary>Records read at a time from a storage that can be read in pieces.</summary>
        const int PieceRecords = 1 << 16;

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            // a storage that can be read in pieces (a download in a browser) is not copied whole: the frame is filled piece by piece
            var pieces = storage as ISplatStreamStorage;
            long length = pieces != null ? pieces.MainLength : 0;
            byte[] d = pieces != null ? null : storage.ReadMain();
            if (d != null) length = d.Length;
            if (length < Stride) throw new SplatFormatException(".splat: the file is smaller than one 32-byte record.");
            if (length / Stride > int.MaxValue) throw new SplatFormatException(".splat: too many records.");
            int n = (int)(length / Stride);
            SplatLoaderRegistry.CheckCount(".splat", n, Stride, length, options);
            string notes = length % Stride != 0 ? (length % Stride) + " trailing bytes ignored" : "";
            // read in pieces: a still scene is packed straight from the bytes, the whole frame is built only when asked for
            if (d == null) return new DirectSource(pieces, n, Name, notes);
            var f = new GaussianFrame(n, 0);
            Decode(d, 0, f, 0, n);
            int repaired = f.Sanitize();
            var src = new StaticGaussianSource(f, Name, notes);
            src.Info.RepairedCount = repaired;
            return src;
        }

        // records [first, first + count) of a storage read in pieces, one piece frame at a time
        static void ForPieces(ISplatStreamStorage storage, int n, Action<GaussianFrame, int> body)
        {
            var buf = new byte[Math.Min(PieceRecords, n) * Stride];
            GaussianFrame piece = null;
            using (System.IO.Stream s = storage.OpenMain())
                for (int first = 0; first < n; first += PieceRecords)
                {
                    int count = Math.Min(PieceRecords, n - first), want = count * Stride, got = 0;
                    while (got < want)
                    {
                        int r = s.Read(buf, got, want - got);
                        if (r <= 0) throw new SplatFormatException(".splat: the file ended early.");
                        got += r;
                    }
                    if (piece == null || piece.Count != count) piece = new GaussianFrame(count, 0);
                    Decode(buf, 0, piece, 0, count);
                    body(piece, first);
                }
        }

        /// <summary>
        /// A .splat read in pieces (a download in a browser): packed straight into the layout the renderer uploads, so the
        /// whole frame (56 bytes per gaussian; 343 MB for 6.1M) is never held next to the packing. Same packing as Pack of
        /// the frame (SplatPacking.Placed).
        /// </summary>
        sealed class DirectSource : IGaussianSource, IDirectPackSource
        {
            readonly ISplatStreamStorage _storage;
            readonly int _n;
            GaussianFrame _frame;
            public GaussianSourceInfo Info { get; private set; }

            public DirectSource(ISplatStreamStorage storage, int n, string format, string notes)
            {
                _storage = storage; _n = n;
                Info = new GaussianSourceInfo { Format = format, FrameCount = 1, FrameRate = 0, MaxCount = n, ShDegree = 0, Notes = notes };
            }

            public GaussianFrame OpenFrame(double timeSeconds)
            {
                if (_frame != null) return _frame;
                var f = new GaussianFrame(_n, 0);
                ForPieces(_storage, _n, (piece, first) =>
                {
                    Array.Copy(piece.Positions, 0, f.Positions, (long)first * 3, piece.Count * 3);
                    Array.Copy(piece.Scales, 0, f.Scales, (long)first * 3, piece.Count * 3);
                    Array.Copy(piece.Rotations, 0, f.Rotations, (long)first * 4, piece.Count * 4);
                    Array.Copy(piece.Opacities, 0, f.Opacities, first, piece.Count);
                    Array.Copy(piece.ShDc, 0, f.ShDc, (long)first * 3, piece.Count * 3);
                });
                Info.RepairedCount = f.Sanitize();
                return _frame = f;
            }

            public SplatPacking PackDirect(int width, int maxTextureSize, int maxShDegree, float bandTolerance, int maxShPages, int maxCount, out GaussianFrame centres)
            {
                // first read: the sanitised centres, which give the layout and the spatial order; second read: every row into its slot
                var c = new GaussianFrame { Count = _n, ShDegree = 0, Positions = new float[(long)_n * 3] };
                long t0 = SplatLoadProfile.Now;
                ForPieces(_storage, _n, (piece, first) => { piece.Sanitize(); Array.Copy(piece.Positions, 0, c.Positions, (long)first * 3, piece.Count * 3); });
                SplatLoadProfile.Mark(SplatLoadProfile.Stage.Centres, t0);
                var packer = new SplatPacking.Placed(c, 0, null, width, maxTextureSize, maxShDegree, maxShPages, maxCount, SplatPacking.SpatialDirect);
                int repaired = 0;
                t0 = SplatLoadProfile.Now;
                ForPieces(_storage, _n, (piece, first) => { repaired += piece.Sanitize(); packer.Add(piece, first); });
                SplatLoadProfile.Mark(SplatLoadProfile.Stage.Rows, t0);
                Info.RepairedCount = repaired;
                centres = c;
                return packer.Finish();
            }

            public void Dispose() { }
        }

        // records [first, first + count) of the file, starting at byte offset 'at' of d
        static void Decode(byte[] d, int at, GaussianFrame f, int first, int count)
        {
            for (int k = 0; k < count; k++)
            {
                int i = first + k, o = at + k * Stride, p = i * 3, q = i * 4;
                f.Positions[p] = Bits.F32(d, o); f.Positions[p + 1] = Bits.F32(d, o + 4); f.Positions[p + 2] = Bits.F32(d, o + 8);
                f.Scales[p] = Bits.F32(d, o + 12); f.Scales[p + 1] = Bits.F32(d, o + 16); f.Scales[p + 2] = Bits.F32(d, o + 20);
                f.ShDc[p] = (d[o + 24] / 255f - 0.5f) / GaussianFrame.ShC0;
                f.ShDc[p + 1] = (d[o + 25] / 255f - 0.5f) / GaussianFrame.ShC0;
                f.ShDc[p + 2] = (d[o + 26] / 255f - 0.5f) / GaussianFrame.ShC0;
                f.Opacities[i] = d[o + 27] / 255f;
                f.Rotations[q + 3] = (d[o + 28] - 128) / 128f;
                f.Rotations[q] = (d[o + 29] - 128) / 128f;
                f.Rotations[q + 1] = (d[o + 30] - 128) / 128f;
                f.Rotations[q + 2] = (d[o + 31] - 128) / 128f;
            }
        }
    }
}
