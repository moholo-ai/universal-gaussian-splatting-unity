// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting.Codecs
{
    /// <summary>
    /// Lossless WebP (VP8L) decoder, written for this package from the published bitstream
    /// specification. Splat containers use WebP as an exact integer carrier, so only the lossless
    /// codec is meaningful; a lossy (VP8) image is refused with a clear message.
    /// Output: 8-bit RGBA, rows top to bottom, not premultiplied.
    /// </summary>
    public sealed class WebPLossless
    {
        static SplatFormatException Corrupt(string why) { return new SplatFormatException("WebP image is corrupt (" + why + ")."); }

        public static bool LooksLikeWebP(byte[] d, int n)
        {
            return n >= 12 && d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F' && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P';
        }

        /// <summary>Decodes a .webp file. <paramref name="maxPixels"/> bounds the allocation.</summary>
        public static byte[] Decode(byte[] file, out int width, out int height, long maxPixels = 1L << 28)
        {
            if (file == null || !LooksLikeWebP(file, file.Length)) throw Corrupt("not a WebP file");
            int pos = 12; bool lossy = false;
            while (pos + 8 <= file.Length)
            {
                uint size = Bits.U32(file, pos + 4);
                bool isL = file[pos] == 'V' && file[pos + 1] == 'P' && file[pos + 2] == '8' && file[pos + 3] == 'L';
                if (file[pos] == 'V' && file[pos + 1] == 'P' && file[pos + 2] == '8' && file[pos + 3] == ' ') lossy = true;
                if (isL)
                {
                    if (size > (uint)(file.Length - pos - 8)) throw Corrupt("truncated");
                    return new WebPLossless().Image(file, pos + 8, (int)size, out width, out height, maxPixels);
                }
                long next = (long)pos + 8 + size + (size & 1);
                if (next > file.Length) break;
                pos = (int)next;
            }
            if (lossy) throw new SplatFormatException("This WebP image is lossy (VP8). Splat data needs lossless WebP; re-export the file with lossless images.");
            throw Corrupt("no image data");
        }

        // ---- bit reader (LSB first) ----
        byte[] _d; int _pos, _end; ulong _bits; int _n; bool _eos;

        void Fill()
        {
            while (_n <= 56)
            {
                if (_pos < _end) _bits |= (ulong)_d[_pos++] << _n;
                else if (_pos < _end + 8) _pos++; // zero padding; reading into it is caught by Check
                else { _eos = true; }
                _n += 8;
            }
        }

        uint Read(int n)
        {
            if (n == 0) return 0;
            if (_n < n) Fill();
            uint v = (uint)(_bits & ((1UL << n) - 1));
            _bits >>= n; _n -= n;
            return v;
        }

        void Check()
        {
            // bits consumed = (_pos - start) * 8 - _n; past the end when more padding was eaten than is still buffered
            long over = (long)(_pos - _end) * 8 - _n;
            if (_eos || over > 0) throw Corrupt("truncated");
        }

        // ---- prefix codes ----
        const int Fast = 8;

        sealed class Code
        {
            public int Single = -1;           // >= 0: the code has one symbol and uses no bits
            public short[] Table;             // (symbol << 4) | length for codes up to Fast bits
            public ushort[] Count = new ushort[16];
            public ushort[] Symbol;
            public bool HasLong;
        }

        Code Build(byte[] len, int n)
        {
            var c = new Code();
            int used = 0, lastSym = -1;
            for (int i = 0; i < n; i++) if (len[i] != 0) { used++; lastSym = i; c.Count[len[i]]++; }
            if (used == 0) throw Corrupt("empty prefix code");
            if (used == 1) { c.Single = lastSym; return c; }
            int left = 1;
            for (int l = 1; l <= 15; l++) { left <<= 1; left -= c.Count[l]; if (left < 0) throw Corrupt("over-subscribed prefix code"); }
            if (left != 0) throw Corrupt("incomplete prefix code");
            var offs = new int[17];
            for (int l = 1; l <= 15; l++) offs[l + 1] = offs[l] + c.Count[l];
            c.Symbol = new ushort[used];
            for (int i = 0; i < n; i++) if (len[i] != 0) c.Symbol[offs[len[i]]++] = (ushort)i;
            c.Table = new short[1 << Fast];
            int code = 0, index = 0;
            for (int l = 1; l <= 15; l++)
            {
                if (l <= Fast)
                {
                    for (int k = 0; k < c.Count[l]; k++, index++, code++)
                    {
                        int rev = 0;
                        for (int b = 0; b < l; b++) if ((code & (1 << b)) != 0) rev |= 1 << (l - 1 - b);
                        short e = (short)(c.Symbol[index] << 4 | l);
                        for (int f = rev; f < (1 << Fast); f += 1 << l) c.Table[f] = e;
                    }
                }
                else if (c.Count[l] != 0) c.HasLong = true;
                code <<= 1;
            }
            return c;
        }

        int Sym(Code c)
        {
            if (c.Single >= 0) return c.Single;
            if (_n < 15) Fill();
            int e = c.Table[(int)(_bits & ((1 << Fast) - 1))];
            if (e != 0) { int l = e & 15; _bits >>= l; _n -= l; return e >> 4; }
            int code = 0, first = 0, index = 0; ulong bits = _bits;
            for (int l = 1; l <= 15; l++)
            {
                code |= (int)(bits & 1); bits >>= 1;
                int count = c.Count[l];
                if (code - count < first) { _bits >>= l; _n -= l; return c.Symbol[index + (code - first)]; }
                index += count; first += count; first <<= 1; code <<= 1;
            }
            throw Corrupt("invalid prefix code");
        }

        static readonly byte[] CodeLengthOrder = { 17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
        readonly byte[] _lenScratch = new byte[256 + 24 + 2048];

        Code ReadCode(int alphabet)
        {
            byte[] len = _lenScratch;
            Array.Clear(len, 0, alphabet);
            if (Read(1) != 0)
            {
                int num = (int)Read(1) + 1;
                int s0 = (int)Read(Read(1) != 0 ? 8 : 1);
                if (s0 >= alphabet) throw Corrupt("symbol out of range");
                len[s0] = 1;
                if (num == 2)
                {
                    int s1 = (int)Read(8);
                    if (s1 >= alphabet) throw Corrupt("symbol out of range");
                    len[s1] = 1;
                }
            }
            else
            {
                var cl = new byte[19];
                int ncl = 4 + (int)Read(4);
                for (int i = 0; i < ncl; i++) cl[CodeLengthOrder[i]] = (byte)Read(3);
                Code clc = Build(cl, 19);
                int maxSymbol = alphabet;
                if (Read(1) != 0)
                {
                    int nb = 2 + 2 * (int)Read(3);
                    maxSymbol = 2 + (int)Read(nb);
                    if (maxSymbol > alphabet) throw Corrupt("bad code length count");
                }
                int sym = 0, prev = 8;
                while (sym < alphabet)
                {
                    if (maxSymbol-- == 0) break;
                    int c = Sym(clc);
                    if (c < 16) { len[sym++] = (byte)c; if (c != 0) prev = c; }
                    else
                    {
                        int rep, val = 0;
                        if (c == 16) { rep = 3 + (int)Read(2); val = prev; }
                        else if (c == 17) rep = 3 + (int)Read(3);
                        else rep = 11 + (int)Read(7);
                        if (sym + rep > alphabet) throw Corrupt("too many code lengths");
                        while (rep-- > 0) len[sym++] = (byte)val;
                    }
                }
                Check();
            }
            return Build(len, alphabet);
        }

        sealed class Group { public Code Green, Red, Blue, Alpha, Dist; public bool Trivial; public uint TrivialArgb; }

        static readonly sbyte[] DistMap =
        {
            0,1, 1,0, 1,1, -1,1, 0,2, 2,0, 1,2, -1,2, 2,1, -2,1, 2,2, -2,2, 0,3, 3,0, 1,3, -1,3, 3,1, -3,1, 2,3, -2,3, 3,2, -3,2, 0,4, 4,0,
            1,4, -1,4, 4,1, -4,1, 3,3, -3,3, 2,4, -2,4, 4,2, -4,2, 0,5, 3,4, -3,4, 4,3, -4,3, 5,0, 1,5, -1,5, 5,1, -5,1, 2,5, -2,5, 5,2, -5,2,
            4,4, -4,4, 3,5, -3,5, 5,3, -5,3, 0,6, 6,0, 1,6, -1,6, 6,1, -6,1, 2,6, -2,6, 6,2, -6,2, 4,5, -4,5, 5,4, -5,4, 3,6, -3,6, 6,3, -6,3,
            0,7, 7,0, 1,7, -1,7, 5,5, -5,5, 7,1, -7,1, 4,6, -4,6, 6,4, -6,4, 2,7, -2,7, 7,2, -7,2, 3,7, -3,7, 7,3, -7,3, 5,6, -5,6, 6,5, -6,5,
            8,0, 4,7, -4,7, 7,4, -7,4, 8,1, 8,2, 6,6, -6,6, 8,3, 5,7, -5,7, 7,5, -7,5, 8,4, 6,7, -6,7, 7,6, -7,6, 8,5, 7,7, -7,7, 8,6, 8,7,
        };

        int Prefix(int sym)
        {
            if (sym < 4) return sym + 1;
            int extra = (sym - 2) >> 1;
            int offset = (2 + (sym & 1)) << extra;
            return offset + (int)Read(extra) + 1;
        }

        static int SubSize(int size, int bits) { return (size + (1 << bits) - 1) >> bits; }

        /// <summary>Decodes one entropy-coded ARGB image (the main image when <paramref name="main"/>, else a sub-image).</summary>
        uint[] Pixels(int w, int h, bool main)
        {
            int cacheBits = 0;
            if (Read(1) != 0)
            {
                cacheBits = (int)Read(4);
                if (cacheBits < 1 || cacheBits > 11) throw Corrupt("bad colour cache size");
            }
            uint[] entropy = null; int entropyBits = 0, entropyW = 0, groupCount = 1;
            if (main && Read(1) != 0)
            {
                entropyBits = (int)Read(3) + 2;
                entropyW = SubSize(w, entropyBits);
                entropy = Pixels(entropyW, SubSize(h, entropyBits), false);
                for (int i = 0; i < entropy.Length; i++)
                {
                    int g = (int)((entropy[i] >> 8) & 0xFFFF);
                    entropy[i] = (uint)g;
                    if (g + 1 > groupCount) groupCount = g + 1;
                }
                // every group costs at least a few bits of header: bound the count by what the stream can hold
                if (groupCount > Math.Max(1, (_end - _pos + 8) * 8 / 5)) throw Corrupt("too many prefix code groups");
            }
            int cacheSize = cacheBits > 0 ? 1 << cacheBits : 0;
            var groups = new Group[groupCount];
            for (int g = 0; g < groupCount; g++)
            {
                var gr = new Group();
                gr.Green = ReadCode(256 + 24 + cacheSize);
                gr.Red = ReadCode(256); gr.Blue = ReadCode(256); gr.Alpha = ReadCode(256);
                gr.Dist = ReadCode(40);
                if (gr.Red.Single >= 0 && gr.Blue.Single >= 0 && gr.Alpha.Single >= 0 && gr.Green.Single >= 0 && gr.Green.Single < 256)
                {
                    gr.Trivial = true;
                    gr.TrivialArgb = (uint)(gr.Alpha.Single << 24 | gr.Red.Single << 16 | gr.Green.Single << 8 | gr.Blue.Single);
                }
                groups[g] = gr;
                Check();
            }
            long total = (long)w * h;
            var px = new uint[total];
            uint[] cache = cacheSize > 0 ? new uint[cacheSize] : null;
            int cacheShift = 32 - cacheBits;
            int pos = 0, x = 0, y = 0;
            Group cur = groups[0];
            int lastCached = 0;
            while (pos < total)
            {
                if (entropy != null && (x & ((1 << entropyBits) - 1)) == 0) cur = groups[entropy[(y >> entropyBits) * entropyW + (x >> entropyBits)]];
                if (cur.Trivial)
                {
                    px[pos++] = cur.TrivialArgb;
                    if (++x == w) { x = 0; y++; Check(); }
                    continue;
                }
                int s = Sym(cur.Green);
                if (s < 256)
                {
                    int r = Sym(cur.Red), b = Sym(cur.Blue), a = Sym(cur.Alpha);
                    px[pos++] = (uint)(a << 24 | r << 16 | s << 8 | b);
                    if (++x == w) { x = 0; y++; Check(); }
                }
                else if (s < 280)
                {
                    int length = Prefix(s - 256);
                    int dcode = Prefix(Sym(cur.Dist));
                    int dist;
                    if (dcode > 120) dist = dcode - 120;
                    else { dist = DistMap[(dcode - 1) * 2] + DistMap[(dcode - 1) * 2 + 1] * w; if (dist < 1) dist = 1; }
                    if (dist > pos || length > total - pos) throw Corrupt("bad back-reference");
                    if (cache != null) { for (; lastCached < pos; lastCached++) { uint v = px[lastCached]; cache[(int)((0x1e35a7bdu * v) >> cacheShift)] = v; } }
                    for (int i = 0; i < length; i++) px[pos + i] = px[pos + i - dist];
                    pos += length; x += length;
                    while (x >= w) { x -= w; y++; }
                    if (entropy != null && pos < total) cur = groups[entropy[(y >> entropyBits) * entropyW + (x >> entropyBits)]];
                    Check();
                }
                else
                {
                    if (cache == null) throw Corrupt("colour cache symbol without a cache");
                    for (; lastCached < pos; lastCached++) { uint v = px[lastCached]; cache[(int)((0x1e35a7bdu * v) >> cacheShift)] = v; }
                    int key = s - 280;
                    if (key >= cacheSize) throw Corrupt("colour cache index out of range");
                    px[pos++] = cache[key];
                    if (++x == w) { x = 0; y++; Check(); }
                }
            }
            Check();
            return px;
        }

        struct Transform { public int Type, Bits; public uint[] Data; public int Width; }

        byte[] Image(byte[] d, int offset, int length, out int width, out int height, long maxPixels)
        {
            _d = d; _pos = offset; _end = offset + length; _bits = 0; _n = 0; _eos = false;
            if (Read(8) != 0x2F) throw Corrupt("bad signature");
            width = (int)Read(14) + 1; height = (int)Read(14) + 1;
            Read(1);
            if (Read(3) != 0) throw Corrupt("unknown version");
            Check();
            if ((long)width * height > maxPixels) throw new SplatFormatException("WebP image is " + width + " x " + height + ", larger than the allowed size.");
            // a pixel costs at least a fraction of a bit only through long runs; still, refuse absurd headers on tiny files
            if ((long)width * height > (long)length * 16384 + 4096) throw Corrupt("declared size does not match the data");

            var transforms = new Transform[4]; int count = 0; int seen = 0; int w = width;
            while (Read(1) != 0)
            {
                int type = (int)Read(2);
                if ((seen & (1 << type)) != 0) throw Corrupt("transform used twice");
                seen |= 1 << type;
                var t = new Transform { Type = type, Width = w };
                if (type == 0 || type == 1)
                {
                    t.Bits = (int)Read(3) + 2;
                    t.Data = Pixels(SubSize(w, t.Bits), SubSize(height, t.Bits), false);
                }
                else if (type == 3)
                {
                    int size = (int)Read(8) + 1;
                    uint[] table = Pixels(size, 1, false);
                    for (int i = 1; i < size; i++) table[i] = AddPixels(table[i], table[i - 1]);
                    t.Data = table;
                    t.Bits = size <= 2 ? 3 : size <= 4 ? 2 : size <= 16 ? 1 : 0;
                    w = SubSize(w, t.Bits);
                }
                transforms[count++] = t;
                Check();
            }
            uint[] px = Pixels(w, height, true);
            for (int i = count - 1; i >= 0; i--)
            {
                Transform t = transforms[i];
                if (t.Type == 0) Predict(px, t.Width, height, t);
                else if (t.Type == 1) Color(px, t.Width, height, t);
                else if (t.Type == 2) { for (int k = 0; k < px.Length; k++) { uint p = px[k], g = (p >> 8) & 0xFF; px[k] = (p & 0xFF00FF00u) | (((p & 0x00FF00FFu) + (g << 16 | g)) & 0x00FF00FFu); } }
                else px = Index(px, t.Width, height, t);
            }
            var rgba = new byte[(long)width * height * 4];
            for (int i = 0, o = 0; i < px.Length; i++, o += 4)
            {
                uint p = px[i];
                rgba[o] = (byte)(p >> 16); rgba[o + 1] = (byte)(p >> 8); rgba[o + 2] = (byte)p; rgba[o + 3] = (byte)(p >> 24);
            }
            return rgba;
        }

        static uint AddPixels(uint a, uint b)
        {
            uint ag = (a & 0xFF00FF00u) + (b & 0xFF00FF00u), rb = (a & 0x00FF00FFu) + (b & 0x00FF00FFu);
            return (ag & 0xFF00FF00u) | (rb & 0x00FF00FFu);
        }

        static uint Avg2(uint a, uint b) { return (((a ^ b) & 0xFEFEFEFEu) >> 1) + (a & b); }

        static int Clamp8(int v) { return v < 0 ? 0 : v > 255 ? 255 : v; }

        static uint Select(uint l, uint t, uint tl)
        {
            int pl = 0, pt = 0;
            for (int s = 0; s < 32; s += 8)
            {
                int cl = (int)(l >> s) & 0xFF, ct = (int)(t >> s) & 0xFF, ctl = (int)(tl >> s) & 0xFF;
                pl += Math.Abs(ct - ctl); // |p - L| with p = L + T - TL
                pt += Math.Abs(cl - ctl);
            }
            return pl < pt ? l : t;
        }

        static uint ClampAddSubFull(uint a, uint b, uint c)
        {
            uint r = 0;
            for (int s = 0; s < 32; s += 8)
                r |= (uint)Clamp8(((int)(a >> s) & 0xFF) + ((int)(b >> s) & 0xFF) - ((int)(c >> s) & 0xFF)) << s;
            return r;
        }

        static uint ClampAddSubHalf(uint a, uint b)
        {
            uint r = 0;
            for (int s = 0; s < 32; s += 8)
            {
                int ca = (int)(a >> s) & 0xFF, cb = (int)(b >> s) & 0xFF;
                r |= (uint)Clamp8(ca + (ca - cb) / 2) << s;
            }
            return r;
        }

        static void Predict(uint[] px, int w, int h, Transform t)
        {
            if ((long)w * h != px.LongLength) throw Corrupt("transform size mismatch");
            int bw = SubSize(w, t.Bits);
            px[0] = AddPixels(px[0], 0xFF000000u);
            for (int x = 1; x < w; x++) px[x] = AddPixels(px[x], px[x - 1]);
            for (int y = 1; y < h; y++)
            {
                int row = y * w;
                px[row] = AddPixels(px[row], px[row - w]);
                for (int x = 1; x < w; x++)
                {
                    int i = row + x;
                    int mode = (int)(t.Data[(y >> t.Bits) * bw + (x >> t.Bits)] >> 8) & 15;
                    uint L = px[i - 1], T = px[i - w], TR = px[i - w + 1], TL = px[i - w - 1], p;
                    switch (mode)
                    {
                        case 1: p = L; break;
                        case 2: p = T; break;
                        case 3: p = TR; break;
                        case 4: p = TL; break;
                        case 5: p = Avg2(Avg2(L, TR), T); break;
                        case 6: p = Avg2(L, TL); break;
                        case 7: p = Avg2(L, T); break;
                        case 8: p = Avg2(TL, T); break;
                        case 9: p = Avg2(T, TR); break;
                        case 10: p = Avg2(Avg2(L, TL), Avg2(T, TR)); break;
                        case 11: p = Select(L, T, TL); break;
                        case 12: p = ClampAddSubFull(L, T, TL); break;
                        case 13: p = ClampAddSubHalf(Avg2(L, T), TL); break;
                        default: p = 0xFF000000u; break;
                    }
                    px[i] = AddPixels(px[i], p);
                }
            }
        }

        static int Delta(int t, int c) { return ((sbyte)t * (sbyte)c) >> 5; }

        static void Color(uint[] px, int w, int h, Transform t)
        {
            if ((long)w * h != px.LongLength) throw Corrupt("transform size mismatch");
            int bw = SubSize(w, t.Bits);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    uint e = t.Data[(y >> t.Bits) * bw + (x >> t.Bits)];
                    int redToBlue = (int)(e >> 16) & 0xFF, greenToBlue = (int)(e >> 8) & 0xFF, greenToRed = (int)e & 0xFF;
                    int i = y * w + x; uint p = px[i];
                    int g = (int)(p >> 8) & 0xFF, r = (int)(p >> 16) & 0xFF, b = (int)p & 0xFF;
                    r = (r + Delta(greenToRed, g)) & 0xFF;
                    b = (b + Delta(greenToBlue, g) + Delta(redToBlue, r)) & 0xFF;
                    px[i] = (p & 0xFF00FF00u) | (uint)(r << 16) | (uint)b;
                }
        }

        static uint[] Index(uint[] px, int w, int h, Transform t)
        {
            int packedW = SubSize(w, t.Bits);
            if ((long)packedW * h != px.LongLength) throw Corrupt("transform size mismatch");
            var o = new uint[(long)w * h];
            uint[] table = t.Data;
            int bitsPer = 8 >> t.Bits, mask = (1 << bitsPer) - 1, perPixel = 1 << t.Bits;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int g = (int)(px[y * packedW + (x >> t.Bits)] >> 8) & 0xFF;
                    int idx = t.Bits == 0 ? g : (g >> ((x & (perPixel - 1)) * bitsPer)) & mask;
                    o[y * w + x] = idx < table.Length ? table[idx] : 0u;
                }
            return o;
        }
    }
}
