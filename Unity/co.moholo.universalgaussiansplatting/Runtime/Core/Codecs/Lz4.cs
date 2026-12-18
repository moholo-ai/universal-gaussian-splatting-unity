// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting.Codecs
{
    /// <summary>LZ4 block decoder (the raw block format, no frame), written for this package from the published block format description.</summary>
    public static class Lz4
    {
        static SplatFormatException Corrupt(string why) { return new SplatFormatException("LZ4 data is corrupt (" + why + ")."); }

        /// <summary>Decodes one block into a new array of exactly <paramref name="size"/> bytes.</summary>
        public static byte[] Block(byte[] d, int offset, int length, long size, long maxOutput)
        {
            return Decode(d, offset, length, size, maxOutput, true);
        }

        /// <summary>Decodes one block whose exact size is not known, only an upper bound; returns exactly what the block holds.</summary>
        public static byte[] BlockUpTo(byte[] d, int offset, int length, long maxSize, long maxOutput)
        {
            return Decode(d, offset, length, maxSize, maxOutput, false);
        }

        static byte[] Decode(byte[] d, int offset, int length, long size, long maxOutput, bool exact)
        {
            if (size < 0 || size > maxOutput || size > int.MaxValue - 64) throw new SplatFormatException("Compressed data expands past the allowed size.");
            if (d == null || offset < 0 || length < 0 || (long)offset + length > d.Length) throw Corrupt("bad range");
            // a block cannot expand more than 255x
            if (size > (long)length * 255 + 64)
            {
                if (exact) throw Corrupt("declared size does not match the data");
                size = (long)length * 255 + 64;
            }
            var o = new byte[size];
            int ip = offset, end = offset + length, op = 0;
            while (ip < end)
            {
                int token = d[ip++];
                int lit = token >> 4;
                if (lit == 15) { int b; do { if (ip >= end) throw Corrupt("truncated"); b = d[ip++]; lit += b; } while (b == 255); }
                if (lit > end - ip || lit > o.Length - op) throw Corrupt("literal run past the end");
                Buffer.BlockCopy(d, ip, o, op, lit); ip += lit; op += lit;
                if (ip >= end) break; // the last sequence has no match
                if (end - ip < 2) throw Corrupt("truncated");
                int dist = d[ip] | d[ip + 1] << 8; ip += 2;
                if (dist == 0 || dist > op) throw Corrupt("bad match offset");
                int len = token & 15;
                if (len == 15) { int b; do { if (ip >= end) throw Corrupt("truncated"); b = d[ip++]; len += b; } while (b == 255); }
                len += 4;
                if (len > o.Length - op) throw Corrupt("match past the end");
                int src = op - dist;
                if (dist >= len) Buffer.BlockCopy(o, src, o, op, len);
                else for (int i = 0; i < len; i++) o[op + i] = o[src + i];
                op += len;
            }
            if (op != o.Length)
            {
                if (exact) throw Corrupt("shorter than declared");
                Array.Resize(ref o, op);
            }
            return o;
        }
    }
}
