// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>A parsed PLY header: elements, their properties and where the body starts.</summary>
    public sealed class PlyHeader
    {
        public enum Encoding { Ascii, BinaryLittleEndian, BinaryBigEndian }
        public enum Scalar { I8, U8, I16, U16, I32, U32, F32, F64 }

        public sealed class Property
        {
            public string Name;
            public Scalar Type;
            public bool IsList;
            public Scalar ListCountType;
            public int Offset; // byte offset inside a fixed-size row; -1 when the element has lists
        }

        public sealed class Element
        {
            public string Name;
            public long Count;
            public readonly List<Property> Properties = new List<Property>();
            public int RowSize; // bytes per row for binary bodies; -1 when the element has lists
            public Property Find(string name)
            {
                for (int i = 0; i < Properties.Count; i++) if (Properties[i].Name == name) return Properties[i];
                return null;
            }
        }

        public Encoding Format;
        public readonly List<Element> Elements = new List<Element>();
        public readonly List<string> Comments = new List<string>();
        public int BodyOffset;

        public Element Find(string name)
        {
            for (int i = 0; i < Elements.Count; i++) if (Elements[i].Name == name) return Elements[i];
            return null;
        }

        public static int SizeOf(Scalar t)
        {
            switch (t)
            {
                case Scalar.I8: case Scalar.U8: return 1;
                case Scalar.I16: case Scalar.U16: return 2;
                case Scalar.I32: case Scalar.U32: case Scalar.F32: return 4;
                default: return 8;
            }
        }

        static bool TryScalar(string s, out Scalar t)
        {
            switch (s)
            {
                case "char": case "int8": t = Scalar.I8; return true;
                case "uchar": case "uint8": t = Scalar.U8; return true;
                case "short": case "int16": t = Scalar.I16; return true;
                case "ushort": case "uint16": t = Scalar.U16; return true;
                case "int": case "int32": t = Scalar.I32; return true;
                case "uint": case "uint32": t = Scalar.U32; return true;
                case "float": case "float32": t = Scalar.F32; return true;
                case "double": case "float64": t = Scalar.F64; return true;
            }
            t = Scalar.U8; return false;
        }

        public static bool LooksLikePly(byte[] d, int n)
        {
            return n >= 4 && d[0] == (byte)'p' && d[1] == (byte)'l' && d[2] == (byte)'y' && (d[3] == (byte)'\n' || d[3] == (byte)'\r');
        }

        public static PlyHeader Parse(byte[] data)
        {
            if (!LooksLikePly(data, data.Length)) throw new SplatFormatException("PLY: the file does not start with 'ply'.");
            var h = new PlyHeader();
            int pos = 0; bool gotFormat = false, ended = false;
            Element cur = null;
            const int MaxHeader = 1 << 20;
            while (pos < data.Length && pos < MaxHeader)
            {
                int lineStart = pos;
                while (pos < data.Length && data[pos] != (byte)'\n') pos++;
                if (pos >= data.Length) break;
                int lineEnd = pos; pos++;
                if (lineEnd > lineStart && data[lineEnd - 1] == (byte)'\r') lineEnd--;
                string line = System.Text.Encoding.ASCII.GetString(data, lineStart, lineEnd - lineStart).Trim();
                if (line.Length == 0 || line == "ply") continue;
                if (line == "end_header") { ended = true; break; }
                string[] tok = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                switch (tok[0])
                {
                    case "format":
                        if (tok.Length < 2) throw new SplatFormatException("PLY: malformed 'format' line.");
                        if (tok[1] == "ascii") h.Format = Encoding.Ascii;
                        else if (tok[1] == "binary_little_endian") h.Format = Encoding.BinaryLittleEndian;
                        else if (tok[1] == "binary_big_endian") h.Format = Encoding.BinaryBigEndian;
                        else throw new SplatFormatException("PLY: unknown format '" + tok[1] + "'.");
                        gotFormat = true; break;
                    case "comment": case "obj_info":
                        h.Comments.Add(line); break;
                    case "element":
                        {
                            long count;
                            if (tok.Length < 3 || !long.TryParse(tok[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 0)
                                throw new SplatFormatException("PLY: malformed 'element' line: " + line);
                            cur = new Element { Name = tok[1], Count = count };
                            h.Elements.Add(cur);
                            if (h.Elements.Count > 64) throw new SplatFormatException("PLY: too many elements.");
                            break;
                        }
                    case "property":
                        {
                            if (cur == null) throw new SplatFormatException("PLY: 'property' before any 'element'.");
                            var p = new Property();
                            if (tok.Length >= 5 && tok[1] == "list")
                            {
                                if (!TryScalar(tok[2], out p.ListCountType) || !TryScalar(tok[3], out p.Type))
                                    throw new SplatFormatException("PLY: unknown list type in: " + line);
                                p.IsList = true; p.Name = tok[4];
                            }
                            else if (tok.Length >= 3)
                            {
                                if (!TryScalar(tok[1], out p.Type)) throw new SplatFormatException("PLY: unknown property type '" + tok[1] + "'.");
                                p.Name = tok[2];
                            }
                            else throw new SplatFormatException("PLY: malformed 'property' line: " + line);
                            cur.Properties.Add(p);
                            if (cur.Properties.Count > 4096) throw new SplatFormatException("PLY: too many properties.");
                            break;
                        }
                    default: break; // unknown header keywords are ignored
                }
            }
            if (!ended) throw new SplatFormatException("PLY: no 'end_header' found (file truncated or not a PLY).");
            if (!gotFormat) throw new SplatFormatException("PLY: no 'format' line.");
            h.BodyOffset = pos;
            foreach (var e in h.Elements)
            {
                int off = 0; bool lists = false;
                foreach (var p in e.Properties)
                {
                    if (p.IsList) { lists = true; p.Offset = -1; continue; }
                    p.Offset = off; off += SizeOf(p.Type);
                }
                e.RowSize = lists ? -1 : off;
                if (lists) foreach (var p in e.Properties) p.Offset = -1;
            }
            return h;
        }

        /// <summary>Byte offset of a binary element's first row; throws if an earlier element has lists that must be walked.</summary>
        public long BinaryOffsetOf(Element target, byte[] data)
        {
            long off = BodyOffset;
            foreach (var e in Elements)
            {
                if (e == target) return off;
                if (e.RowSize > 0)
                {
                    // compare before multiplying: a hostile count must not wrap the offset
                    if (e.Count > (data.Length - off) / e.RowSize) throw new SplatFormatException("PLY: element '" + e.Name + "' runs past the end of the file (truncated).");
                    off += e.Count * e.RowSize;
                }
                else if (e.RowSize == 0) { }
                else off = SkipListElement(e, data, off);
                if (off > data.Length) throw new SplatFormatException("PLY: element '" + e.Name + "' runs past the end of the file (truncated).");
            }
            throw new SplatFormatException("PLY: element not found.");
        }

        long SkipListElement(Element e, byte[] data, long off)
        {
            bool be = Format == Encoding.BinaryBigEndian;
            for (long r = 0; r < e.Count; r++)
            {
                foreach (var p in e.Properties)
                {
                    if (!p.IsList) { off += SizeOf(p.Type); continue; }
                    int cs = SizeOf(p.ListCountType);
                    if (off + cs > data.Length) throw new SplatFormatException("PLY: list runs past the end of the file (truncated).");
                    long n = (long)ReadScalar(data, (int)off, p.ListCountType, be);
                    if (n < 0) throw new SplatFormatException("PLY: negative list length.");
                    off += cs + n * SizeOf(p.Type);
                }
                if (off > data.Length) throw new SplatFormatException("PLY: list runs past the end of the file (truncated).");
            }
            return off;
        }

        public static double ReadScalar(byte[] d, int o, Scalar t, bool bigEndian)
        {
            switch (t)
            {
                case Scalar.I8: return (sbyte)d[o];
                case Scalar.U8: return d[o];
                case Scalar.I16: return (short)(bigEndian ? (d[o] << 8 | d[o + 1]) : (d[o] | d[o + 1] << 8));
                case Scalar.U16: return (ushort)(bigEndian ? (d[o] << 8 | d[o + 1]) : (d[o] | d[o + 1] << 8));
                case Scalar.I32: return (int)U32(d, o, bigEndian);
                case Scalar.U32: return U32(d, o, bigEndian);
                case Scalar.F32: return Bits.ToSingle(U32(d, o, bigEndian));
                default:
                    {
                        ulong a = U32(d, o, bigEndian), b = U32(d, o + 4, bigEndian);
                        ulong v = bigEndian ? (a << 32 | b) : (b << 32 | a);
                        return BitConverter.Int64BitsToDouble((long)v);
                    }
            }
        }

        static uint U32(byte[] d, int o, bool be)
        {
            return be ? (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3])
                      : (uint)(d[o] | d[o + 1] << 8 | d[o + 2] << 16 | d[o + 3] << 24);
        }
    }

    /// <summary>
    /// Reads rows of one PLY element as doubles/floats regardless of encoding. For ASCII bodies the
    /// whole element is tokenised once.
    /// </summary>
    public sealed class PlyElementReader
    {
        readonly PlyHeader _h; readonly PlyHeader.Element _e; readonly byte[] _d;
        readonly long _start; readonly bool _be;
        readonly float[] _ascii; // row-major, all scalar properties, for ASCII bodies
        readonly int _asciiCols;

        public PlyElementReader(PlyHeader h, PlyHeader.Element e, byte[] data)
        {
            _h = h; _e = e; _d = data;
            _be = h.Format == PlyHeader.Encoding.BinaryBigEndian;
            if (h.Format == PlyHeader.Encoding.Ascii)
            {
                _asciiCols = e.Properties.Count;
                _ascii = ParseAscii(h, e, data);
            }
            else
            {
                if (e.RowSize < 0) throw new SplatFormatException("PLY: element '" + e.Name + "' has list properties, which a gaussian element cannot have.");
                _start = h.BinaryOffsetOf(e, data);
                if (e.RowSize > 0 && e.Count > (data.Length - _start) / e.RowSize)
                    throw new SplatFormatException("PLY: element '" + e.Name + "' declares " + e.Count + " rows but the file holds only " +
                        ((data.Length - _start) / Math.Max(1, e.RowSize)) + " (file truncated).");
            }
        }

        static float[] ParseAscii(PlyHeader h, PlyHeader.Element target, byte[] d)
        {
            int pos = h.BodyOffset;
            foreach (var e in h.Elements)
            {
                bool want = e == target;
                foreach (var p in e.Properties)
                    if (p.IsList && want) throw new SplatFormatException("PLY: element '" + e.Name + "' has list properties, which a gaussian element cannot have.");
                int cols = e.Properties.Count;
                float[] vals = null;
                if (cols == 0) { if (want) return new float[0]; continue; } // nothing to read, whatever the declared count
                // every value takes at least two bytes of text: a count the file cannot hold is rejected before looping over it
                if (e.Count > (long)(d.Length - pos + 1) / cols + 1) throw new SplatFormatException("PLY: element '" + e.Name + "' declares more values than the file holds (truncated).");
                if (want)
                {
                    // each value needs at least two bytes ("0 "), which bounds the allocation by the file size
                    if (e.Count * cols > (long)(d.Length - pos + 1)) throw new SplatFormatException("PLY: element '" + e.Name + "' declares more values than the file holds (truncated).");
                    vals = new float[e.Count * cols];
                }
                for (long r = 0; r < e.Count; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        var p = e.Properties[c];
                        double v = NextNumber(d, ref pos);
                        if (p.IsList)
                        {
                            long n = (long)v;
                            if (n < 0 || n > d.Length) throw new SplatFormatException("PLY: bad list length.");
                            for (long k = 0; k < n; k++) NextNumber(d, ref pos);
                        }
                        else if (want) vals[r * cols + c] = (float)v;
                    }
                }
                if (want) return vals;
            }
            throw new SplatFormatException("PLY: element not found.");
        }

        static double NextNumber(byte[] d, ref int pos)
        {
            while (pos < d.Length && d[pos] <= 32) pos++;
            if (pos >= d.Length) throw new SplatFormatException("PLY: the ASCII body ends before all declared values were read (file truncated).");
            int s = pos;
            while (pos < d.Length && d[pos] > 32) pos++;
            double v;
            string tok = System.Text.Encoding.ASCII.GetString(d, s, Math.Min(pos - s, 64));
            if (!double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                string low = tok.ToLowerInvariant();
                if (low == "nan" || low == "-nan") v = double.NaN;
                else if (low == "inf" || low == "+inf" || low == "infinity") v = double.PositiveInfinity;
                else if (low == "-inf" || low == "-infinity") v = double.NegativeInfinity;
                else throw new SplatFormatException("PLY: '" + tok + "' is not a number.");
            }
            return v;
        }

        public long Count { get { return _e.Count; } }

        /// <summary>Index of a scalar property, or -1.</summary>
        public int Column(string name)
        {
            for (int i = 0; i < _e.Properties.Count; i++) if (_e.Properties[i].Name == name && !_e.Properties[i].IsList) return i;
            return -1;
        }

        public float Float(long row, int column)
        {
            if (_ascii != null) return _ascii[row * _asciiCols + column];
            var p = _e.Properties[column];
            int o = (int)(_start + row * _e.RowSize + p.Offset);
            if (p.Type == PlyHeader.Scalar.F32 && !_be) return Bits.F32(_d, o);
            return (float)PlyHeader.ReadScalar(_d, o, p.Type, _be);
        }

        public uint UInt(long row, int column)
        {
            if (_ascii != null) return (uint)(double)_ascii[row * _asciiCols + column];
            var p = _e.Properties[column];
            int o = (int)(_start + row * _e.RowSize + p.Offset);
            if (p.Type == PlyHeader.Scalar.U32 && !_be) return Bits.U32(_d, o);
            return (uint)(long)PlyHeader.ReadScalar(_d, o, p.Type, _be);
        }

        public bool IsByteColumn(int column) { return _e.Properties[column].Type == PlyHeader.Scalar.U8; }
    }

    /// <summary>
    /// 3DGS PLY (binary little/big endian or ASCII). Also the entry point for the chunked
    /// "compressed PLY" layout, which shares the container.
    ///
    /// Conversions: scale_* are log-space (exponentiated here); opacity is a logit (sigmoid here);
    /// rot_* are stored (w, x, y, z) and not normalised (normalised and reordered here); f_rest_*
    /// are channel-major (all red, then green, then blue) and are interleaved here.
    /// A plain point-cloud PLY (x y z + optional red green blue) is accepted as tiny isotropic splats.
    /// </summary>
    public sealed class PlyLoader : ISplatLoader
    {
        public string Name { get { return "3DGS PLY"; } }
        public string[] Extensions { get { return new[] { ".ply" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            return PlyHeader.LooksLikePly(head, headLength) ? 100 : 0;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            // a binary file on a storage that can be read in pieces is never held whole (and may be larger than 2 GB)
            var pieces = storage as ISplatStreamStorage;
            if (pieces != null)
            {
                IGaussianSource streamed = PlyStreamSource.TryOpen(pieces, Name, options);
                if (streamed != null) return streamed;
            }
            byte[] data = storage.ReadMain();
            PlyHeader h = PlyHeader.Parse(data);
            if (CompressedPly.IsCompressed(h)) return CompressedPly.Load(h, data, options);

            PlyHeader.Element ve = h.Find("vertex");
            if (ve == null) throw new SplatFormatException("PLY: no 'vertex' element; this is not a gaussian-splat PLY.");
            long bytesPer = h.Format == PlyHeader.Encoding.Ascii ? 0 : Math.Max(1, ve.RowSize);
            SplatLoaderRegistry.CheckCount("PLY", ve.Count, bytesPer, data.Length - h.BodyOffset, options);
            var r = new PlyElementReader(h, ve, data);
            int n = (int)ve.Count;

            int cx = r.Column("x"), cy = r.Column("y"), cz = r.Column("z");
            if (cx < 0 || cy < 0 || cz < 0) throw new SplatFormatException("PLY: the vertex element has no x/y/z properties.");
            int cs0 = r.Column("scale_0"), cs1 = r.Column("scale_1"), cs2 = r.Column("scale_2");
            int cr0 = r.Column("rot_0"), cr1 = r.Column("rot_1"), cr2 = r.Column("rot_2"), cr3 = r.Column("rot_3");
            int co = r.Column("opacity");
            int cd0 = r.Column("f_dc_0"), cd1 = r.Column("f_dc_1"), cd2 = r.Column("f_dc_2");
            int cred = r.Column("red"), cgreen = r.Column("green"), cblue = r.Column("blue");
            bool hasScale = cs0 >= 0 && cs1 >= 0; // 2D-gaussian PLYs carry two scales only
            bool hasRot = cr0 >= 0 && cr1 >= 0 && cr2 >= 0 && cr3 >= 0;
            bool hasDc = cd0 >= 0 && cd1 >= 0 && cd2 >= 0;
            bool hasRgb = cred >= 0 && cgreen >= 0 && cblue >= 0;
            bool isGaussian = hasScale && hasRot;

            int restProps = 0;
            while (r.Column("f_rest_" + restProps) >= 0) restProps++;
            int fileRest = restProps / 3;
            int fileDegree = 0;
            if (restProps > 0)
            {
                // tolerate non-standard counts by using the largest full degree that fits
                fileDegree = fileRest >= 15 ? 3 : fileRest >= 8 ? 2 : fileRest >= 3 ? 1 : 0;
            }
            int degree = Math.Min(fileDegree, Math.Max(0, options.MaxShDegree));
            int keep = GaussianFrame.RestCoeffCount(degree);
            int[] restCols = new int[keep * 3];
            for (int k = 0; k < keep; k++)
                for (int c = 0; c < 3; c++)
                    restCols[k * 3 + c] = r.Column("f_rest_" + (c * fileRest + k));

            var f = new GaussianFrame(n, degree);
            float pointScale = 0.01f;
            // every row converts on its own: large files are split across threads
            SplatParallel.For(n, (from, to) =>
            {
            for (int i = from; i < to; i++)
            {
                int p = i * 3, q = i * 4;
                f.Positions[p] = r.Float(i, cx); f.Positions[p + 1] = r.Float(i, cy); f.Positions[p + 2] = r.Float(i, cz);
                if (hasScale)
                {
                    f.Scales[p] = (float)Math.Exp(r.Float(i, cs0));
                    f.Scales[p + 1] = (float)Math.Exp(r.Float(i, cs1));
                    f.Scales[p + 2] = cs2 >= 0 ? (float)Math.Exp(r.Float(i, cs2)) : 1e-6f;
                }
                else { f.Scales[p] = f.Scales[p + 1] = f.Scales[p + 2] = pointScale; }
                if (hasRot)
                {
                    f.Rotations[q + 3] = r.Float(i, cr0);
                    f.Rotations[q] = r.Float(i, cr1); f.Rotations[q + 1] = r.Float(i, cr2); f.Rotations[q + 2] = r.Float(i, cr3);
                }
                else f.Rotations[q + 3] = 1f;
                f.Opacities[i] = co >= 0 ? Bits.Sigmoid(r.Float(i, co)) : 1f;
                if (hasDc)
                {
                    f.ShDc[p] = r.Float(i, cd0); f.ShDc[p + 1] = r.Float(i, cd1); f.ShDc[p + 2] = r.Float(i, cd2);
                }
                else if (hasRgb)
                {
                    float div = r.IsByteColumn(cred) ? 255f : 1f;
                    f.ShDc[p] = (r.Float(i, cred) / div - 0.5f) / GaussianFrame.ShC0;
                    f.ShDc[p + 1] = (r.Float(i, cgreen) / div - 0.5f) / GaussianFrame.ShC0;
                    f.ShDc[p + 2] = (r.Float(i, cblue) / div - 0.5f) / GaussianFrame.ShC0;
                }
                if (keep > 0)
                {
                    long o = (long)i * keep * 3;
                    for (int k = 0; k < keep * 3; k++) f.ShRest[o + k] = r.Float(i, restCols[k]);
                }
            }
            });
            int repaired = f.Sanitize();
            string notes = h.Format.ToString() + (isGaussian ? "" : "; point cloud shown as isotropic splats");
            var src = new StaticGaussianSource(f, isGaussian ? Name : "PLY point cloud", notes);
            src.Info.RepairedCount = repaired;
            return src;
        }
    }
}
