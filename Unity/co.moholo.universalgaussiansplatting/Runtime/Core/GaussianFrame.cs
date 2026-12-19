// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// One frame of gaussians in the common convention every loader normalises to.
    ///
    /// Convention (identical in the C# and C++ implementations):
    ///  - Coordinate system: right-handed, +X right, +Y down, +Z forward (the convention of the
    ///    original 3DGS training output). Engine glue applies one fixed matrix to reach engine space.
    ///  - Positions: 3 floats per gaussian.
    ///  - Scales: 3 floats, LINEAR (already exponentiated), always > 0.
    ///  - Rotations: 4 floats, order (x, y, z, w), unit length.
    ///  - Opacities: 1 float, LINEAR in [0, 1] (already through the sigmoid).
    ///  - ShDc: 3 floats, the raw degree-0 SH coefficient (display colour = 0.5 + 0.2820948 * dc).
    ///  - ShRest: RestCoeffCount(ShDegree) * 3 floats per gaussian, coefficient-major:
    ///    [gaussian][coefficient][r, g, b]. Null when ShDegree == 0.
    /// </summary>
    public sealed class GaussianFrame
    {
        public const float ShC0 = 0.28209479177387814f;

        public int Count;
        public float[] Positions;
        public float[] Scales;
        public float[] Rotations;
        public float[] Opacities;
        public float[] ShDc;
        public float[] ShRest;
        public int ShDegree;
        /// <summary>
        /// Optional: the SH degree of each gaussian (0..ShDegree). Coefficients that are zero may be skipped: a gaussian's
        /// coefficients above its own degree are ignored, and a renderer need not evaluate them. Null means every gaussian
        /// uses <see cref="ShDegree"/>. <see cref="DetectShDegrees"/> derives the degrees from the coefficients themselves.
        /// </summary>
        public byte[] ShDegrees;

        /// <summary>
        /// Creates another pose sharing all attribute arrays except positions. For an IPositionOnlySource,
        /// keep the returned frame and all shared arrays immutable for the lifetime of the source.
        /// </summary>
        public GaussianFrame WithPositions(float[] xyz)
        {
            if (xyz == null) throw new ArgumentNullException(nameof(xyz));
            if (xyz.LongLength != 3L * Count) throw new ArgumentException("Expected three coordinates per Gaussian.", nameof(xyz));
            var pose = (GaussianFrame)MemberwiseClone();
            pose.Positions = xyz;
            return pose;
        }

        internal bool SharesAttributes(GaussianFrame other)
        {
            return other != null && Count > 0 && Count == other.Count && ShDegree == other.ShDegree &&
                ShDegrees == null && other.ShDegrees == null && Positions != null && Positions.LongLength == 3L * Count &&
                ReferenceEquals(Scales, other.Scales) && ReferenceEquals(Rotations, other.Rotations) &&
                ReferenceEquals(Opacities, other.Opacities) && ReferenceEquals(ShDc, other.ShDc) &&
                ReferenceEquals(ShRest, other.ShRest);
        }

        /// <summary>
        /// Finds, per gaussian, the lowest SH degree that reproduces its colour: bands whose coefficients are all at most
        /// <paramref name="tolerance"/> in magnitude are dropped (0 = only bands that are exactly zero, which changes
        /// nothing in the image). Returns null when no gaussian can go below <see cref="ShDegree"/>.
        /// </summary>
        public byte[] DetectShDegrees(float tolerance = 0f)
        {
            if (ShDegree <= 0 || ShRest == null || Count == 0) return null;
            var result = new byte[Count];
            return DetectShDegrees(tolerance, result, 0) ? result : null;
        }

        /// <summary>
        /// The same per-gaussian degrees, written to <paramref name="result"/> from <paramref name="offset"/> on (Count entries);
        /// true when any gaussian can go below <see cref="ShDegree"/>. For a source that is converted in pieces.
        /// </summary>
        public bool DetectShDegrees(float tolerance, byte[] result, long offset)
        {
            if (ShDegree <= 0 || ShRest == null)
            {
                for (int i = 0; i < Count; i++) result[offset + i] = 0;
                return false;
            }
            int rest = RestCoeffCount(ShDegree) * 3;
            bool any = false;
            for (int i = 0; i < Count; i++)
            {
                long o = (long)i * rest; int d = ShDegree;
                for (; d > 0; d--)
                {
                    int from = RestCoeffCount(d - 1) * 3, to = RestCoeffCount(d) * 3; bool used = false;
                    for (int k = from; k < to; k++) { float v = ShRest[o + k]; if (v > tolerance || v < -tolerance || float.IsNaN(v)) { used = true; break; } }
                    if (used) break;
                }
                result[offset + i] = (byte)d; if (d < ShDegree) any = true;
            }
            return any;
        }

        public GaussianFrame() { }

        public GaussianFrame(int count, int shDegree)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            if (shDegree < 0 || shDegree > 3) throw new ArgumentOutOfRangeException(nameof(shDegree));
            Count = count;
            ShDegree = shDegree;
            Positions = new float[(long)count * 3];
            Scales = new float[(long)count * 3];
            Rotations = new float[(long)count * 4];
            Opacities = new float[count];
            ShDc = new float[(long)count * 3];
            int rest = RestCoeffCount(shDegree);
            ShRest = rest > 0 ? new float[(long)count * rest * 3] : null;
        }

        /// <summary>Number of SH coefficients above degree 0 for a degree (0, 3, 8 or 15).</summary>
        public static int RestCoeffCount(int degree)
        {
            return (degree + 1) * (degree + 1) - 1;
        }

        /// <summary>SH degree that holds a given number of rest coefficients, or -1.</summary>
        public static int DegreeForRestCoeffs(int restCoeffs)
        {
            switch (restCoeffs)
            {
                case 0: return 0;
                case 3: return 1;
                case 8: return 2;
                case 15: return 3;
                default: return -1;
            }
        }

        /// <summary>Computes the axis-aligned bounds of the gaussian centres (finite values only).</summary>
        public void ComputeBounds(out float minX, out float minY, out float minZ, out float maxX, out float maxY, out float maxZ)
        {
            // per chunk on several threads, then merged (minimum and maximum do not depend on the order)
            var b = new float[] { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity };
            float[] pos = Positions;
            SplatParallel.For(Count, (from, to) =>
            {
                float x0 = float.PositiveInfinity, y0 = x0, z0 = x0, x1 = float.NegativeInfinity, y1 = x1, z1 = x1;
                for (int i = from; i < to; i++)
                {
                    float x = pos[i * 3], y = pos[i * 3 + 1], z = pos[i * 3 + 2];
                    if (float.IsNaN(x + y + z) || float.IsInfinity(x + y + z)) continue;
                    if (x < x0) x0 = x; if (x > x1) x1 = x;
                    if (y < y0) y0 = y; if (y > y1) y1 = y;
                    if (z < z0) z0 = z; if (z > z1) z1 = z;
                }
                lock (b)
                {
                    if (x0 < b[0]) b[0] = x0; if (y0 < b[1]) b[1] = y0; if (z0 < b[2]) b[2] = z0;
                    if (x1 > b[3]) b[3] = x1; if (y1 > b[4]) b[4] = y1; if (z1 > b[5]) b[5] = z1;
                }
            });
            minX = b[0]; minY = b[1]; minZ = b[2]; maxX = b[3]; maxY = b[4]; maxZ = b[5];
            if (minX > maxX) { minX = minY = minZ = maxX = maxY = maxZ = 0f; }
        }

        /// <summary>
        /// Bounds of the bulk of the scene: per axis, the range between the given low and high
        /// quantiles of the gaussian centres (estimated from an evenly spaced sample). Captures
        /// often carry a few far-away gaussians that make the full bounds useless for framing.
        /// </summary>
        public void ComputeCoreBounds(float lowQuantile, float highQuantile, out float minX, out float minY, out float minZ, out float maxX, out float maxY, out float maxZ)
        {
            minX = minY = minZ = maxX = maxY = maxZ = 0f;
            if (Count == 0) return;
            int samples = Math.Min(Count, 65536);
            long stride = Math.Max(1, Count / samples);
            var axis = new float[samples];
            float[] lo = new float[3], hi = new float[3];
            for (int k = 0; k < 3; k++)
            {
                int m = 0;
                for (long i = 0; i < Count && m < samples; i += stride)
                {
                    float v = Positions[i * 3 + k];
                    if (!float.IsNaN(v) && !float.IsInfinity(v)) axis[m++] = v;
                }
                if (m == 0) continue;
                // the two order statistics a full sort would give, found by selection (the sort was most of a small scene's load)
                // (the smaller index first: after it is selected, the elements from it on are the largest ones, in which the
                // larger index is selected)
                int a = Math.Min(m - 1, Math.Max(0, (int)(lowQuantile * (m - 1)))), b = Math.Min(m - 1, Math.Max(0, (int)(highQuantile * (m - 1))));
                if (a <= b) { lo[k] = Select(axis, 0, m - 1, a); hi[k] = Select(axis, a, m - 1, b); }
                else { hi[k] = Select(axis, 0, m - 1, b); lo[k] = Select(axis, b, m - 1, a); }
            }
            minX = lo[0]; minY = lo[1]; minZ = lo[2]; maxX = hi[0]; maxY = hi[1]; maxZ = hi[2];
        }

        /// <summary>
        /// The value that would be at index <paramref name="k"/> if a[left..right] were sorted (no NaN in the range); afterwards
        /// a[left..k-1] are at most and a[k+1..right] at least that value. Hoare partitioning with a median-of-three pivot.
        /// </summary>
        internal static float Select(float[] a, int left, int right, int k)
        {
            while (right > left)
            {
                int mid = left + ((right - left) >> 1);
                // median of three into a[mid]
                if (a[mid] < a[left]) Swap(a, mid, left);
                if (a[right] < a[left]) Swap(a, right, left);
                if (a[right] < a[mid]) Swap(a, right, mid);
                float pivot = a[mid];
                int i = left, j = right;
                while (i <= j)
                {
                    while (a[i] < pivot) i++;
                    while (a[j] > pivot) j--;
                    if (i <= j) { Swap(a, i, j); i++; j--; }
                }
                if (k <= j) right = j;
                else if (k >= i) left = i;
                else return a[k];
            }
            return a[k];
        }

        static void Swap(float[] a, int i, int j) { float t = a[i]; a[i] = a[j]; a[j] = t; }

        /// <summary>
        /// Brings a frame a loader filled into a state the renderer can always consume:
        /// unit quaternions, positive finite scales, opacity in [0,1], finite values everywhere.
        /// Returns the number of gaussians that had to be repaired.
        /// </summary>
        public int Sanitize()
        {
            int repaired = 0;
            long restPer = ShRest != null && Count > 0 ? ShRest.LongLength / Count : 0;
            SplatParallel.For(Count, (from, to) =>
            {
                int local = 0;
                for (int i = from; i < to; i++)
                {
                    bool bad = false;
                    int p = i * 3, q = i * 4;
                    for (int k = 0; k < 3; k++)
                    {
                        float v = Positions[p + k];
                        if (float.IsNaN(v) || float.IsInfinity(v)) { Positions[p + k] = 0f; Opacities[i] = 0f; bad = true; }
                        float s = Scales[p + k];
                        if (float.IsNaN(s) || float.IsInfinity(s) || s < 0f) { Scales[p + k] = 0f; Opacities[i] = 0f; bad = true; }
                        else if (s > 1e18f) { Scales[p + k] = 1e18f; }
                        float c = ShDc[p + k];
                        if (float.IsNaN(c) || float.IsInfinity(c)) { ShDc[p + k] = 0f; bad = true; }
                    }
                    float x = Rotations[q], y = Rotations[q + 1], z = Rotations[q + 2], w = Rotations[q + 3];
                    float n = x * x + y * y + z * z + w * w;
                    if (!(n > 1e-20f) || float.IsInfinity(n))
                    {
                        Rotations[q] = 0f; Rotations[q + 1] = 0f; Rotations[q + 2] = 0f; Rotations[q + 3] = 1f;
                        bad = true;
                    }
                    else if (Math.Abs(n - 1f) > 1e-6f)
                    {
                        float inv = 1f / (float)Math.Sqrt(n);
                        Rotations[q] = x * inv; Rotations[q + 1] = y * inv; Rotations[q + 2] = z * inv; Rotations[q + 3] = w * inv;
                    }
                    float o = Opacities[i];
                    if (float.IsNaN(o)) { Opacities[i] = 0f; bad = true; }
                    else if (o < 0f) Opacities[i] = 0f;
                    else if (o > 1f) Opacities[i] = 1f;
                    if (bad) local++;
                }
                for (long i = (long)from * restPer, end = (long)to * restPer; i < end; i++)
                {
                    float v = ShRest[i];
                    if (float.IsNaN(v) || float.IsInfinity(v)) ShRest[i] = 0f;
                }
                if (local != 0) System.Threading.Interlocked.Add(ref repaired, local);
            });
            // coefficients beyond the last whole gaussian (an array longer than Count needs)
            if (ShRest != null)
                for (long i = (long)Count * restPer; i < ShRest.LongLength; i++)
                {
                    float v = ShRest[i];
                    if (float.IsNaN(v) || float.IsInfinity(v)) ShRest[i] = 0f;
                }
            return repaired;
        }

        /// <summary>Drops SH bands above <paramref name="maxDegree"/> in place.</summary>
        public void TruncateSh(int maxDegree)
        {
            if (maxDegree >= ShDegree) return;
            if (maxDegree < 0) maxDegree = 0;
            int oldRest = RestCoeffCount(ShDegree), newRest = RestCoeffCount(maxDegree);
            if (newRest == 0) { ShRest = null; ShDegree = 0; return; }
            var r = new float[(long)Count * newRest * 3];
            for (int i = 0; i < Count; i++)
                Array.Copy(ShRest, (long)i * oldRest * 3, r, (long)i * newRest * 3, newRest * 3);
            ShRest = r;
            ShDegree = maxDegree;
        }
    }
}
