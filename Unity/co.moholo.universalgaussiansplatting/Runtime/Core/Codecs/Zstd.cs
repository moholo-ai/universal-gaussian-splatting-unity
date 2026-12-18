// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting.Codecs
{
    /// <summary>
    /// Zstandard decoder (RFC 8878), written for this package. Handles concatenated and skippable
    /// frames; dictionaries are not supported (no splat format uses them). Content checksums are
    /// skipped, not verified. Every malformed stream ends in a SplatFormatException.
    /// </summary>
    public sealed class Zstd
    {
        const uint Magic = 0xFD2FB528u;
        const int MaxBlockSize = 128 * 1024;

        static SplatFormatException Corrupt(string why) { return new SplatFormatException("Zstandard data is corrupt (" + why + ")."); }

        // ---------- FSE ----------
        sealed class FseTable
        {
            public int AccuracyLog;
            public byte[] Symbol; public byte[] NumBits; public ushort[] NewStateBase;
        }

        static readonly short[] LlDefault = { 4, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 2, 1, 1, 1, 1, 1, -1, -1, -1, -1 };
        static readonly short[] MlDefault = { 1, 4, 3, 2, 2, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1, -1, -1 };
        static readonly short[] OfDefault = { 1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1 };
        static readonly uint[] LlBase = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28, 32, 40, 48, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536 };
        static readonly byte[] LlBits = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        static readonly uint[] MlBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 37, 39, 41, 43, 47, 51, 59, 67, 83, 99, 131, 259, 515, 1027, 2051, 4099, 8195, 16387, 32771, 65539 };
        static readonly byte[] MlBits = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 4, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        static int HighBit(uint v) { int r = -1; while (v != 0) { v >>= 1; r++; } return r; }

        static FseTable BuildFse(short[] freq, int symbols, int accuracyLog)
        {
            int size = 1 << accuracyLog;
            var t = new FseTable { AccuracyLog = accuracyLog, Symbol = new byte[size], NumBits = new byte[size], NewStateBase = new ushort[size] };
            var next = new ushort[symbols];
            int high = size;
            for (int s = 0; s < symbols; s++)
                if (freq[s] == -1) { t.Symbol[--high] = (byte)s; next[s] = 1; }
            int step = (size >> 1) + (size >> 3) + 3, mask = size - 1, pos = 0;
            for (int s = 0; s < symbols; s++)
            {
                if (freq[s] <= 0) continue;
                next[s] = (ushort)freq[s];
                for (int i = 0; i < freq[s]; i++)
                {
                    t.Symbol[pos] = (byte)s;
                    do { pos = (pos + step) & mask; } while (pos >= high);
                }
            }
            if (pos != 0) throw Corrupt("FSE table does not fill");
            for (int i = 0; i < size; i++)
            {
                int s = t.Symbol[i];
                uint n = next[s]++;
                int nb = accuracyLog - HighBit(n);
                t.NumBits[i] = (byte)nb;
                t.NewStateBase[i] = (ushort)((n << nb) - size);
            }
            return t;
        }

        static FseTable RleFse(byte symbol)
        {
            return new FseTable { AccuracyLog = 0, Symbol = new[] { symbol }, NumBits = new byte[] { 0 }, NewStateBase = new ushort[] { 0 } };
        }

        /// <summary>Reads an FSE table description (forward bit stream); returns bytes consumed.</summary>
        static int ReadFseHeader(byte[] d, int pos, int end, int maxLog, int maxSymbols, out FseTable table)
        {
            long bitPos = (long)pos * 8, bitEnd = (long)end * 8;
            int log = 5 + (int)Fwd(d, ref bitPos, bitEnd, 4);
            if (log > maxLog) throw Corrupt("FSE accuracy too high");
            int remaining = 1 << log, symb = 0;
            var freq = new short[maxSymbols];
            while (remaining > 0 && symb < maxSymbols)
            {
                int bits = HighBit((uint)(remaining + 1)) + 1;
                int val = (int)Fwd(d, ref bitPos, bitEnd, bits);
                int lowerMask = (1 << (bits - 1)) - 1;
                int threshold = (1 << bits) - 1 - (remaining + 1);
                if ((val & lowerMask) < threshold) { bitPos--; val &= lowerMask; }
                else if (val > lowerMask) val -= threshold;
                int proba = val - 1;
                remaining -= proba < 0 ? -proba : proba;
                freq[symb++] = (short)proba;
                if (proba == 0)
                {
                    int repeat = (int)Fwd(d, ref bitPos, bitEnd, 2);
                    for (;;)
                    {
                        for (int i = 0; i < repeat && symb < maxSymbols; i++) freq[symb++] = 0;
                        if (repeat == 3) repeat = (int)Fwd(d, ref bitPos, bitEnd, 2); else break;
                    }
                }
            }
            if (remaining != 0 || symb > maxSymbols) throw Corrupt("bad FSE distribution");
            table = BuildFse(freq, symb, log);
            return (int)((bitPos + 7) / 8) - pos;
        }

        static uint Fwd(byte[] d, ref long bitPos, long bitEnd, int n)
        {
            if (bitPos + n > bitEnd) throw Corrupt("truncated");
            uint v = 0;
            for (int i = 0; i < n; i++, bitPos++) v |= (uint)((d[bitPos >> 3] >> (int)(bitPos & 7)) & 1) << i;
            return v;
        }

        // ---------- backward bit reader ----------
        struct Back
        {
            public byte[] D; public int Start; public long Offset; // bit offset relative to Start; may go negative

            public static Back Open(byte[] d, int start, int len)
            {
                if (len <= 0) throw Corrupt("empty bit stream");
                int last = d[start + len - 1];
                if (last == 0) throw Corrupt("missing end mark");
                var b = new Back { D = d, Start = start };
                b.Offset = (long)len * 8 - (8 - HighBit((uint)last));
                return b;
            }

            public ulong Read(int n)
            {
                Offset -= n;
                return Peek(Offset, n);
            }

            ulong Peek(long off, int n)
            {
                if (n == 0) return 0;
                int shift = 0;
                if (off < 0) { shift = (int)Math.Min(64, -off); if (shift >= n) return 0; n -= shift; off = 0; }
                int byteIndex = Start + (int)(off >> 3), bit = (int)(off & 7);
                ulong v = 0; int got = 0;
                // callers never ask for more than 57 bits, so 8 bytes always cover the request
                for (int i = 0; got < n + bit; i++, got += 8) v |= (ulong)D[byteIndex + i] << (8 * i);
                v >>= bit;
                if (n < 64) v &= (1UL << n) - 1;
                return v << shift;
            }
        }

        // ---------- frame state ----------
        byte[] _in; byte[] _out; int _outPos; long _maxOut;
        int _frameStart;
        readonly uint[] _rep = new uint[3];
        FseTable _ll, _of, _ml;
        byte[] _huffSymbol, _huffBits; int _huffMaxBits;
        byte[] _literals = new byte[MaxBlockSize + 32]; int _litSize;

        /// <summary>Decompresses every frame in the range and returns the concatenated content.</summary>
        public static byte[] Decompress(byte[] data, int offset, int length, long sizeHint, long maxOutput)
        {
            if (data == null || offset < 0 || length < 0 || (long)offset + length > data.Length) throw Corrupt("bad range");
            var z = new Zstd { _in = data, _maxOut = Math.Min(maxOutput, int.MaxValue - 64) };
            long cap = z._maxOut;
            long first = sizeHint > 0 && sizeHint <= cap ? sizeHint : Math.Min(cap, Math.Max(1024, (long)length * 4));
            z._out = new byte[first];
            int pos = offset, end = offset + length; bool any = false;
            while (pos < end)
            {
                if (end - pos < 4) throw Corrupt("truncated");
                uint magic = Bits.U32(data, pos);
                if ((magic & 0xFFFFFFF0u) == 0x184D2A50u)
                {
                    if (end - pos < 8) throw Corrupt("truncated");
                    long skip = Bits.U32(data, pos + 4);
                    if (skip > end - pos - 8) throw Corrupt("truncated skippable frame");
                    pos += 8 + (int)skip; continue;
                }
                if (magic != Magic) { if (any) break; throw Corrupt("not a zstd frame"); }
                pos = z.Frame(pos + 4, end); any = true;
            }
            if (!any) throw Corrupt("no frame");
            if (z._outPos != z._out.Length) Array.Resize(ref z._out, z._outPos);
            return z._out;
        }

        void Grow(long need)
        {
            long want = _outPos + need;
            if (want > _maxOut) throw new SplatFormatException("Compressed data expands past the allowed size (" + _maxOut + " bytes).");
            if (want <= _out.Length) return;
            Array.Resize(ref _out, (int)Math.Max(want, Math.Min(_maxOut, (long)_out.Length * 2)));
        }

        int Frame(int pos, int end)
        {
            if (pos >= end) throw Corrupt("truncated");
            int desc = _in[pos++];
            int fcsFlag = desc >> 6; bool single = (desc & 0x20) != 0; bool checksum = (desc & 4) != 0; int dictFlag = desc & 3;
            if ((desc & 8) != 0) throw Corrupt("reserved bit set");
            if (!single) { if (pos >= end) throw Corrupt("truncated"); pos++; }
            int dictBytes = dictFlag == 3 ? 4 : dictFlag;
            if (end - pos < dictBytes) throw Corrupt("truncated");
            uint dict = 0; for (int i = 0; i < dictBytes; i++) dict |= (uint)_in[pos + i] << (8 * i);
            pos += dictBytes;
            if (dict != 0) throw new SplatFormatException("Zstandard data needs a dictionary, which is not supported.");
            int fcsBytes = fcsFlag == 0 ? (single ? 1 : 0) : fcsFlag == 1 ? 2 : fcsFlag == 2 ? 4 : 8;
            if (end - pos < fcsBytes) throw Corrupt("truncated");
            ulong fcs = 0; for (int i = 0; i < fcsBytes; i++) fcs |= (ulong)_in[pos + i] << (8 * i);
            if (fcsBytes == 2) fcs += 256;
            pos += fcsBytes;
            if (fcsBytes > 0)
            {
                if (fcs > (ulong)(_maxOut - _outPos)) throw new SplatFormatException("Compressed data expands past the allowed size (" + _maxOut + " bytes).");
                // trust the declared size only as far as the input could plausibly produce it
                long plausible = Math.Min((long)fcs, Math.Max(1 << 20, (long)(end - pos) * 2048));
                Grow(plausible);
            }
            _frameStart = _outPos;
            _rep[0] = 1; _rep[1] = 4; _rep[2] = 8;
            _ll = _of = _ml = null; _huffSymbol = null;
            for (;;)
            {
                if (end - pos < 3) throw Corrupt("truncated");
                int h = _in[pos] | _in[pos + 1] << 8 | _in[pos + 2] << 16; pos += 3;
                bool last = (h & 1) != 0; int type = (h >> 1) & 3, size = h >> 3;
                if (type == 0)
                {
                    if (size > end - pos) throw Corrupt("truncated");
                    Grow(size); Buffer.BlockCopy(_in, pos, _out, _outPos, size); _outPos += size; pos += size;
                }
                else if (type == 1)
                {
                    if (pos >= end) throw Corrupt("truncated");
                    Grow(size); byte v = _in[pos++];
                    for (int i = 0; i < size; i++) _out[_outPos + i] = v;
                    _outPos += size;
                }
                else if (type == 2)
                {
                    if (size > end - pos || size > MaxBlockSize) throw Corrupt("bad block size");
                    Block(pos, pos + size); pos += size;
                }
                else throw Corrupt("reserved block type");
                if (last) break;
            }
            if (checksum) { if (end - pos < 4) throw Corrupt("truncated"); pos += 4; }
            if (fcsBytes > 0 && (ulong)(_outPos - _frameStart) != fcs) throw Corrupt("content size mismatch");
            return pos;
        }

        void Block(int pos, int end)
        {
            pos = Literals(pos, end);
            Sequences(pos, end);
        }

        int Literals(int pos, int end)
        {
            if (pos >= end) throw Corrupt("truncated");
            int b0 = _in[pos], type = b0 & 3, fmt = (b0 >> 2) & 3;
            if (type < 2)
            {
                int regen, hdr;
                if ((fmt & 1) == 0) { regen = b0 >> 3; hdr = 1; }
                else if (fmt == 1) { if (end - pos < 2) throw Corrupt("truncated"); regen = (b0 >> 4) + (_in[pos + 1] << 4); hdr = 2; }
                else { if (end - pos < 3) throw Corrupt("truncated"); regen = (b0 >> 4) + (_in[pos + 1] << 4) + (_in[pos + 2] << 12); hdr = 3; }
                pos += hdr;
                if (regen > MaxBlockSize) throw Corrupt("literals too large");
                if (type == 0)
                {
                    if (regen > end - pos) throw Corrupt("truncated");
                    Buffer.BlockCopy(_in, pos, _literals, 0, regen); pos += regen;
                }
                else
                {
                    if (pos >= end) throw Corrupt("truncated");
                    byte v = _in[pos++];
                    for (int i = 0; i < regen; i++) _literals[i] = v;
                }
                _litSize = regen;
                return pos;
            }
            {
                int hdr = fmt == 0 || fmt == 1 ? 3 : fmt == 2 ? 4 : 5;
                if (end - pos < hdr) throw Corrupt("truncated");
                ulong v = 0; for (int i = 0; i < hdr; i++) v |= (ulong)_in[pos + i] << (8 * i);
                int n = fmt == 0 || fmt == 1 ? 10 : fmt == 2 ? 14 : 18;
                int regen = (int)((v >> 4) & ((1UL << n) - 1)), comp = (int)((v >> (4 + n)) & ((1UL << n) - 1));
                int streams = fmt == 0 ? 1 : 4;
                pos += hdr;
                if (regen > MaxBlockSize || comp > end - pos) throw Corrupt("bad literals size");
                int litEnd = pos + comp;
                if (type == 2) pos = ReadHuffman(pos, litEnd);
                else if (_huffSymbol == null) throw Corrupt("no previous Huffman table");
                if (streams == 1) HuffStream(pos, litEnd - pos, 0, regen);
                else
                {
                    if (litEnd - pos < 6) throw Corrupt("truncated");
                    int s1 = _in[pos] | _in[pos + 1] << 8, s2 = _in[pos + 2] | _in[pos + 3] << 8, s3 = _in[pos + 4] | _in[pos + 5] << 8;
                    pos += 6;
                    int s4 = litEnd - pos - s1 - s2 - s3;
                    if (s4 < 0) throw Corrupt("bad jump table");
                    int per = (regen + 3) / 4, lastCount = regen - per * 3;
                    if (lastCount < 0) throw Corrupt("bad literals size");
                    HuffStream(pos, s1, 0, per); pos += s1;
                    HuffStream(pos, s2, per, per); pos += s2;
                    HuffStream(pos, s3, per * 2, per); pos += s3;
                    HuffStream(pos, s4, per * 3, lastCount);
                }
                _litSize = regen;
                return litEnd;
            }
        }

        int ReadHuffman(int pos, int end)
        {
            if (pos >= end) throw Corrupt("truncated");
            int hb = _in[pos++];
            var weights = new byte[260]; int n;
            if (hb >= 128)
            {
                n = hb - 127;
                int bytes = (n + 1) / 2;
                if (bytes > end - pos) throw Corrupt("truncated");
                for (int i = 0; i < n; i++)
                {
                    int b = _in[pos + i / 2];
                    weights[i] = (byte)((i & 1) == 0 ? b >> 4 : b & 15);
                }
                pos += bytes;
            }
            else
            {
                if (hb > end - pos) throw Corrupt("truncated");
                FseTable t;
                int used = ReadFseHeader(_in, pos, pos + hb, 6, 256, out t);
                if (used >= hb) throw Corrupt("no weight stream");
                Back br = Back.Open(_in, pos + used, hb - used);
                int s1 = (int)br.Read(t.AccuracyLog), s2 = (int)br.Read(t.AccuracyLog);
                n = 0;
                for (;;)
                {
                    if (n >= 254) throw Corrupt("too many Huffman weights");
                    weights[n++] = t.Symbol[s1];
                    s1 = t.NewStateBase[s1] + (int)br.Read(t.NumBits[s1]);
                    if (br.Offset < 0) { weights[n++] = t.Symbol[s2]; break; }
                    weights[n++] = t.Symbol[s2];
                    s2 = t.NewStateBase[s2] + (int)br.Read(t.NumBits[s2]);
                    if (br.Offset < 0) { weights[n++] = t.Symbol[s1]; break; }
                }
                pos += hb;
            }
            if (n > 255) throw Corrupt("too many Huffman weights");
            uint sum = 0;
            for (int i = 0; i < n; i++) { if (weights[i] > 11) throw Corrupt("Huffman weight too large"); if (weights[i] > 0) sum += 1u << (weights[i] - 1); }
            if (sum == 0) throw Corrupt("empty Huffman table");
            int maxBits = HighBit(sum) + 1;
            uint left = (1u << maxBits) - sum;
            if ((left & (left - 1)) != 0) throw Corrupt("bad Huffman weights");
            weights[n++] = (byte)(HighBit(left) + 1);
            if (maxBits > 11) throw Corrupt("Huffman code too long");
            int size = 1 << maxBits;
            var rankCount = new int[maxBits + 2];
            var bits = new byte[n];
            for (int i = 0; i < n; i++) { bits[i] = (byte)(weights[i] == 0 ? 0 : maxBits + 1 - weights[i]); rankCount[bits[i]]++; }
            var rankIdx = new int[maxBits + 2];
            _huffSymbol = new byte[size]; _huffBits = new byte[size]; _huffMaxBits = maxBits;
            rankIdx[maxBits] = 0;
            for (int i = maxBits; i >= 1; i--)
            {
                rankIdx[i - 1] = rankIdx[i] + rankCount[i] * (1 << (maxBits - i));
                if (rankIdx[i - 1] > size) throw Corrupt("bad Huffman table");
                for (int k = rankIdx[i]; k < rankIdx[i - 1]; k++) _huffBits[k] = (byte)i;
            }
            if (rankIdx[0] != size) throw Corrupt("bad Huffman table");
            for (int i = 0; i < n; i++)
            {
                if (bits[i] == 0) continue;
                int code = rankIdx[bits[i]], len = 1 << (maxBits - bits[i]);
                for (int k = 0; k < len; k++) _huffSymbol[code + k] = (byte)i;
                rankIdx[bits[i]] += len;
            }
            return pos;
        }

        void HuffStream(int pos, int len, int dst, int count)
        {
            if (count == 0 && len == 0) return;
            if (len <= 0) throw Corrupt("empty Huffman stream");
            if (dst + count > _literals.Length) throw Corrupt("literals overflow");
            Back br = Back.Open(_in, pos, len);
            int maxBits = _huffMaxBits, mask = (1 << maxBits) - 1;
            int state = (int)br.Read(maxBits);
            byte[] sym = _huffSymbol, nb = _huffBits, lit = _literals;
            for (int i = 0; i < count; i++)
            {
                lit[dst + i] = sym[state];
                int b = nb[state];
                state = ((state << b) & mask) | (int)br.Read(b);
            }
            // the encoder's stream ends exactly maxBits "before" the start
            if (br.Offset != -maxBits) throw Corrupt("Huffman stream length mismatch");
        }

        FseTable SeqTable(int mode, ref int pos, int end, short[] def, int defLog, int maxLog, int maxSymbols, FseTable previous)
        {
            switch (mode)
            {
                case 0: return BuildFse(def, def.Length, defLog);
                case 1:
                    if (pos >= end) throw Corrupt("truncated");
                    if (_in[pos] >= maxSymbols) throw Corrupt("bad RLE symbol");
                    return RleFse(_in[pos++]);
                case 2:
                    {
                        FseTable t; pos += ReadFseHeader(_in, pos, end, maxLog, maxSymbols, out t); return t;
                    }
                default:
                    if (previous == null) throw Corrupt("no previous table to repeat");
                    return previous;
            }
        }

        void Sequences(int pos, int end)
        {
            if (pos >= end) throw Corrupt("truncated");
            int nseq = _in[pos++];
            if (nseq >= 128)
            {
                if (nseq == 255) { if (end - pos < 2) throw Corrupt("truncated"); nseq = _in[pos] + (_in[pos + 1] << 8) + 0x7F00; pos += 2; }
                else { if (pos >= end) throw Corrupt("truncated"); nseq = ((nseq - 128) << 8) + _in[pos++]; }
            }
            if (nseq == 0)
            {
                if (pos != end) throw Corrupt("data after empty sequence section");
                Grow(_litSize); Buffer.BlockCopy(_literals, 0, _out, _outPos, _litSize); _outPos += _litSize;
                return;
            }
            if (pos >= end) throw Corrupt("truncated");
            int modes = _in[pos++];
            if ((modes & 3) != 0) throw Corrupt("reserved bits set");
            _ll = SeqTable(modes >> 6, ref pos, end, LlDefault, 6, 9, 36, _ll);
            _of = SeqTable((modes >> 4) & 3, ref pos, end, OfDefault, 5, 8, 32, _of);
            _ml = SeqTable((modes >> 2) & 3, ref pos, end, MlDefault, 6, 9, 53, _ml);
            if (pos >= end) throw Corrupt("truncated");
            Back br = Back.Open(_in, pos, end - pos);
            int sl = (int)br.Read(_ll.AccuracyLog), so = (int)br.Read(_of.AccuracyLog), sm = (int)br.Read(_ml.AccuracyLog);
            int lit = 0;
            for (int i = 0; i < nseq; i++)
            {
                int ofCode = _of.Symbol[so], llCode = _ll.Symbol[sl], mlCode = _ml.Symbol[sm];
                if (ofCode > 31 || llCode > 35 || mlCode > 52) throw Corrupt("bad sequence code");
                ulong ofValue = (1UL << ofCode) + br.Read(ofCode);
                uint ml = MlBase[mlCode] + (uint)br.Read(MlBits[mlCode]);
                uint ll = LlBase[llCode] + (uint)br.Read(LlBits[llCode]);
                if (i + 1 < nseq)
                {
                    sl = _ll.NewStateBase[sl] + (int)br.Read(_ll.NumBits[sl]);
                    sm = _ml.NewStateBase[sm] + (int)br.Read(_ml.NumBits[sm]);
                    so = _of.NewStateBase[so] + (int)br.Read(_of.NumBits[so]);
                }
                if (br.Offset < 0) throw Corrupt("sequence stream overrun");

                uint offset;
                if (ofValue > 3)
                {
                    ulong o = ofValue - 3;
                    if (o > int.MaxValue) throw Corrupt("offset too large");
                    offset = (uint)o; _rep[2] = _rep[1]; _rep[1] = _rep[0]; _rep[0] = offset;
                }
                else
                {
                    int idx = (int)ofValue + (ll == 0 ? 1 : 0);
                    if (idx == 1) offset = _rep[0];
                    else
                    {
                        offset = idx == 4 ? _rep[0] - 1 : _rep[idx - 1];
                        if (offset == 0) throw Corrupt("zero offset");
                        if (idx >= 3) _rep[2] = _rep[1];
                        _rep[1] = _rep[0]; _rep[0] = offset;
                    }
                }
                if (ll > (uint)(_litSize - lit)) throw Corrupt("literals overrun");
                Grow((long)ll + ml);
                Buffer.BlockCopy(_literals, lit, _out, _outPos, (int)ll); lit += (int)ll; _outPos += (int)ll;
                if (offset > (uint)(_outPos - _frameStart)) throw Corrupt("offset before frame start");
                int src = _outPos - (int)offset, dst = _outPos; byte[] o2 = _out;
                if (offset >= ml) Buffer.BlockCopy(o2, src, o2, dst, (int)ml);
                else for (int k = 0; k < (int)ml; k++) o2[dst + k] = o2[src + k];
                _outPos += (int)ml;
            }
            if (br.Offset != 0) throw Corrupt("sequence stream length mismatch");
            int restLit = _litSize - lit;
            Grow(restLit); Buffer.BlockCopy(_literals, lit, _out, _outPos, restLit); _outPos += restLit;
        }
    }
}
