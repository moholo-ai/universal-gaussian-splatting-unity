// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting.Codecs
{
    /// <summary>
    /// DEFLATE (RFC 1951) decoder with zlib (RFC 1950) and gzip (RFC 1952) wrappers, written for
    /// this package so the loaders behave identically on every platform, including the web player.
    /// Every malformed stream ends in a SplatFormatException; output is capped by the caller.
    /// </summary>
    public sealed class Inflate
    {
        const int FastBits = 10;
        const int MaxBits = 15;

        sealed class Huffman
        {
            public readonly short[] Fast = new short[1 << FastBits]; // (symbol << 4) | length, 0 = slow path
            public readonly ushort[] Count = new ushort[MaxBits + 1];
            public readonly ushort[] Symbol = new ushort[288];

            public void Build(byte[] lengths, int offset, int n)
            {
                Array.Clear(Count, 0, Count.Length);
                Array.Clear(Fast, 0, Fast.Length);
                for (int i = 0; i < n; i++) Count[lengths[offset + i]]++;
                Count[0] = 0;
                int left = 1;
                for (int len = 1; len <= MaxBits; len++)
                {
                    left <<= 1; left -= Count[len];
                    if (left < 0) throw new SplatFormatException("Compressed data is corrupt (over-subscribed code).");
                }
                var offs = new ushort[MaxBits + 2];
                for (int len = 1; len <= MaxBits; len++) offs[len + 1] = (ushort)(offs[len] + Count[len]);
                for (int i = 0; i < n; i++)
                {
                    int l = lengths[offset + i];
                    if (l != 0) Symbol[offs[l]++] = (ushort)i;
                }
                // fast table: canonical codes, bit-reversed because DEFLATE packs codes LSB first
                int code = 0, index = 0;
                for (int len = 1; len <= FastBits; len++)
                {
                    for (int k = 0; k < Count[len]; k++, index++, code++)
                    {
                        int rev = 0;
                        for (int b = 0; b < len; b++) if ((code & (1 << b)) != 0) rev |= 1 << (len - 1 - b);
                        short entry = (short)(Symbol[index] << 4 | len);
                        for (int fill = rev; fill < (1 << FastBits); fill += 1 << len) Fast[fill] = entry;
                    }
                    code <<= 1;
                }
            }
        }

        byte[] _in; int _pos, _end;
        ulong _bits; int _nbits;
        byte[] _out; int _outPos; long _maxOut;
        readonly Huffman _lit = new Huffman(), _dist = new Huffman(), _codeLen = new Huffman();
        static readonly ushort[] LenBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
        static readonly byte[] LenExtra = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
        static readonly ushort[] DistBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
        static readonly byte[] DistExtra = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
        static readonly byte[] CodeOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

        static SplatFormatException Corrupt(string why) { return new SplatFormatException("Compressed data is corrupt (" + why + ")."); }

        /// <summary>Inflates a gzip member (the format of .spz versions 1-3).</summary>
        public static byte[] Gzip(byte[] data, int offset, int length, long maxOutput)
        {
            if (length < 18 || data[offset] != 0x1f || data[offset + 1] != 0x8b) throw Corrupt("not gzip");
            if (data[offset + 2] != 8) throw Corrupt("unknown gzip method");
            int flags = data[offset + 3];
            int p = offset + 10, end = offset + length;
            if ((flags & 4) != 0) { if (p + 2 > end) throw Corrupt("truncated"); p += 2 + (data[p] | data[p + 1] << 8); }
            if ((flags & 8) != 0) { while (p < end && data[p] != 0) p++; p++; }
            if ((flags & 16) != 0) { while (p < end && data[p] != 0) p++; p++; }
            if ((flags & 2) != 0) p += 2;
            if (p >= end) throw Corrupt("truncated");
            // the trailer holds the uncompressed size mod 2^32: a good first allocation
            long hint = Bits.U32(data, end - 4);
            var inf = new Inflate();
            return inf.Run(data, p, end - p, hint, maxOutput);
        }

        /// <summary>Inflates a zlib stream.</summary>
        public static byte[] Zlib(byte[] data, int offset, int length, long sizeHint, long maxOutput)
        {
            if (length < 6) throw Corrupt("truncated");
            int cmf = data[offset], flg = data[offset + 1];
            if ((cmf & 15) != 8 || ((cmf << 8) | flg) % 31 != 0 || (flg & 32) != 0) throw Corrupt("not zlib");
            return new Inflate().Run(data, offset + 2, length - 2, sizeHint, maxOutput);
        }

        /// <summary>Inflates a raw DEFLATE stream (zip entries).</summary>
        public static byte[] Raw(byte[] data, int offset, int length, long sizeHint, long maxOutput)
        {
            return new Inflate().Run(data, offset, length, sizeHint, maxOutput);
        }

        byte[] Run(byte[] data, int offset, int length, long sizeHint, long maxOutput)
        {
            if (offset < 0 || length < 0 || (long)offset + length > data.Length) throw Corrupt("bad range");
            _in = data; _pos = offset; _end = offset + length; _bits = 0; _nbits = 0;
            _maxOut = Math.Min(maxOutput, int.MaxValue - 64);
            // never trust a size hint for more than a plausible expansion of the input
            long cap = Math.Min(_maxOut, Math.Max(1024, (long)length * 1032 + 64));
            long first = sizeHint > 0 && sizeHint <= cap ? sizeHint : Math.Min(cap, Math.Max(1024, (long)length * 4));
            _out = new byte[first]; _outPos = 0;
            bool last;
            do
            {
                last = Take(1) != 0;
                int type = Take(2);
                if (type == 0) Stored();
                else if (type == 1) { FixedTables(); Block(); }
                else if (type == 2) { DynamicTables(); Block(); }
                else throw Corrupt("bad block type");
            } while (!last);
            if (_outPos != _out.Length) Array.Resize(ref _out, _outPos);
            byte[] r = _out; _out = null; _in = null;
            return r;
        }

        void Fill()
        {
            while (_nbits <= 56 && _pos < _end) { _bits |= (ulong)_in[_pos++] << _nbits; _nbits += 8; }
        }

        int Take(int n)
        {
            if (_nbits < n) { Fill(); if (_nbits < n) throw Corrupt("truncated"); }
            int v = (int)(_bits & ((1UL << n) - 1));
            _bits >>= n; _nbits -= n;
            return v;
        }

        void Grow(int need)
        {
            long want = (long)_outPos + need;
            if (want > _maxOut) throw new SplatFormatException("Compressed data expands past the allowed size (" + _maxOut + " bytes).");
            if (want <= _out.Length) return;
            long size = Math.Max(want, Math.Min(_maxOut, (long)_out.Length * 2));
            Array.Resize(ref _out, (int)size);
        }

        void Stored()
        {
            // discard bits up to the byte boundary, then give whole unread bytes back
            int drop = _nbits & 7; _bits >>= drop; _nbits -= drop;
            int len = Take(16), nlen = Take(16);
            if ((len ^ 0xFFFF) != nlen) throw Corrupt("stored block length");
            Grow(len);
            while (len > 0 && _nbits >= 8) { _out[_outPos++] = (byte)_bits; _bits >>= 8; _nbits -= 8; len--; }
            if (len > _end - _pos) throw Corrupt("truncated");
            Buffer.BlockCopy(_in, _pos, _out, _outPos, len);
            _pos += len; _outPos += len;
        }

        void FixedTables()
        {
            var l = new byte[288 + 30];
            for (int i = 0; i < 144; i++) l[i] = 8;
            for (int i = 144; i < 256; i++) l[i] = 9;
            for (int i = 256; i < 280; i++) l[i] = 7;
            for (int i = 280; i < 288; i++) l[i] = 8;
            for (int i = 0; i < 30; i++) l[288 + i] = 5;
            _lit.Build(l, 0, 288); _dist.Build(l, 288, 30);
        }

        void DynamicTables()
        {
            int nlen = Take(5) + 257, ndist = Take(5) + 1, ncode = Take(4) + 4;
            if (nlen > 286 || ndist > 30) throw Corrupt("bad code counts");
            var lengths = new byte[320];
            var cl = new byte[19];
            for (int i = 0; i < ncode; i++) cl[CodeOrder[i]] = (byte)Take(3);
            _codeLen.Build(cl, 0, 19);
            int idx = 0;
            while (idx < nlen + ndist)
            {
                int sym = Decode(_codeLen);
                if (sym < 16) lengths[idx++] = (byte)sym;
                else
                {
                    int rep, val = 0;
                    if (sym == 16) { if (idx == 0) throw Corrupt("repeat without a previous length"); val = lengths[idx - 1]; rep = 3 + Take(2); }
                    else if (sym == 17) rep = 3 + Take(3);
                    else rep = 11 + Take(7);
                    if (idx + rep > nlen + ndist) throw Corrupt("too many code lengths");
                    while (rep-- > 0) lengths[idx++] = (byte)val;
                }
            }
            if (lengths[256] == 0) throw Corrupt("no end-of-block code");
            _lit.Build(lengths, 0, nlen); _dist.Build(lengths, nlen, ndist);
        }

        int Decode(Huffman h)
        {
            if (_nbits < MaxBits) Fill();
            int e = h.Fast[(int)(_bits & ((1 << FastBits) - 1))];
            if (e != 0)
            {
                int len = e & 15;
                if (len > _nbits) throw Corrupt("truncated");
                _bits >>= len; _nbits -= len;
                return e >> 4;
            }
            // slow path: walk the canonical code bit by bit
            int code = 0, first = 0, index = 0;
            ulong bits = _bits;
            for (int len = 1; len <= MaxBits; len++)
            {
                if (len > _nbits) throw Corrupt("truncated");
                code |= (int)(bits & 1); bits >>= 1;
                int count = h.Count[len];
                if (code - count < first)
                {
                    _bits >>= len; _nbits -= len;
                    return h.Symbol[index + (code - first)];
                }
                index += count; first += count; first <<= 1; code <<= 1;
            }
            throw Corrupt("invalid code");
        }

        void Block()
        {
            for (;;)
            {
                int sym = Decode(_lit);
                if (sym < 256)
                {
                    if (_outPos >= _out.Length) Grow(1);
                    _out[_outPos++] = (byte)sym;
                    continue;
                }
                if (sym == 256) return;
                sym -= 257;
                if (sym >= 29) throw Corrupt("bad length symbol");
                int len = LenBase[sym] + Take(LenExtra[sym]);
                int ds = Decode(_dist);
                if (ds >= 30) throw Corrupt("bad distance symbol");
                int dist = DistBase[ds] + Take(DistExtra[ds]);
                if (dist > _outPos) throw Corrupt("distance before start");
                if (_outPos + len > _out.Length) Grow(len);
                int src = _outPos - dist, dst = _outPos;
                byte[] o = _out;
                if (dist >= len) Buffer.BlockCopy(o, src, o, dst, len);
                else for (int i = 0; i < len; i++) o[dst + i] = o[src + i];
                _outPos += len;
            }
        }
    }
}
