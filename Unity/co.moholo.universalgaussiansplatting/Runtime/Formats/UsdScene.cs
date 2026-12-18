// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>One attribute value as the splat reader needs it: numbers flattened to floats or doubles, or strings.</summary>
    public sealed class UsdValue
    {
        public string TypeName = "";
        public float[] Floats;       // numeric arrays (float / half / double / int), flattened
        public double[] Doubles;     // scalars and small tuples (transforms)
        public string[] Strings;     // token / string values and arrays
        public int TupleSize = 1;
    }

    /// <summary>A prim of the composed-free view the reader builds: type, parent and authored attributes.</summary>
    public sealed class UsdPrim
    {
        public string Name = "", TypeName = "";
        public int Parent = -1;
        public readonly Dictionary<string, UsdValue> Attributes = new Dictionary<string, UsdValue>(StringComparer.Ordinal);
    }

    /// <summary>What both the text and the binary reader produce.</summary>
    public sealed class UsdScene
    {
        public readonly List<UsdPrim> Prims = new List<UsdPrim>();
        public string UpAxis = "Y";
        public double MetersPerUnit = 1.0;
    }

    /// <summary>Turns the gaussian-splat prims of a parsed USD layer into one frame in the common convention.</summary>
    public static class UsdSplats
    {
        public const string PrimType = "ParticleField3DGaussianSplat";

        static UsdValue Pick(UsdPrim p, string name, int tuple, long count)
        {
            // the float attribute wins over its half twin; an attribute shorter than the particle count is ignored
            foreach (string n in new[] { name, name + "h" })
            {
                UsdValue v;
                if (p.Attributes.TryGetValue(n, out v) && v.Floats != null && v.Floats.LongLength >= count * tuple && v.Floats.Length > 0) return v;
            }
            return null;
        }

        public static GaussianFrame Build(UsdScene scene, SplatLoadOptions options, out string notes)
        {
            var parts = new List<GaussianFrame>(); notes = ""; long total = 0;
            for (int pi = 0; pi < scene.Prims.Count; pi++)
            {
                UsdPrim prim = scene.Prims[pi];
                if (prim.TypeName != PrimType) continue;
                UsdValue pos = null;
                foreach (string n in new[] { "positions", "positionsh" })
                {
                    UsdValue v;
                    if (prim.Attributes.TryGetValue(n, out v) && v.Floats != null && v.Floats.Length >= 3) { pos = v; break; }
                }
                if (pos == null) continue;
                int n3 = pos.Floats.Length / 3;
                total += n3;
                SplatLoaderRegistry.CheckCount("USD", total, 0, 0, options);

                int fileDegree = 3; UsdValue dv;
                if (prim.Attributes.TryGetValue("radiance:sphericalHarmonicsDegree", out dv) && dv.Doubles != null && dv.Doubles.Length > 0) fileDegree = (int)dv.Doubles[0];
                if (fileDegree < 0 || fileDegree > 8) throw new SplatFormatException("USD: invalid spherical-harmonics degree " + fileDegree + ".");
                int perParticle = (fileDegree + 1) * (fileDegree + 1);
                UsdValue sh = Pick(prim, "radiance:sphericalHarmonicsCoefficients", 3 * perParticle, n3);
                if (sh == null) fileDegree = 0;
                int degree = Math.Min(Math.Min(fileDegree, 3), Math.Max(0, options.MaxShDegree));
                if (fileDegree > 3) notes += "; SH degree " + fileDegree + " reduced to 3";
                var f = new GaussianFrame(n3, degree);
                Array.Copy(pos.Floats, f.Positions, n3 * 3);
                UsdValue rot = Pick(prim, "orientations", 4, n3), scale = Pick(prim, "scales", 3, n3), op = Pick(prim, "opacities", 1, n3);
                int keep = GaussianFrame.RestCoeffCount(degree);
                for (int i = 0; i < n3; i++)
                {
                    int p = i * 3, q = i * 4;
                    if (rot != null) { f.Rotations[q] = rot.Floats[q]; f.Rotations[q + 1] = rot.Floats[q + 1]; f.Rotations[q + 2] = rot.Floats[q + 2]; f.Rotations[q + 3] = rot.Floats[q + 3]; }
                    else f.Rotations[q + 3] = 1f;
                    if (scale != null) { f.Scales[p] = scale.Floats[p]; f.Scales[p + 1] = scale.Floats[p + 1]; f.Scales[p + 2] = scale.Floats[p + 2]; }
                    else f.Scales[p] = f.Scales[p + 1] = f.Scales[p + 2] = 1f;
                    f.Opacities[i] = op != null ? op.Floats[i] : 1f;
                    if (sh != null)
                    {
                        long b = (long)i * perParticle * 3;
                        f.ShDc[p] = sh.Floats[b]; f.ShDc[p + 1] = sh.Floats[b + 1]; f.ShDc[p + 2] = sh.Floats[b + 2];
                        if (keep > 0) Array.Copy(sh.Floats, b + 3, f.ShRest, (long)i * keep * 3, keep * 3);
                    }
                    // without SH data the schema's default signal is mid grey, which is a zero DC coefficient
                }
                double[] world = WorldMatrix(scene, pi);
                Transform(f, world, ref notes);
                parts.Add(f);
            }
            if (parts.Count == 0)
                throw new SplatFormatException("USD: the file has no " + PrimType + " prim with positions. It is a regular USD scene, not a gaussian splat.");
            GaussianFrame all = parts.Count == 1 ? parts[0] : Merge(parts);
            // stage frame -> common frame
            if (scene.UpAxis == "Z") Frames.Rotate(all, new double[] { 1, 0, 0, 0, 0, -1, 0, 1, 0 });
            else Frames.FlipYZ(all);
            if (scene.MetersPerUnit > 0 && Math.Abs(scene.MetersPerUnit - 1.0) > 1e-9)
            {
                float s = (float)scene.MetersPerUnit;
                for (long i = 0; i < all.Positions.LongLength; i++) { all.Positions[i] *= s; all.Scales[i] *= s; }
                notes += "; scaled to metres (" + scene.MetersPerUnit.ToString(System.Globalization.CultureInfo.InvariantCulture) + " per unit)";
            }
            notes = ("up axis " + scene.UpAxis + notes).Trim(' ', ';');
            return all;
        }

        static GaussianFrame Merge(List<GaussianFrame> parts)
        {
            long total = 0; int degree = 0;
            foreach (var p in parts) { total += p.Count; degree = Math.Max(degree, p.ShDegree); }
            var f = new GaussianFrame((int)total, degree);
            int rest = GaussianFrame.RestCoeffCount(degree), at = 0;
            foreach (var p in parts)
            {
                Array.Copy(p.Positions, 0, f.Positions, at * 3, p.Count * 3); Array.Copy(p.Scales, 0, f.Scales, at * 3, p.Count * 3);
                Array.Copy(p.Rotations, 0, f.Rotations, at * 4, p.Count * 4); Array.Copy(p.Opacities, 0, f.Opacities, at, p.Count);
                Array.Copy(p.ShDc, 0, f.ShDc, at * 3, p.Count * 3);
                int pr = GaussianFrame.RestCoeffCount(p.ShDegree);
                for (int i = 0; i < p.Count && pr > 0; i++) Array.Copy(p.ShRest, (long)i * pr * 3, f.ShRest, ((long)at + i) * rest * 3, pr * 3);
                at += p.Count;
            }
            return f;
        }

        // ---- transforms: 4x4, row-major, acting on column vectors (p' = M p) ----
        static double[] Identity() { return new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }; }

        static double[] Mul(double[] a, double[] b)
        {
            var r = new double[16];
            for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) { double s = 0; for (int k = 0; k < 4; k++) s += a[i * 4 + k] * b[k * 4 + j]; r[i * 4 + j] = s; }
            return r;
        }

        static double[] RotAxis(int axis, double degrees)
        {
            double c = Math.Cos(degrees * Math.PI / 180), s = Math.Sin(degrees * Math.PI / 180);
            double[] m = Identity();
            int a = (axis + 1) % 3, b = (axis + 2) % 3;
            m[a * 4 + a] = c; m[a * 4 + b] = -s; m[b * 4 + a] = s; m[b * 4 + b] = c;
            return m;
        }

        static double[] Invert(double[] m)
        {
            var a = new double[4, 8];
            for (int i = 0; i < 4; i++) { for (int j = 0; j < 4; j++) a[i, j] = m[i * 4 + j]; a[i, 4 + i] = 1; }
            for (int c = 0; c < 4; c++)
            {
                int piv = c;
                for (int i = c + 1; i < 4; i++) if (Math.Abs(a[i, c]) > Math.Abs(a[piv, c])) piv = i;
                if (Math.Abs(a[piv, c]) < 1e-300) throw new SplatFormatException("USD: a transform cannot be inverted.");
                if (piv != c) for (int k = 0; k < 8; k++) { double t = a[c, k]; a[c, k] = a[piv, k]; a[piv, k] = t; }
                double d = a[c, c];
                for (int k = 0; k < 8; k++) a[c, k] /= d;
                for (int i = 0; i < 4; i++) { if (i == c) continue; double f = a[i, c]; for (int k = 0; k < 8; k++) a[i, k] -= f * a[c, k]; }
            }
            var r = new double[16];
            for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) r[i * 4 + j] = a[i, 4 + j];
            return r;
        }

        static double[] OpMatrix(UsdPrim prim, string op)
        {
            UsdValue v;
            if (!prim.Attributes.TryGetValue(op, out v)) return Identity();
            double[] d = v.Doubles;
            if (d == null && v.Floats != null) { d = new double[v.Floats.Length]; for (int i = 0; i < d.Length; i++) d[i] = v.Floats[i]; }
            if (d == null) return Identity();
            string kind = op.Substring("xformOp:".Length);
            int colon = kind.IndexOf(':'); if (colon >= 0) kind = kind.Substring(0, colon);
            double[] m = Identity();
            switch (kind)
            {
                case "translate": if (d.Length >= 3) { m[3] = d[0]; m[7] = d[1]; m[11] = d[2]; } return m;
                case "scale": if (d.Length >= 3) { m[0] = d[0]; m[5] = d[1]; m[10] = d[2]; } return m;
                case "rotateX": return d.Length >= 1 ? RotAxis(0, d[0]) : m;
                case "rotateY": return d.Length >= 1 ? RotAxis(1, d[0]) : m;
                case "rotateZ": return d.Length >= 1 ? RotAxis(2, d[0]) : m;
                case "orient":
                    if (d.Length >= 4)
                    {
                        // stored (x, y, z, w) by both readers
                        double x = d[0], y = d[1], z = d[2], w = d[3], n = Math.Sqrt(x * x + y * y + z * z + w * w);
                        if (n > 0) { x /= n; y /= n; z /= n; w /= n; }
                        m[0] = 1 - 2 * (y * y + z * z); m[1] = 2 * (x * y - w * z); m[2] = 2 * (x * z + w * y);
                        m[4] = 2 * (x * y + w * z); m[5] = 1 - 2 * (x * x + z * z); m[6] = 2 * (y * z - w * x);
                        m[8] = 2 * (x * z - w * y); m[9] = 2 * (y * z + w * x); m[10] = 1 - 2 * (x * x + y * y);
                    }
                    return m;
                case "transform":
                    if (d.Length >= 16) { for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) m[i * 4 + j] = d[j * 4 + i]; } // file is row-vector form
                    return m;
            }
            if (kind.Length == 9 && kind.StartsWith("rotate") && d.Length >= 3)
            {
                // rotateXYZ: about X first, then Y, then Z  ->  R = Rz * Ry * Rx for column vectors
                double[] r = Identity();
                for (int k = 0; k < 3; k++)
                {
                    int axis = kind[6 + k] - 'X';
                    if (axis < 0 || axis > 2) return Identity();
                    r = Mul(RotAxis(axis, d[axis]), r);
                }
                return r;
            }
            return m;
        }

        static double[] LocalMatrix(UsdPrim prim, out bool reset)
        {
            reset = false; UsdValue order;
            double[] m = Identity();
            if (!prim.Attributes.TryGetValue("xformOpOrder", out order) || order.Strings == null) return m;
            foreach (string raw in order.Strings)
            {
                if (raw == "!resetXformStack!") { reset = true; continue; }
                bool inv = raw.StartsWith("!invert!");
                string op = inv ? raw.Substring(8) : raw;
                double[] o = OpMatrix(prim, op);
                m = Mul(m, inv ? Invert(o) : o);
            }
            return m;
        }

        static double[] WorldMatrix(UsdScene scene, int prim)
        {
            double[] m = Identity(); int guard = 0;
            for (int p = prim; p >= 0 && guard++ < 1024; p = scene.Prims[p].Parent)
            {
                bool reset;
                m = Mul(LocalMatrix(scene.Prims[p], out reset), m);
                if (reset) break;
            }
            return m;
        }

        /// <summary>Applies a 4x4 (row-major, column vectors) with rotation, uniform scale and translation to a frame.</summary>
        public static void Transform(GaussianFrame f, double[] m, ref string notes)
        {
            bool identity = true; double[] id = Identity();
            for (int i = 0; i < 16; i++) if (Math.Abs(m[i] - id[i]) > 1e-12) identity = false;
            if (identity) return;
            double sx = Math.Sqrt(m[0] * m[0] + m[4] * m[4] + m[8] * m[8]), sy = Math.Sqrt(m[1] * m[1] + m[5] * m[5] + m[9] * m[9]), sz = Math.Sqrt(m[2] * m[2] + m[6] * m[6] + m[10] * m[10]);
            if (sx < 1e-12 || sy < 1e-12 || sz < 1e-12) throw new SplatFormatException("A transform in the file has zero scale.");
            double s = Math.Pow(sx * sy * sz, 1.0 / 3.0);
            if (Math.Abs(sx - sy) > 1e-4 * s || Math.Abs(sx - sz) > 1e-4 * s) notes += "; non-uniform scale approximated";
            double[] r = { m[0] / sx, m[1] / sy, m[2] / sz, m[4] / sx, m[5] / sy, m[6] / sz, m[8] / sx, m[9] / sy, m[10] / sz };
            double det = r[0] * (r[4] * r[8] - r[5] * r[7]) - r[1] * (r[3] * r[8] - r[5] * r[6]) + r[2] * (r[3] * r[7] - r[4] * r[6]);
            if (det < 0) { notes += "; mirrored transform not applied to orientation"; }
            else Frames.Rotate(f, r);
            for (int i = 0; i < f.Count; i++)
            {
                int p = i * 3;
                if (det < 0)
                {
                    double x = f.Positions[p], y = f.Positions[p + 1], z = f.Positions[p + 2];
                    f.Positions[p] = (float)(m[0] * x + m[1] * y + m[2] * z + m[3]); f.Positions[p + 1] = (float)(m[4] * x + m[5] * y + m[6] * z + m[7]); f.Positions[p + 2] = (float)(m[8] * x + m[9] * y + m[10] * z + m[11]);
                }
                else
                {
                    f.Positions[p] = (float)(f.Positions[p] * s + m[3]); f.Positions[p + 1] = (float)(f.Positions[p + 1] * s + m[7]); f.Positions[p + 2] = (float)(f.Positions[p + 2] * s + m[11]);
                }
                f.Scales[p] = (float)(f.Scales[p] * s); f.Scales[p + 1] = (float)(f.Scales[p + 1] * s); f.Scales[p + 2] = (float)(f.Scales[p + 2] * s);
            }
        }
    }
}
