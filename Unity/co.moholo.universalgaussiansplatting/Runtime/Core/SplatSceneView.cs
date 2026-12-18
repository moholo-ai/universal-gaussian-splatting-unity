// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Finds what a person would look at in a capture, in the data's own space. The subject is where
    /// the fine, opaque gaussians are (backgrounds are made of few large ones); "up" is the dominant
    /// normal of the flat gaussians around it (by area, that is the ground the subject stands on).
    /// Captures are rarely axis-aligned and often carry far-away background, so neither the bounds
    /// nor the file's axes are a safe way to place a camera.
    /// </summary>
    public static class SplatSceneView
    {
        /// <summary>
        /// The "up" direction around a known centre, from surface orientation: flat gaussians lie on surfaces, and by area most
        /// surface around a subject is the ground it stands on. Returns the dominant normal of the flat, opaque gaussians.
        /// </summary>
        public static double[] UpAround(GaussianFrame f, double[] centre, double radius)
        {
            double[,] c = new double[3, 3]; int step = Math.Max(1, f.Count / 1500000);
            for (int i = 0; i < f.Count; i += step)
            {
                if (f.Opacities[i] < 0.5f) continue;
                double dx = f.Positions[i * 3] - centre[0], dy = f.Positions[i * 3 + 1] - centre[1], dz = f.Positions[i * 3 + 2] - centre[2];
                if (dx * dx + dy * dy + dz * dz > radius * radius) continue;
                double s0 = f.Scales[i * 3], s1 = f.Scales[i * 3 + 1], s2 = f.Scales[i * 3 + 2];
                int thin = s0 <= s1 && s0 <= s2 ? 0 : s1 <= s2 ? 1 : 2;
                double smin = Math.Min(s0, Math.Min(s1, s2)), smid = s0 + s1 + s2 - smin - Math.Max(s0, Math.Max(s1, s2));
                if (smin > 0.35 * smid) continue; // not flat enough to have a normal
                double x = f.Rotations[i * 4], y = f.Rotations[i * 4 + 1], z = f.Rotations[i * 4 + 2], w = f.Rotations[i * 4 + 3];
                double[] nrm = thin == 0 ? new[] { 1 - 2 * (y * y + z * z), 2 * (x * y + w * z), 2 * (x * z - w * y) }
                             : thin == 1 ? new[] { 2 * (x * y - w * z), 1 - 2 * (x * x + z * z), 2 * (y * z + w * x) }
                                         : new[] { 2 * (x * z + w * y), 2 * (y * z - w * x), 1 - 2 * (x * x + y * y) };
                double area = (s0 * s1 * s2) / Math.Max(smin, 1e-12);
                for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) c[a, b] += area * nrm[a] * nrm[b];
            }
            // largest axis by power iteration
            double[] v = { 0.3, -0.8, 0.5 };
            for (int it = 0; it < 200; it++)
            {
                double[] t = new double[3];
                for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) t[a] += c[a, b] * v[b];
                double n = Math.Sqrt(t[0] * t[0] + t[1] * t[1] + t[2] * t[2]);
                if (n < 1e-30) break;
                for (int a = 0; a < 3; a++) v[a] = t[a] / n;
            }
            if (v[1] > 0) { v[0] = -v[0]; v[1] = -v[1]; v[2] = -v[2]; }
            return v;
        }

        public static void Find(GaussianFrame f, out double[] centre, out double[] up, out double radius)
        {
            int n = f.Count, step = Math.Max(1, n / 400000), m = 0;
            var size = new float[n / step + 1];
            for (int i = 0; i < n; i += step) size[m++] = Math.Max(f.Scales[i * 3], Math.Max(f.Scales[i * 3 + 1], f.Scales[i * 3 + 2]));
            var sorted = (float[])size.Clone(); Array.Sort(sorted, 0, m);
            float fine = sorted[(int)(m * 0.35)];
            // robust centre: per-axis median of the fine, opaque gaussians
            var xs = new float[m]; var ys = new float[m]; var zs = new float[m]; int k = 0;
            for (int i = 0, j = 0; i < n; i += step, j++)
            {
                if (size[j] > fine || f.Opacities[i] < 0.5f) continue;
                xs[k] = f.Positions[i * 3]; ys[k] = f.Positions[i * 3 + 1]; zs[k] = f.Positions[i * 3 + 2]; k++;
            }
            if (k < 16) { centre = new double[3]; up = new[] { 0.0, -1, 0 }; radius = 1; return; }
            var sx = new float[k]; var sy = new float[k]; var sz = new float[k];
            Array.Copy(xs, sx, k); Array.Copy(ys, sy, k); Array.Copy(zs, sz, k);
            Array.Sort(sx); Array.Sort(sy); Array.Sort(sz);
            centre = new double[] { sx[k / 2], sy[k / 2], sz[k / 2] };
            // radius: the distance that holds 60 % of the fine gaussians
            var dist = new float[k];
            for (int i = 0; i < k; i++) { double dx = xs[i] - centre[0], dy = ys[i] - centre[1], dz = zs[i] - centre[2]; dist[i] = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz); }
            var ds = (float[])dist.Clone(); Array.Sort(ds);
            radius = Math.Max(1e-3, ds[(int)(k * 0.6)]);
            // covariance of the fine gaussians inside 1.5 radii; its weakest axis is "up"
            double[,] c = new double[3, 3]; int used = 0;
            for (int i = 0; i < k; i++)
            {
                if (dist[i] > radius * 1.5) continue;
                double[] d = { xs[i] - centre[0], ys[i] - centre[1], zs[i] - centre[2] };
                for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) c[a, b] += d[a] * d[b];
                used++;
            }
            up = UpAround(f, centre, radius * 1.5);
            if (double.IsNaN(up[0] + up[1] + up[2]) || Math.Abs(up[0] * up[0] + up[1] * up[1] + up[2] * up[2] - 1) > 1e-3)
            {
                // no flat gaussians to read a surface from: fall back to the direction of least spread
                up = SmallestAxis(c);
                if (up[1] > 0) { up[0] = -up[0]; up[1] = -up[1]; up[2] = -up[2]; }
            }
        }

        /// <summary>Eigenvector of the smallest eigenvalue of a symmetric 3x3, by inverse power iteration on a shifted matrix.</summary>
        static double[] SmallestAxis(double[,] c)
        {
            double tr = c[0, 0] + c[1, 1] + c[2, 2];
            // power iteration on (tr * I - C) converges to the smallest axis of C
            double[] v = { 0.3, -0.8, 0.5 };
            for (int it = 0; it < 200; it++)
            {
                double[] w = new double[3];
                for (int a = 0; a < 3; a++) { w[a] = tr * v[a]; for (int b = 0; b < 3; b++) w[a] -= c[a, b] * v[b]; }
                double nrm = Math.Sqrt(w[0] * w[0] + w[1] * w[1] + w[2] * w[2]);
                if (nrm < 1e-30) break;
                for (int a = 0; a < 3; a++) v[a] = w[a] / nrm;
            }
            return v;
        }
    }
}
