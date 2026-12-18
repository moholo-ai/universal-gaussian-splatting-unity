// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Groups of consecutive packed gaussians with their bounds, so that a renderer can skip whole groups that a camera
    /// cannot see before it does any per-gaussian work. A cluster is <see cref="Size"/> consecutive gaussians of one SH
    /// degree group (the last cluster of a group may be shorter); <see cref="SuperSize"/> consecutive clusters form a
    /// super-cluster with the union of their bounds, for a coarse first test.
    ///
    /// The bounds are only useful when consecutive gaussians are near each other, which is why a still scene is packed
    /// in spatial (Morton) order inside each degree group (<see cref="SplatPacking.SpatialOrderOf"/>). Any order gives valid bounds.
    /// </summary>
    public sealed class SplatClusters
    {
        /// <summary>Gaussians per cluster (one GPU workgroup of the view pass).</summary>
        public const int Size = 256;
        /// <summary>Clusters per super-cluster.</summary>
        public const int SuperSize = 32;
        /// <summary>Floats per bounds record: min x, y, z, max x, y, z of the centres, then the largest scale of any gaussian.</summary>
        public const int Stride = 7;

        /// <summary>Number of clusters and super-clusters.</summary>
        public int Count, SuperCount;
        /// <summary>First packed gaussian of each cluster.</summary>
        public int[] Start;
        /// <summary>Bounds of each cluster / super-cluster, <see cref="Stride"/> floats each.</summary>
        public float[] Bounds, SuperBounds;
        /// <summary>For each SH degree group d: the index of the first cluster after the group's clusters.</summary>
        public readonly int[] GroupEnd = new int[4];

        /// <summary>
        /// Builds the clusters of a packing: centres in packed order (3 floats per gaussian), scales as packed half floats
        /// (4 per gaussian), the gaussians per degree group.
        /// </summary>
        public static unsafe SplatClusters Build(float[] centres, ushort* scales, int[] groupCount)
        {
            var c = new SplatClusters();
            int total = 0;
            for (int d = 0; d < 4; d++) { total += (groupCount[d] + Size - 1) / Size; c.GroupEnd[d] = total; }
            c.Count = total;
            c.Start = new int[total];
            c.Bounds = new float[(long)total * Stride];
            int k = 0, first = 0;
            var end = new int[total];
            for (int d = 0; d < 4; d++)
            {
                for (int s = 0; s < groupCount[d]; s += Size) { c.Start[k] = first + s; end[k] = first + Math.Min(groupCount[d], s + Size); k++; }
                first += groupCount[d];
            }
            IntPtr sp = (IntPtr)scales;
            float[] b = c.Bounds;
            SplatParallel.For(total * 64, (from, to) =>
            {
                // the parallel helper splits by items: 64 items per cluster keeps the chunks a sensible size
                for (int q = (from + 63) / 64; q < (to + 63) / 64 && q < total; q++)
                {
                    float x0 = float.PositiveInfinity, y0 = x0, z0 = x0, x1 = float.NegativeInfinity, y1 = x1, z1 = x1, sigma = 0f;
                    ushort* scl = (ushort*)sp;
                    for (int i = c.Start[q]; i < end[q]; i++)
                    {
                        long t = (long)i * 4, o = (long)i * 3;
                        float x = centres[o], y = centres[o + 1], z = centres[o + 2];
                        if (x < x0) x0 = x; if (x > x1) x1 = x;
                        if (y < y0) y0 = y; if (y > y1) y1 = y;
                        if (z < z0) z0 = z; if (z > z1) z1 = z;
                        float s = Math.Max(Bits.HalfToSingle(scl[t]), Math.Max(Bits.HalfToSingle(scl[t + 1]), Bits.HalfToSingle(scl[t + 2])));
                        if (s > sigma || float.IsNaN(s)) sigma = float.IsNaN(s) ? float.PositiveInfinity : s;
                    }
                    long ob = (long)q * Stride;
                    b[ob] = x0; b[ob + 1] = y0; b[ob + 2] = z0; b[ob + 3] = x1; b[ob + 4] = y1; b[ob + 5] = z1; b[ob + 6] = sigma;
                }
            });
            c.SuperCount = (total + SuperSize - 1) / SuperSize;
            c.SuperBounds = new float[c.SuperCount * Stride];
            for (int s = 0; s < c.SuperCount; s++)
            {
                int o = s * Stride;
                float[] u = c.SuperBounds;
                u[o] = u[o + 1] = u[o + 2] = float.PositiveInfinity; u[o + 3] = u[o + 4] = u[o + 5] = float.NegativeInfinity; u[o + 6] = 0f;
                for (int q = s * SuperSize; q < Math.Min(total, (s + 1) * SuperSize); q++)
                {
                    int p = q * Stride;
                    for (int a = 0; a < 3; a++) { u[o + a] = Math.Min(u[o + a], b[p + a]); u[o + 3 + a] = Math.Max(u[o + 3 + a], b[p + 3 + a]); }
                    u[o + 6] = Math.Max(u[o + 6], b[p + 6]);
                }
            }
            return c;
        }
    }
}
