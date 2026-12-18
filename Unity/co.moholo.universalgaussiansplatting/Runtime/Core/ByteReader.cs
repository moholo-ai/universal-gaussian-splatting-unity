// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Text;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>Bounds-checked little-endian reader over a byte array. Every overrun is a SplatFormatException.</summary>
    public struct ByteReader
    {
        public readonly byte[] Data;
        public readonly int End;
        public int Pos;

        public ByteReader(byte[] data) : this(data, 0, data != null ? data.Length : 0) { }

        public ByteReader(byte[] data, int offset, int length)
        {
            if (data == null) throw new SplatFormatException("No data.");
            if (offset < 0 || length < 0 || (long)offset + length > data.Length)
                throw new SplatFormatException("A section points outside the file (file truncated or corrupt).");
            Data = data; Pos = offset; End = offset + length;
        }

        public int Remaining { get { return End - Pos; } }

        public void Need(long bytes)
        {
            if (bytes < 0 || bytes > End - Pos)
                throw new SplatFormatException("Unexpected end of data (file truncated or corrupt).");
        }

        public void Skip(long bytes) { Need(bytes); Pos += (int)bytes; }

        public void Seek(long absolute)
        {
            if (absolute < 0 || absolute > End) throw new SplatFormatException("A section points outside the file (file truncated or corrupt).");
            Pos = (int)absolute;
        }

        public byte U8() { Need(1); return Data[Pos++]; }
        public sbyte I8() { Need(1); return (sbyte)Data[Pos++]; }
        public ushort U16() { Need(2); ushort v = (ushort)(Data[Pos] | Data[Pos + 1] << 8); Pos += 2; return v; }
        public short I16() { return (short)U16(); }
        public uint U32()
        {
            Need(4);
            uint v = (uint)(Data[Pos] | Data[Pos + 1] << 8 | Data[Pos + 2] << 16 | Data[Pos + 3] << 24);
            Pos += 4; return v;
        }
        public int I32() { return (int)U32(); }
        public ulong U64() { ulong lo = U32(); ulong hi = U32(); return lo | hi << 32; }
        public float F32() { return Bits.ToSingle(U32()); }
        public double F64() { return BitConverter.Int64BitsToDouble((long)U64()); }

        public string Ascii(int length)
        {
            Need(length);
            string s = Encoding.ASCII.GetString(Data, Pos, length);
            Pos += length; return s;
        }
    }

    /// <summary>Bit-level helpers shared by loaders.</summary>
    public static class Bits
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        struct FloatUInt
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public float F;
            [System.Runtime.InteropServices.FieldOffset(0)] public uint U;
        }

        public static float ToSingle(uint bits) { FloatUInt c = default(FloatUInt); c.U = bits; return c.F; }
        public static uint ToUInt32(float value) { FloatUInt c = default(FloatUInt); c.F = value; return c.U; }

        public static uint U32(byte[] d, int o) { return (uint)(d[o] | d[o + 1] << 8 | d[o + 2] << 16 | d[o + 3] << 24); }
        public static ushort U16(byte[] d, int o) { return (ushort)(d[o] | d[o + 1] << 8); }
        public static float F32(byte[] d, int o) { return ToSingle(U32(d, o)); }

        /// <summary>IEEE 754 half to single.</summary>
        public static float HalfToSingle(ushort h)
        {
            uint sign = (uint)(h >> 15) << 31;
            int exp = (h >> 10) & 0x1f;
            uint man = (uint)(h & 0x3ff);
            if (exp == 0)
            {
                if (man == 0) return ToSingle(sign);
                // subnormal: normalise
                int e = -1;
                do { e++; man <<= 1; } while ((man & 0x400) == 0);
                man &= 0x3ff;
                return ToSingle(sign | (uint)(127 - 15 - e) << 23 | man << 13);
            }
            if (exp == 31) return ToSingle(sign | 0x7f800000u | man << 13);
            return ToSingle(sign | (uint)(exp - 15 + 127) << 23 | man << 13);
        }

        // Float-to-half by table: one entry per sign + exponent (512), giving the half's exponent bits, how far the
        // mantissa moves right, and the rounding increment. Packing a frame converts tens of millions of values.
        static readonly ushort[] s_halfBase = new ushort[512];
        static readonly byte[] s_halfShift = new byte[512];
        static readonly uint[] s_halfRound = new uint[512];

        static Bits()
        {
            for (int i = 0; i < 256; i++)
            {
                int e = i - 127; ushort b; byte sh;
                if (e < -25) { b = 0; sh = 24; }                                   // too small: zero
                else if (e < -14) { b = (ushort)(0x0400 >> (-e - 14)); sh = (byte)(-e - 1); } // subnormal half
                else if (e <= 15) { b = (ushort)((e + 15) << 10); sh = 13; }           // normal
                else if (e < 128) { b = 0x7bff; sh = 24; }                             // too large: largest finite half
                else { b = 0x7c00; sh = 13; }                                          // infinity / NaN
                s_halfBase[i] = b; s_halfBase[i | 256] = (ushort)(b | 0x8000);
                s_halfShift[i] = sh; s_halfShift[i | 256] = sh;
                uint round = sh < 24 && e < 128 ? 1u << (sh - 1) : 0u;
                s_halfRound[i] = round; s_halfRound[i | 256] = round;
            }
        }

        /// <summary>Single to IEEE 754 half, rounded to nearest, saturating to +-65504 (never rounds a finite value to infinity).</summary>
        public static ushort SingleToHalf(float f)
        {
            uint x = ToUInt32(f);
            uint e = x >> 23;
            uint h = s_halfBase[e] + (((x & 0x7fffffu) + s_halfRound[e]) >> s_halfShift[e]);
            // rounding the largest normal exponent up would land on infinity
            if ((h & 0x7fffu) == 0x7c00u && (e & 255u) != 255u) h -= 1u;
            return (ushort)h;
        }

        public static float Sigmoid(float x) { return 1f / (1f + (float)Math.Exp(-x)); }
    }
}
