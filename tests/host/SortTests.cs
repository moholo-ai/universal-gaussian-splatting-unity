// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Diagnostics;

namespace Moholo.UniversalGaussianSplatting.HostTests
{
    public static class SortTests
    {
        public static void Run()
        {
            foreach (int n in new[] { 0, 1, 2, 1000, 149999, 400000, 1300001 })
                foreach (int bits in new[] { 12, 16, 20 })
                {
                    int nn = n, bb = bits;
                    T.Run("sort n=" + nn + " bits=" + bb + ": ordered, a permutation, stable, same as single-threaded", () => Check(nn, bb));
                }
            T.Run("packing: threads and reused arrays give the same texels as a plain single-threaded pack", () =>
            {
                foreach (int n in new[] { 1, 5000, 70001, 250000 })
                    foreach (int deg in new[] { 0, 3 })
                    {
                        var r = new Scenes.Rng((ulong)(n * 7 + deg));
                        var f = new GaussianFrame(n, deg);
                        for (int i = 0; i < f.Positions.Length; i++) f.Positions[i] = r.Range(-5, 5);
                        for (int i = 0; i < f.Scales.Length; i++) f.Scales[i] = r.Range(0.001f, 0.2f);
                        for (int i = 0; i < f.Rotations.Length; i++) f.Rotations[i] = r.Range(-1, 1);
                        for (int i = 0; i < n; i++) f.Opacities[i] = r.Range(0, 1);
                        for (int i = 0; i < f.ShDc.Length; i++) f.ShDc[i] = r.Range(-2, 2);
                        if (f.ShRest != null) for (int i = 0; i < f.ShRest.Length; i++) f.ShRest[i] = r.Range(-1, 1);
                        int saved = DepthSorter.MaxThreads; DepthSorter.MaxThreads = 1;
                        SplatPacking one; try { one = SplatPacking.Pack(f, 2048, 16384, 3); } finally { DepthSorter.MaxThreads = saved; }
                        SplatPacking many = SplatPacking.Pack(f, 2048, 16384, 3);
                        // a dirty packing of the same layout, written again
                        var dirty = SplatPacking.Pack(f, 2048, 16384, 3);
                        for (int i = 0; i < dirty.Positions.Length; i++) dirty.Positions[i] = 99f;
                        for (int i = 0; i < dirty.Colors.Length; i++) { dirty.Colors[i] = 77; dirty.Scales[i] = 77; dirty.Rotations[i] = 77; }
                        if (dirty.Sh != null) for (int i = 0; i < dirty.Sh.Length; i++) dirty.Sh[i] = 77;
                        SplatPacking again = SplatPacking.Pack(f, 2048, 16384, 3, dirty, false);
                        T.True(ReferenceEquals(again, dirty), "matching layout is reused");
                        T.True(!again.HasCoreBounds && one.HasCoreBounds, "core bounds flag");
                        foreach (SplatPacking q in new[] { many, again })
                        {
                            T.Eq(q.Count, one.Count, "count"); T.Eq(q.ShDegree, one.ShDegree, "degree");
                            for (int i = 0; i < n * 4; i++)
                                if (q.Positions[i] != one.Positions[i] && i % 4 != 3 || q.Scales[i] != one.Scales[i] && i % 4 != 3 || q.Rotations[i] != one.Rotations[i] || q.Colors[i] != one.Colors[i])
                                    throw new Exception("texel " + i + " differs (n=" + n + ")");
                            if (one.Sh != null) for (long i = 0; i < (long)n * SplatPacking.TexelsForDegree(one.ShDegree) * 4; i++) { if (i % (SplatPacking.TexelsForDegree(one.ShDegree) * 4) < GaussianFrame.RestCoeffCount(one.ShDegree) * 3 && q.Sh[i] != one.Sh[i]) throw new Exception("SH value " + i + " differs"); }
                            for (int i = 0; i < 6; i++) T.True(q.Bounds[i] == one.Bounds[i], "bounds");
                        }
                        // a packing of another layout is not reused
                        var small = SplatPacking.Pack(new GaussianFrame(3, 0), 2048, 16384, 3);
                        if (n > 2048) T.True(!ReferenceEquals(SplatPacking.Pack(f, 2048, 16384, 3, small), small), "other layout is not reused");
                    }
            });
            T.Run("packing: spatial order is a permutation inside each degree group, values travel with their gaussian, cluster bounds hold every member", () =>
            {
                foreach (int n in new[] { 300, 5000, 70001 })
                {
                    var r = new Scenes.Rng((ulong)n * 31);
                    var f = new GaussianFrame(n, 3);
                    for (int i = 0; i < f.Positions.Length; i++) f.Positions[i] = r.Range(-5, 5) * (i % 97 == 0 ? 1000f : 1f);
                    for (int i = 0; i < f.Scales.Length; i++) f.Scales[i] = r.Range(0.001f, 0.2f);
                    for (int i = 0; i < f.Rotations.Length; i++) f.Rotations[i] = r.Range(-1, 1);
                    for (int i = 0; i < n; i++) f.Opacities[i] = r.Range(0, 1);
                    var deg = new byte[n]; for (int i = 0; i < n; i++) deg[i] = (byte)(i % 4);
                    SplatPacking p = SplatPacking.Pack(f, 2048, 16384, 3, null, true, deg, spatial: true);
                    T.True(p.SpatialOrder != null && p.Clusters != null, "spatial order made");
                    var seen = new bool[n]; int start = 0;
                    var where = new System.Collections.Generic.Dictionary<Tuple<float, float, float>, int>();
                    for (int i = 0; i < n; i++) where[Tuple.Create(f.Positions[i * 3], f.Positions[i * 3 + 1], f.Positions[i * 3 + 2])] = i;
                    for (int d = 0; d < 4; d++)
                    {
                        for (int j = start; j < start + p.GroupCount[d]; j++)
                        {
                            int found;
                            if (!where.TryGetValue(Tuple.Create(p.Positions[j * 4], p.Positions[j * 4 + 1], p.Positions[j * 4 + 2]), out found)) found = -1;
                            T.True(found >= 0 && deg[found] == d && !seen[found], "slot " + j + " holds one gaussian of its group");
                            seen[found] = true;
                            T.True(p.SortPositions[j * 3] == f.Positions[found * 3], "centres for the CPU sort in packed order");
                        }
                        start += p.GroupCount[d];
                    }
                    SplatClusters c2 = p.Clusters;
                    for (int q = 0; q < c2.Count; q++)
                    {
                        int end = q + 1 < c2.Count ? c2.Start[q + 1] : n;
                        for (int d = 0; d < 4; d++) if (q < c2.GroupEnd[d]) { int ge = 0; for (int e = 0; e <= d; e++) ge += p.GroupCount[e]; end = Math.Min(end, ge); break; }
                        T.True(end - c2.Start[q] <= SplatClusters.Size && end > c2.Start[q], "cluster size");
                        for (int j = c2.Start[q]; j < end; j++)
                            for (int a = 0; a < 3; a++)
                            {
                                float v = p.Positions[j * 4 + a];
                                T.True(v >= c2.Bounds[q * 7 + a] && v <= c2.Bounds[q * 7 + 3 + a], "centre inside its cluster");
                                T.True(Bits.HalfToSingle(p.Scales[j * 4 + a]) <= c2.Bounds[q * 7 + 6], "scale under the cluster's largest");
                                int s = q / SplatClusters.SuperSize;
                                T.True(v >= c2.SuperBounds[s * 7 + a] && v <= c2.SuperBounds[s * 7 + 3 + a], "centre inside its super-cluster");
                            }
                    }
                    // spatial order makes tight clusters: the typical cluster box is far smaller than the scene
                    var widths = new float[c2.Count]; for (int q = 0; q < c2.Count; q++) widths[q] = c2.Bounds[q * 7 + 3] - c2.Bounds[q * 7];
                    Array.Sort(widths);
                    float median = widths[c2.Count / 2];
                    if (n >= 70000) T.True(median < 6f, "clusters are compact (median width " + median + " of a scene 10 wide; 256 of 17500 gaussians)");
                }
            });
            T.Run("packing: SH degree groups are contiguous, every gaussian keeps its values, detection is exact", () =>
            {
                foreach (int n in new[] { 1, 777, 90001 })
                {
                    var r = new Scenes.Rng((ulong)n * 13);
                    var f = new GaussianFrame(n, 3);
                    for (int i = 0; i < f.Positions.Length; i++) f.Positions[i] = r.Range(-5, 5);
                    for (int i = 0; i < f.Scales.Length; i++) f.Scales[i] = r.Range(0.001f, 0.2f);
                    for (int i = 0; i < f.Rotations.Length; i++) f.Rotations[i] = r.Range(-1, 1);
                    for (int i = 0; i < n; i++) f.Opacities[i] = r.Range(0, 1);
                    for (int i = 0; i < f.ShDc.Length; i++) f.ShDc[i] = r.Range(-2, 2);
                    var want = new byte[n];
                    for (int i = 0; i < n; i++)
                    {
                        int d = (int)(r.Range(0, 3.999f)); want[i] = (byte)d;
                        int keep = GaussianFrame.RestCoeffCount(d) * 3;
                        for (int k = 0; k < 45; k++) f.ShRest[(long)i * 45 + k] = k < keep ? r.Range(0.05f, 1f) * (k % 2 == 0 ? 1 : -1) : 0f;
                    }
                    byte[] found = f.DetectShDegrees();
                    for (int i = 0; i < n; i++) T.Eq((int)found[i], (int)want[i], "detected degree");
                    var plain = SplatPacking.Pack(f, 2048, 16384, 3);
                    T.True(plain.SortPositions == null && plain.GroupCount[3] == n, "without degrees: one group, frame order");
                    f.ShDegrees = found;
                    var firstPermuted = SplatPacking.Pack(f, 2048, 16384, 3);
                    float[] centres = firstPermuted.SortPositions;
                    var repacked = SplatPacking.Pack(f, 2048, 16384, 3, firstPermuted, false);
                    if (centres != null) T.True(ReferenceEquals(repacked, firstPermuted) && !ReferenceEquals(repacked.SortPositions, centres), "a reused packing gets its own sort centres");
                    T.True(ReferenceEquals(repacked.OrderedBy, found) || repacked.SortPositions == null, "the packing names the degrees it was ordered by");
                    foreach (int cap in new[] { 3, 2, 1, 0 })
                    {
                        var p = SplatPacking.Pack(f, 2048, 16384, cap);
                        int total = 0; var start = new int[4];
                        for (int d = 0; d < 4; d++) { start[d] = total; total += p.GroupCount[d]; }
                        T.Eq(total, n, "groups cover every gaussian");
                        var next = (int[])start.Clone();
                        long shFloats = 0;
                        for (int i = 0; i < n; i++)
                        {
                            int d = Math.Min(want[i], cap); int j = next[d]++; // stable inside a group
                            for (int c = 0; c < 3; c++)
                            {
                                if (p.Positions[(long)j * 4 + c] != f.Positions[i * 3 + c]) throw new Exception("position of gaussian " + i);
                                if (p.SortPositions != null && p.SortPositions[j * 3 + c] != f.Positions[i * 3 + c]) throw new Exception("sort position of gaussian " + i);
                                if (p.Colors[(long)j * 4 + c] != plain.Colors[(long)i * 4 + c]) throw new Exception("colour of gaussian " + i);
                                if (p.Scales[(long)j * 4 + c] != plain.Scales[(long)i * 4 + c]) throw new Exception("scale of gaussian " + i);
                            }
                            for (int c = 0; c < 4; c++) if (p.Rotations[(long)j * 4 + c] != plain.Rotations[(long)i * 4 + c]) throw new Exception("rotation of gaussian " + i);
                            int keep = GaussianFrame.RestCoeffCount(d) * 3;
                            long dst = ((long)p.GroupShBase[d] + (long)(j - start[d]) * SplatPacking.TexelsForDegree(d)) * 4;
                            for (int k = 0; k < keep; k++) if (p.Sh[dst + k] != plain.Sh[(long)i * 12 * 4 + k]) throw new Exception("SH value " + k + " of gaussian " + i);
                            shFloats += SplatPacking.TexelsForDegree(d) * 4;
                        }
                        T.True(p.Sh == null ? shFloats == 0 : p.Sh.Length >= shFloats, "SH storage holds every group");
                        if (n > 1000 && cap == 3) T.True(p.Sh.Length < plain.Sh.Length * 0.7, "grouped SH storage is smaller than the full layout");
                        int top = 0; for (int d = 3; d > 0; d--) if (p.GroupCount[d] > 0) { top = d; break; }
                        T.Eq(p.ShDegree, top, "reported degree is the highest group present");
                    }
                    f.ShDegrees = null;
                }
                // a frame with nothing to drop reports none
                var full = new GaussianFrame(10, 3); for (int i = 0; i < full.ShRest.Length; i++) full.ShRest[i] = 0.3f;
                T.True(full.DetectShDegrees() == null, "full-degree data: no per-gaussian degrees");
                T.True(full.DetectShDegrees(0.5f) != null, "a tolerance above the coefficients drops them");
            });
            T.Run("sort: keys are spaced by relative depth, monotonic, fine near the camera", KeyMapping);
            T.Run("sort: non-finite and degenerate depths", () =>
            {
                var pos = new float[] { 0, 0, 1, 0, 0, float.NaN, 0, 0, 3, 0, 0, 2 };
                var order = new float[4];
                new DepthSorter().Sort(pos, 4, 0, 0, 1, 0, order);
                var seen = new bool[4]; foreach (float f in order) seen[(int)f] = true;
                foreach (bool s in seen) T.True(s, "every index present");
                var same = new float[300]; var o2 = new float[100];
                new DepthSorter().Sort(same, 100, 0, 0, 1, 5, o2);
                for (int i = 0; i < 100; i++) T.Eq((int)o2[i], i, "identity order when all depths are equal");
            });
        }

        static void Check(int n, int bits)
        {
            var r = new Scenes.Rng((ulong)(n + bits));
            var pos = new float[n * 3];
            for (int i = 0; i < pos.Length; i++) pos[i] = r.Range(-50, 50);
            // duplicates, to exercise stability
            for (int i = 0; i + 6 < pos.Length; i += 30) { pos[i + 3] = pos[i]; pos[i + 4] = pos[i + 1]; pos[i + 5] = pos[i + 2]; }
            float ax = 0.3f, ay = -0.5f, az = 0.81f, off = 7f;
            var order = new float[n]; var single = new float[n];
            int saved = DepthSorter.MaxThreads;
            new DepthSorter().Sort(pos, n, ax, ay, az, off, order, bits);
            DepthSorter.MaxThreads = 1;
            try { new DepthSorter().Sort(pos, n, ax, ay, az, off, single, bits); } finally { DepthSorter.MaxThreads = saved; }
            // the sliced sort (platforms without threads) must give the same order, however small the slices
            var sliced = new float[n]; var ss = new DepthSorter(); int steps = 0;
            ss.Begin(pos, n, ax, ay, az, off, sliced, bits);
            while (!ss.Step(0)) { steps++; T.True(ss.InProgress, "in progress until done"); T.True(steps < 10000000, "sliced sort ends"); }
            T.True(!ss.InProgress, "finished");
            for (int i = 0; i < n; i++) if (sliced[i] != single[i]) throw new Exception("sliced order differs at " + i);
            if (n > 100000) T.True(steps > 10, "a large sort takes many slices");
            var seen = new bool[n];
            // the order must follow the published key mapping: keys never decrease along the order (key 0 = farthest),
            // equal keys keep their index order, and a key step is a small fraction of the depth
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < n; i++) { float d = pos[i * 3] * ax + pos[i * 3 + 1] * ay + pos[i * 3 + 2] * az + off; if (d < min) min = d; if (d > max) max = d; }
            DepthSorter.DepthKeys keys = n > 0 && max > 0 ? DepthSorter.DepthKeys.For(min, max, 1 << bits) : default(DepthSorter.DepthKeys);
            uint prevKey = 0; float prevDepth = float.MaxValue; int prevIndex = -1;
            for (int k = 0; k < n; k++)
            {
                if (order[k] != single[k]) throw new Exception("threaded order differs from single-threaded at " + k);
                int i = (int)order[k];
                if (i < 0 || i >= n || seen[i]) throw new Exception("not a permutation at " + k);
                seen[i] = true;
                float d = pos[i * 3] * ax + pos[i * 3 + 1] * ay + pos[i * 3 + 2] * az + off;
                uint key = keys.Key(d);
                if (k > 0 && key < prevKey) throw new Exception("out of order at " + k + ": key " + key + " after " + prevKey);
                if (k > 0 && key == prevKey && i < prevIndex) throw new Exception("unstable at " + k);
                // far to near: a gaussian drawn later is never farther by more than one key step (a small fraction of its depth)
                if (k > 0 && d > 0 && prevDepth > 0 && d > prevDepth * (1f + 32f / (1 << bits)) + 1e-4f) throw new Exception("depth order at " + k + ": " + d + " after " + prevDepth);
                prevKey = key; prevDepth = d; prevIndex = i;
            }
        }

        // The key mapping itself: monotonic, fine near the camera when the background is far.
        public static void KeyMapping()
        {
            var keys = DepthSorter.DepthKeys.For(-3f, 400f, 65536);
            uint last = uint.MaxValue; float lastDepth = 0;
            for (float d = 0.0001f; d < 400f; d *= 1.0003f)
            {
                uint k = keys.Key(d);
                if (k > last) throw new Exception("key grows with depth at " + d);
                last = k; lastDepth = d;
            }
            T.True(lastDepth > 399f, "walked the range");
            T.Eq((int)keys.Key(400f), 0, "farthest depth has key 0");
            // the same numbers are asserted by the C++ tests: the two implementations give identical keys
            T.Eq((int)keys.Key(1f), 31175, "key of depth 1"); T.Eq((int)keys.Key(0.75f), 32996, "key of depth 0.75");
            T.Eq((int)keys.Key(37.5f), 12345, "key of depth 37.5"); T.Eq((int)keys.Key(0.001f), 65535, "key of depth 0.001");
            T.Eq((int)keys.Key(float.NaN), 0, "not a number: key 0");
            T.Eq((int)keys.Key(-1f), 65535, "behind the camera: last key");
            T.Eq((int)keys.Key(0f), 65535, "on the camera plane: last key");
            // a subject half a unit deep, one unit from the camera, in a 400-unit scene: thousands of steps, not dozens
            int steps = (int)keys.Key(0.75f) - (int)keys.Key(1.25f);
            T.True(steps > 1500, "steps across a near subject: " + steps);
            // a scene seen from far away uses the whole key range
            var farKeys = DepthSorter.DepthKeys.For(100f, 101f, 65536);
            T.True((int)farKeys.Key(100.0001f) - (int)farKeys.Key(100.9999f) > 60000, "distant compact scene keeps its resolution");
        }

        public static void Bench(int n)
        {
            var r = new Scenes.Rng(1);
            var pos = new float[n * 3];
            for (int i = 0; i < pos.Length; i++) pos[i] = r.Range(-50, 50);
            var order = new float[n];
            var s = new DepthSorter();
            foreach (int threads in new[] { 1, 2, 4, 8, DepthSorter.MaxThreads })
            {
                int saved = DepthSorter.MaxThreads; DepthSorter.MaxThreads = threads;
                s.Sort(pos, n, 0.3f, -0.5f, 0.81f, 0, order);
                var sw = Stopwatch.StartNew(); int reps = 10;
                for (int k = 0; k < reps; k++) s.Sort(pos, n, 0.3f + k * 0.01f, -0.5f, 0.81f, 0, order);
                Console.WriteLine("  sort " + n + " gaussians, " + threads + " thread(s): " + (sw.Elapsed.TotalMilliseconds / reps).ToString("F2") + " ms");
                DepthSorter.MaxThreads = saved;
            }
        }
    }
}
