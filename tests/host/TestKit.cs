// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Moholo.UniversalGaussianSplatting.HostTests
{
    /// <summary>Tiny dependency-free test runner.</summary>
    public static class T
    {
        public static int Passed, Failed, Skipped;
        public static readonly List<string> Skips = new List<string>();

        /// <summary>Records a test that could not run. Skips are always printed and counted, never silent.</summary>
        public static void Skip(string name, string why) { Skipped++; Skips.Add(name + ": " + why); Console.WriteLine("  SKIP " + name + ": " + why); }

        public static readonly List<string> Failures = new List<string>();
        static string s_current = "";

        public static void Run(string name, Action body)
        {
            s_current = name;
            try { body(); Passed++; Console.WriteLine("  ok   " + name); }
            catch (Exception e)
            {
                Failed++; Failures.Add(name + ": " + e.Message);
                Console.WriteLine("  FAIL " + name + ": " + e.GetType().Name + ": " + e.Message);
            }
        }

        public static void True(bool cond, string what) { if (!cond) throw new Exception("expected " + what); }
        public static void Eq(long a, long b, string what) { if (a != b) throw new Exception(what + ": " + a + " != " + b); }
        public static void Near(double a, double b, double tol, string what)
        {
            if (!(Math.Abs(a - b) <= tol)) throw new Exception(what + ": " + a + " vs " + b + " (tol " + tol + ")");
        }

        public static void Throws(Action body, string what)
        {
            try { body(); }
            catch (SplatFormatException) { return; }
            throw new Exception("expected a SplatFormatException for " + what);
        }
    }

    /// <summary>Deterministic synthetic scenes, so every test and both engines see identical data.</summary>
    public static class Scenes
    {
        public sealed class Rng
        {
            ulong _s;
            public Rng(ulong seed) { _s = seed * 0x9E3779B97F4A7C15UL + 0x1234567UL; }
            public uint Next() { _s ^= _s << 13; _s ^= _s >> 7; _s ^= _s << 17; return (uint)(_s >> 16); }
            public float Unit() { return (Next() & 0xFFFFFF) / 16777216f; }
            public float Range(float a, float b) { return a + (b - a) * Unit(); }
        }

        /// <summary>A blob of gaussians with full attribute variety, in the common convention.</summary>
        public static GaussianFrame Random(int count, int shDegree, ulong seed)
        {
            var r = new Rng(seed);
            var f = new GaussianFrame(count, shDegree);
            int rest = GaussianFrame.RestCoeffCount(shDegree);
            for (int i = 0; i < count; i++)
            {
                int p = i * 3, q = i * 4;
                f.Positions[p] = r.Range(-2f, 2f); f.Positions[p + 1] = r.Range(-1.5f, 1.5f); f.Positions[p + 2] = r.Range(-2f, 2f);
                for (int k = 0; k < 3; k++) f.Scales[p + k] = (float)Math.Exp(r.Range(-5.5f, -2.0f));
                float x = r.Range(-1, 1), y = r.Range(-1, 1), z = r.Range(-1, 1), w = r.Range(-1, 1);
                float n = (float)Math.Sqrt(x * x + y * y + z * z + w * w); if (n < 1e-3f) { w = 1; n = 1; x = y = z = 0; }
                f.Rotations[q] = x / n; f.Rotations[q + 1] = y / n; f.Rotations[q + 2] = z / n; f.Rotations[q + 3] = w / n;
                f.Opacities[i] = r.Range(0.05f, 0.99f);
                for (int k = 0; k < 3; k++) f.ShDc[p + k] = r.Range(-1.6f, 1.6f);
                for (int k = 0; k < rest * 3; k++) f.ShRest[(long)i * rest * 3 + k] = r.Range(-0.25f, 0.25f);
            }
            return f;
        }

        /// <summary>Largest absolute difference per attribute between two frames with the same layout.</summary>
        public static string Compare(GaussianFrame a, GaussianFrame b, float posTol, float scaleRelTol, float rotTol, float opTol, float dcTol, float shTol)
        {
            if (a.Count != b.Count) return "count " + a.Count + " vs " + b.Count;
            if (a.ShDegree != b.ShDegree) return "sh degree " + a.ShDegree + " vs " + b.ShDegree;
            for (int i = 0; i < a.Count; i++)
            {
                int p = i * 3, q = i * 4;
                for (int k = 0; k < 3; k++)
                {
                    if (Math.Abs(a.Positions[p + k] - b.Positions[p + k]) > posTol) return "position[" + i + "] " + a.Positions[p + k] + " vs " + b.Positions[p + k];
                    float sa = a.Scales[p + k], sb = b.Scales[p + k];
                    if (Math.Abs(sa - sb) > scaleRelTol * Math.Max(sa, sb) + 1e-12f) return "scale[" + i + "] " + sa + " vs " + sb;
                    if (Math.Abs(a.ShDc[p + k] - b.ShDc[p + k]) > dcTol) return "dc[" + i + "] " + a.ShDc[p + k] + " vs " + b.ShDc[p + k];
                }
                // q and -q are the same rotation
                float dot = 0; for (int k = 0; k < 4; k++) dot += a.Rotations[q + k] * b.Rotations[q + k];
                if (1f - Math.Abs(dot) > rotTol) return "rotation[" + i + "] dot " + dot;
                if (Math.Abs(a.Opacities[i] - b.Opacities[i]) > opTol) return "opacity[" + i + "] " + a.Opacities[i] + " vs " + b.Opacities[i];
            }
            if (a.ShRest != null)
                for (long k = 0; k < a.ShRest.LongLength; k++)
                    if (Math.Abs(a.ShRest[k] - b.ShRest[k]) > shTol) return "sh[" + k + "] " + a.ShRest[k] + " vs " + b.ShRest[k];
            return null;
        }
    }

    /// <summary>Test-side writers. They exist only to produce conformance inputs.</summary>
    public static class Writers
    {
        public enum PlyMode { BinaryLittle, BinaryBig, Ascii }

        public static byte[] Ply(GaussianFrame f, PlyMode mode)
        {
            int rest = GaussianFrame.RestCoeffCount(f.ShDegree);
            var sb = new StringBuilder();
            sb.Append("ply\nformat ").Append(mode == PlyMode.Ascii ? "ascii" : mode == PlyMode.BinaryBig ? "binary_big_endian" : "binary_little_endian").Append(" 1.0\n");
            sb.Append("comment synthetic conformance scene\n");
            sb.Append("element vertex ").Append(f.Count).Append('\n');
            var names = new List<string> { "x", "y", "z", "nx", "ny", "nz", "f_dc_0", "f_dc_1", "f_dc_2" };
            for (int k = 0; k < rest * 3; k++) names.Add("f_rest_" + k);
            names.AddRange(new[] { "opacity", "scale_0", "scale_1", "scale_2", "rot_0", "rot_1", "rot_2", "rot_3" });
            foreach (var nme in names) sb.Append("property float ").Append(nme).Append('\n');
            sb.Append("end_header\n");
            var ms = new MemoryStream();
            byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
            ms.Write(head, 0, head.Length);
            var row = new float[names.Count];
            var ascii = new StringBuilder();
            for (int i = 0; i < f.Count; i++)
            {
                int p = i * 3, q = i * 4, c = 0;
                row[c++] = f.Positions[p]; row[c++] = f.Positions[p + 1]; row[c++] = f.Positions[p + 2];
                row[c++] = 0; row[c++] = 0; row[c++] = 0;
                row[c++] = f.ShDc[p]; row[c++] = f.ShDc[p + 1]; row[c++] = f.ShDc[p + 2];
                for (int ch = 0; ch < 3; ch++)
                    for (int k = 0; k < rest; k++) row[c++] = f.ShRest[(long)i * rest * 3 + k * 3 + ch];
                float o = f.Opacities[i];
                row[c++] = (float)Math.Log(o / (1.0 - o));
                for (int k = 0; k < 3; k++) row[c++] = (float)Math.Log(f.Scales[p + k]);
                // deliberately un-normalised: the loader must normalise
                float m = 1f + (i % 7) * 0.31f;
                row[c++] = f.Rotations[q + 3] * m; row[c++] = f.Rotations[q] * m; row[c++] = f.Rotations[q + 1] * m; row[c++] = f.Rotations[q + 2] * m;
                if (mode == PlyMode.Ascii)
                {
                    for (int k = 0; k < row.Length; k++) { if (k > 0) ascii.Append(' '); ascii.Append(row[k].ToString("R", System.Globalization.CultureInfo.InvariantCulture)); }
                    ascii.Append('\n');
                }
                else
                {
                    for (int k = 0; k < row.Length; k++)
                    {
                        uint u = Bits.ToUInt32(row[k]);
                        if (mode == PlyMode.BinaryBig) { ms.WriteByte((byte)(u >> 24)); ms.WriteByte((byte)(u >> 16)); ms.WriteByte((byte)(u >> 8)); ms.WriteByte((byte)u); }
                        else { ms.WriteByte((byte)u); ms.WriteByte((byte)(u >> 8)); ms.WriteByte((byte)(u >> 16)); ms.WriteByte((byte)(u >> 24)); }
                    }
                }
            }
            if (mode == PlyMode.Ascii) { byte[] body = Encoding.ASCII.GetBytes(ascii.ToString()); ms.Write(body, 0, body.Length); }
            return ms.ToArray();
        }

        public static void F32(Stream s, float v) { uint u = Bits.ToUInt32(v); s.WriteByte((byte)u); s.WriteByte((byte)(u >> 8)); s.WriteByte((byte)(u >> 16)); s.WriteByte((byte)(u >> 24)); }
        public static void U32(Stream s, uint u) { s.WriteByte((byte)u); s.WriteByte((byte)(u >> 8)); s.WriteByte((byte)(u >> 16)); s.WriteByte((byte)(u >> 24)); }
        public static void U16(Stream s, int u) { s.WriteByte((byte)u); s.WriteByte((byte)(u >> 8)); }
        public static byte Q8(float v) { return (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v))); }

        public static byte[] Splat(GaussianFrame f)
        {
            var ms = new MemoryStream();
            for (int i = 0; i < f.Count; i++)
            {
                int p = i * 3, q = i * 4;
                for (int k = 0; k < 3; k++) F32(ms, f.Positions[p + k]);
                for (int k = 0; k < 3; k++) F32(ms, f.Scales[p + k]);
                for (int k = 0; k < 3; k++) ms.WriteByte(Q8((0.5f + GaussianFrame.ShC0 * f.ShDc[p + k]) * 255f));
                ms.WriteByte(Q8(f.Opacities[i] * 255f));
                ms.WriteByte(Q8(f.Rotations[q + 3] * 128f + 128f));
                for (int k = 0; k < 3; k++) ms.WriteByte(Q8(f.Rotations[q + k] * 128f + 128f));
            }
            return ms.ToArray();
        }
    }

    /// <summary>Feeds damaged inputs to the loaders; the only acceptable outcomes are success or SplatFormatException.</summary>
    public static class Fuzz
    {
        public static int Run(string fileName, byte[] good, int iterations, ulong seed, Dictionary<string, byte[]> siblings = null)
        {
            var r = new Scenes.Rng(seed);
            int rejected = 0;
            var opts = new SplatLoadOptions { MaxSplats = 2 * 1000 * 1000 };
            for (int it = 0; it < iterations; it++)
            {
                byte[] d;
                int mode = (int)(r.Next() % 6);
                if (mode == 0) { d = new byte[r.Next() % (uint)(good.Length + 1)]; Array.Copy(good, d, d.Length); }                 // truncate
                else if (mode == 1) { d = (byte[])good.Clone(); int flips = 1 + (int)(r.Next() % 8); for (int k = 0; k < flips; k++) d[r.Next() % (uint)d.Length] ^= (byte)(1 << (int)(r.Next() % 8)); }
                else if (mode == 2) { d = (byte[])good.Clone(); int o = (int)(r.Next() % (uint)d.Length); int len = Math.Min(d.Length - o, 1 + (int)(r.Next() % 16)); for (int k = 0; k < len; k++) d[o + k] = (byte)r.Next(); }
                else if (mode == 3) { d = (byte[])good.Clone(); int o = (int)(r.Next() % (uint)Math.Min(d.Length, 512)); d[o] = (byte)r.Next(); } // header-biased
                else if (mode == 4) { d = (byte[])good.Clone(); int o = (int)(r.Next() % (uint)d.Length); int len = Math.Min(d.Length - o, 4); for (int k = 0; k < len; k++) d[o + k] = 0xFF; }
                else { d = new byte[good.Length + 64]; Array.Copy(good, d, good.Length); for (int k = good.Length; k < d.Length; k++) d[k] = (byte)r.Next(); }
                if (d.Length == 0) d = new byte[1];
                try
                {
                    var st = new MemorySplatStorage(fileName, d);
                    if (siblings != null) foreach (var kv in siblings) st.Add(kv.Key, kv.Value);
                    using (var src = SplatLoaderRegistry.Open(st, opts))
                    {
                        var f = src.OpenFrame(0);
                        Check(f);
                    }
                }
                catch (SplatFormatException) { rejected++; }
            }
            return rejected;
        }

        /// <summary>A frame that loads from damaged data must still honour the frame contract.</summary>
        public static void Check(GaussianFrame f)
        {
            if (f.Positions.Length < (long)f.Count * 3 || f.Scales.Length < (long)f.Count * 3 || f.Rotations.Length < (long)f.Count * 4 ||
                f.Opacities.Length < f.Count || f.ShDc.Length < (long)f.Count * 3)
                throw new Exception("frame arrays shorter than Count");
            int rest = GaussianFrame.RestCoeffCount(f.ShDegree);
            if (rest > 0 && (f.ShRest == null || f.ShRest.LongLength < (long)f.Count * rest * 3)) throw new Exception("SH array shorter than Count");
            for (int i = 0; i < f.Count; i++)
            {
                for (int k = 0; k < 3; k++)
                {
                    float v = f.Positions[i * 3 + k], s = f.Scales[i * 3 + k];
                    if (float.IsNaN(v) || float.IsInfinity(v)) throw new Exception("non-finite position escaped the loader");
                    if (float.IsNaN(s) || float.IsInfinity(s) || s < 0) throw new Exception("bad scale escaped the loader");
                }
                float o = f.Opacities[i];
                if (!(o >= 0 && o <= 1)) throw new Exception("opacity outside [0,1] escaped the loader");
                float n = 0; for (int k = 0; k < 4; k++) n += f.Rotations[i * 4 + k] * f.Rotations[i * 4 + k];
                if (!(Math.Abs(n - 1) < 1e-3)) throw new Exception("non-unit quaternion escaped the loader");
            }
        }
    }
}
