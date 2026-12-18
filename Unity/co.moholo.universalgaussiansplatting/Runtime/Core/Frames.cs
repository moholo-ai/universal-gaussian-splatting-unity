// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>Coordinate-frame conversions loaders use to reach the common convention.</summary>
    public static class Frames
    {
        // Sign each SH rest coefficient takes when both Y and Z are negated (a half turn about X).
        // Basis order per band: degree 1 (y, z, x); degree 2 (xy, yz, 2zz-xx-yy, xz, xx-yy);
        // degree 3 (y(3xx-yy), xyz, y(4zz-xx-yy), z(2zz-3xx-3yy), x(4zz-xx-yy), z(xx-yy), x(xx-3yy)).
        static readonly sbyte[] YzSign = { -1, -1, 1, -1, 1, 1, -1, 1, -1, 1, -1, -1, 1, -1, 1 };

        /// <summary>Values of the SH basis functions of one band (1..3) for a unit direction, in the package's coefficient order.</summary>
        public static void ShBand(int band, double x, double y, double z, double[] o)
        {
            if (band == 1)
            {
                o[0] = -0.4886025119029199 * y; o[1] = 0.4886025119029199 * z; o[2] = -0.4886025119029199 * x;
            }
            else if (band == 2)
            {
                o[0] = 1.0925484305920792 * x * y; o[1] = -1.0925484305920792 * y * z; o[2] = 0.31539156525252005 * (2 * z * z - x * x - y * y);
                o[3] = -1.0925484305920792 * x * z; o[4] = 0.5462742152960396 * (x * x - y * y);
            }
            else
            {
                double xx = x * x, yy = y * y, zz = z * z;
                o[0] = -0.5900435899266435 * y * (3 * xx - yy); o[1] = 2.890611442640554 * x * y * z; o[2] = -0.4570457994644658 * y * (4 * zz - xx - yy);
                o[3] = 0.3731763325901154 * z * (2 * zz - 3 * xx - 3 * yy); o[4] = -0.4570457994644658 * x * (4 * zz - xx - yy);
                o[5] = 1.445305721320277 * z * (xx - yy); o[6] = -0.5900435899266435 * x * (xx - 3 * yy);
            }
        }

        /// <summary>
        /// Matrix that turns the coefficients of one SH band into those of the same function rotated
        /// by <paramref name="r"/> (row-major 3x3 rotation): new = M * old, M is (2 band + 1) squared, row-major.
        /// Found by matching the function on 2 band + 1 well-spread directions, which is exact for a band.
        /// </summary>
        public static double[] ShRotation(int band, double[] r)
        {
            int n = 2 * band + 1;
            var a = new double[n, 2 * n]; var row = new double[n];
            for (int i = 0; i < n; i++)
            {
                // Sample directions: an uneven spiral. An even one is symmetric enough to make the odd bands singular
                // (its points pair up through the equator), so latitudes and longitudes are both skewed.
                double u = (i + 0.5) / n;
                double zc = 0.93 - 1.55 * Math.Pow(u, 1.3), rad = Math.Sqrt(Math.Max(0, 1 - zc * zc)), phi = i * 2.399963229728653 + 0.37 + 0.11 * i * i;
                double dx = rad * Math.Cos(phi), dy = rad * Math.Sin(phi), dz = zc;
                ShBand(band, dx, dy, dz, row);
                for (int k = 0; k < n; k++) a[i, k] = row[k];
                // the rotated function at d is the old function at R^T d
                double sx = r[0] * dx + r[3] * dy + r[6] * dz, sy = r[1] * dx + r[4] * dy + r[7] * dz, sz = r[2] * dx + r[5] * dy + r[8] * dz;
                ShBand(band, sx, sy, sz, row);
                for (int k = 0; k < n; k++) a[i, n + k] = row[k];
            }
            // Gauss-Jordan with partial pivoting: [A | B] -> [I | A^-1 B]
            for (int c = 0; c < n; c++)
            {
                int piv = c;
                for (int i = c + 1; i < n; i++) if (Math.Abs(a[i, c]) > Math.Abs(a[piv, c])) piv = i;
                if (piv != c) for (int k = 0; k < 2 * n; k++) { double t = a[c, k]; a[c, k] = a[piv, k]; a[piv, k] = t; }
                double d = a[c, c];
                for (int k = 0; k < 2 * n; k++) a[c, k] /= d;
                for (int i = 0; i < n; i++)
                {
                    if (i == c) continue;
                    double f = a[i, c];
                    if (f == 0) continue;
                    for (int k = 0; k < 2 * n; k++) a[i, k] -= f * a[c, k];
                }
            }
            var m = new double[n * n];
            for (int i = 0; i < n; i++) for (int k = 0; k < n; k++) m[i * n + k] = a[i, n + k];
            return m;
        }

        /// <summary>
        /// Rotates a whole frame in place by a proper rotation (row-major 3x3, determinant +1):
        /// positions, orientations and view-dependent colour all turn together.
        /// </summary>
        public static void Rotate(GaussianFrame f, double[] r)
        {
            // rotation as a quaternion (x, y, z, w)
            double qw, qx, qy, qz, tr = r[0] + r[4] + r[8];
            if (tr > 0) { double k = Math.Sqrt(tr + 1) * 2; qw = k / 4; qx = (r[7] - r[5]) / k; qy = (r[2] - r[6]) / k; qz = (r[3] - r[1]) / k; }
            else if (r[0] > r[4] && r[0] > r[8]) { double k = Math.Sqrt(1 + r[0] - r[4] - r[8]) * 2; qw = (r[7] - r[5]) / k; qx = k / 4; qy = (r[1] + r[3]) / k; qz = (r[2] + r[6]) / k; }
            else if (r[4] > r[8]) { double k = Math.Sqrt(1 + r[4] - r[0] - r[8]) * 2; qw = (r[2] - r[6]) / k; qx = (r[1] + r[3]) / k; qy = k / 4; qz = (r[5] + r[7]) / k; }
            else { double k = Math.Sqrt(1 + r[8] - r[0] - r[4]) * 2; qw = (r[3] - r[1]) / k; qx = (r[2] + r[6]) / k; qy = (r[5] + r[7]) / k; qz = k / 4; }
            int n = f.Count;
            for (int i = 0; i < n; i++)
            {
                int p = i * 3, q = i * 4;
                double x = f.Positions[p], y = f.Positions[p + 1], z = f.Positions[p + 2];
                f.Positions[p] = (float)(r[0] * x + r[1] * y + r[2] * z);
                f.Positions[p + 1] = (float)(r[3] * x + r[4] * y + r[5] * z);
                f.Positions[p + 2] = (float)(r[6] * x + r[7] * y + r[8] * z);
                double ax = f.Rotations[q], ay = f.Rotations[q + 1], az = f.Rotations[q + 2], aw = f.Rotations[q + 3];
                f.Rotations[q] = (float)(qw * ax + qx * aw + qy * az - qz * ay);
                f.Rotations[q + 1] = (float)(qw * ay - qx * az + qy * aw + qz * ax);
                f.Rotations[q + 2] = (float)(qw * az + qx * ay - qy * ax + qz * aw);
                f.Rotations[q + 3] = (float)(qw * aw - qx * ax - qy * ay - qz * az);
            }
            int rest = GaussianFrame.RestCoeffCount(f.ShDegree);
            if (rest == 0 || f.ShRest == null) return;
            var tmp = new double[7 * 3];
            int first = 0;
            for (int band = 1; band <= f.ShDegree; band++)
            {
                int m = 2 * band + 1;
                double[] mat = ShRotation(band, r);
                for (int i = 0; i < n; i++)
                {
                    long b = ((long)i * rest + first) * 3;
                    for (int row = 0; row < m; row++)
                    {
                        double c0 = 0, c1 = 0, c2 = 0;
                        for (int k = 0; k < m; k++) { double w = mat[row * m + k]; c0 += w * f.ShRest[b + k * 3]; c1 += w * f.ShRest[b + k * 3 + 1]; c2 += w * f.ShRest[b + k * 3 + 2]; }
                        tmp[row * 3] = c0; tmp[row * 3 + 1] = c1; tmp[row * 3 + 2] = c2;
                    }
                    for (int k = 0; k < m * 3; k++) f.ShRest[b + k] = (float)tmp[k];
                }
                first += m;
            }
        }

        /// <summary>
        /// Converts between a Y-up / Z-back frame (glTF, SPZ) and the common Y-down / Z-forward
        /// frame, in place. The conversion is a half turn about X, so it is its own inverse.
        /// </summary>
        public static void FlipYZ(GaussianFrame f)
        {
            int n = f.Count;
            for (int i = 0; i < n; i++)
            {
                f.Positions[i * 3 + 1] = -f.Positions[i * 3 + 1]; f.Positions[i * 3 + 2] = -f.Positions[i * 3 + 2];
                f.Rotations[i * 4 + 1] = -f.Rotations[i * 4 + 1]; f.Rotations[i * 4 + 2] = -f.Rotations[i * 4 + 2];
            }
            int rest = GaussianFrame.RestCoeffCount(f.ShDegree);
            if (rest == 0 || f.ShRest == null) return;
            for (int i = 0; i < n; i++)
            {
                long b = (long)i * rest * 3;
                for (int k = 0; k < rest; k++)
                    if (YzSign[k] < 0) { f.ShRest[b + k * 3] = -f.ShRest[b + k * 3]; f.ShRest[b + k * 3 + 1] = -f.ShRest[b + k * 3 + 1]; f.ShRest[b + k * 3 + 2] = -f.ShRest[b + k * 3 + 2]; }
            }
        }
    }
}
