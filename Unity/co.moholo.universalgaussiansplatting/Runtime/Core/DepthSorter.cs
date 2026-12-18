// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Threading.Tasks;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// CPU back-to-front ordering that needs no compute shaders: a stable counting sort on a
    /// quantised view depth. O(n); large inputs are split across worker threads (each thread
    /// histograms and scatters its own contiguous slice, so the result is identical to the
    /// single-threaded one). No allocations after warm-up.
    /// Stability matters: gaussians that share a depth bin keep their relative order from call to
    /// call, so a still or slowly moving camera never flickers.
    /// </summary>
    public sealed unsafe class DepthSorter
    {
        public const int MaxBinBits = 20;
        /// <summary>Below this many gaussians one thread is faster than fanning out.</summary>
        public const int ParallelThreshold = 150000;

        /// <summary>The initial value of <see cref="MaxThreads"/> (the same rule as SplatPlatformDefaults' sortThreads outside browsers).</summary>
        public static readonly int DefaultMaxThreads = Math.Max(1, Math.Min(12, Environment.ProcessorCount - 1));
        /// <summary>Upper bound on worker threads per sort (global). 1 disables threading (platforms without threads).</summary>
        public static int MaxThreads = DefaultMaxThreads;
        /// <summary>True when something (the test harness, a platform without threads) changed <see cref="MaxThreads"/>: it then overrides the automatic thread count.</summary>
        public static bool MaxThreadsOverridden { get { return MaxThreads != DefaultMaxThreads; } }

        /// <summary>Threads this sorter uses for a large sort; 0 = <see cref="MaxThreads"/>. Set by the renderer from its settings.</summary>
        public int Threads;

        /// <summary>
        /// How depths map to sort keys. Keys are spaced by RELATIVE depth: the bit pattern of a positive float grows with
        /// its value and is nearly logarithmic, so equal key steps are equal fractions of the distance to the camera. A
        /// scene with a far background then still has fine steps on a subject close to the camera (evenly spaced keys
        /// gave a subject of half a unit in a 400-unit scene only a few dozen steps, which shows as speckle).
        /// The mapping is monotonic, so the order is the true depth order up to the size of one step.
        /// </summary>
        public struct DepthKeys
        {
            /// <summary>Bit pattern of the nearest depth that gets its own key.</summary>
            public uint NearBits;
            /// <summary>Keys per unit of bit pattern.</summary>
            public float Scale;
            /// <summary>Largest key.</summary>
            public uint Top;

            /// <summary>Depths run from <paramref name="near"/> to <paramref name="far"/> (distance in front of the camera, far &gt; 0).</summary>
            public static DepthKeys For(float near, float far, int bins)
            {
                // nothing nearer than far / 262144 gets its own step (18 octaves; 16-bit keys then have about 3600 steps per octave)
                float lo = Math.Max(near, far * (1f / 262144f));
                if (!(lo > 0f)) lo = float.Epsilon;
                var k = new DepthKeys { Top = (uint)bins - 1 };
                k.NearBits = Bits(lo);
                uint span = Bits(far) - k.NearBits;
                k.Scale = span > 0 ? (bins - 1) / (float)span : 0f;
                return k;
            }

            /// <summary>The bit pattern of a float.</summary>
            public static uint Bits(float v) { return (uint)BitConverter.SingleToInt32Bits(v); }

            /// <summary>Key of a depth: 0 = farthest. Depths at or behind the near limit share the last key; NaN lands on key 0.</summary>
            public uint Key(float depth)
            {
                if (!(depth > 0f)) return depth <= 0f ? Top : 0u;
                uint b = Bits(depth);
                if (b <= NearBits) return Top;
                float k = (b - NearBits) * Scale;
                uint q = k >= Top ? Top : (uint)k;
                return Top - q;
            }
        }

        int[][] _hist;
        ushort[] _keys16; uint[] _keys32;
        float[] _min, _max;

        /// <summary>
        /// Writes the draw order (farthest first) into <paramref name="order"/> as floats that hold
        /// exact integers (the renderer keeps the order in a float texture; exact up to 2^24).
        /// Depth is dot(position, axis) + offset, larger = farther from the camera.
        /// A depth that is not a number gets key 0 (drawn first); loaders sanitise positions, so that is a formality.
        /// When the depth range itself is not finite the order is the identity.
        /// </summary>
        public void Sort(float[] positions, int count, float ax, float ay, float az, float offset, float[] order, int binBits = 16)
        {
            if (positions == null || order == null) throw new ArgumentNullException();
            if (count < 0 || (long)count * 3 > positions.Length || count > order.Length) throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0) return;
            if (binBits < 8) binBits = 8; if (binBits > MaxBinBits) binBits = MaxBinBits;
            int bins = 1 << binBits;
            int threads = count >= ParallelThreshold ? Math.Max(1, Math.Min(Threads > 0 ? Threads : MaxThreads, count / (ParallelThreshold / 2))) : 1;
            // per-thread histograms must stay small next to the data they describe
            while (threads > 1 && (long)threads * bins > count) threads--;
            bool wide = binBits > 16;

            if (_hist == null || _hist.Length < threads) { var h = new int[threads][]; if (_hist != null) Array.Copy(_hist, h, _hist.Length); _hist = h; }
            for (int t = 0; t < threads; t++)
            {
                if (_hist[t] == null || _hist[t].Length != bins) _hist[t] = new int[bins]; else Array.Clear(_hist[t], 0, bins);
            }
            if (wide) { if (_keys32 == null || _keys32.Length < count) _keys32 = new uint[count]; }
            else if (_keys16 == null || _keys16.Length < count) _keys16 = new ushort[count];
            if (_min == null || _min.Length < threads) { _min = new float[threads]; _max = new float[threads]; }

            int per = (count + threads - 1) / threads;
            float[] mins = _min, maxs = _max;

            // pass 1: depth range
            Run(threads, t =>
            {
                int a = t * per, b = Math.Min(count, a + per);
                float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
                fixed (float* pp = positions)
                {
                    float* p = pp + (long)a * 3;
                    for (int i = a; i < b; i++, p += 3)
                    {
                        float d = p[0] * ax + p[1] * ay + p[2] * az + offset;
                        if (d < lo) lo = d;
                        if (d > hi) hi = d;
                    }
                }
                mins[t] = lo; maxs[t] = hi;
            });
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            for (int t = 0; t < threads; t++) { if (mins[t] < min) min = mins[t]; if (maxs[t] > max) max = maxs[t]; }
            float range = max - min;
            if (!(range > 0f) || float.IsInfinity(range) || float.IsNaN(range))
            {
                for (int i = 0; i < count; i++) order[i] = i;
                return;
            }
            // Key 0 = farthest. Every key is a slab of constant depth, which keeps the order view-coherent.
            DepthKeys keys = max > 0f ? DepthKeys.For(min, max, bins) : default(DepthKeys);
            float scale = (bins - 1) / range;
            int[][] hist = _hist; ushort[] k16 = _keys16; uint[] k32 = _keys32;
            uint top = (uint)bins - 1;

            // pass 2: keys and per-thread histograms
            Run(threads, t =>
            {
                int a = t * per, b = Math.Min(count, a + per);
                fixed (float* pp = positions) fixed (int* h = hist[t]) fixed (ushort* q16 = k16) fixed (uint* q32 = k32)
                {
                    float* p = pp + (long)a * 3;
                    for (int i = a; i < b; i++, p += 3)
                    {
                        float d = p[0] * ax + p[1] * ay + p[2] * az + offset;
                        uint key;
                        if (max > 0f) key = keys.Key(d);
                        else
                        {
                            // everything is behind the camera plane (nothing is drawn): plain even steps keep a defined order
                            float k = (max - d) * scale;
                            key = k >= 0f ? (uint)k : 0u; // NaN compares false and lands in bin 0
                            if (key > top) key = top;
                        }
                        if (wide) q32[i] = key; else q16[i] = (ushort)key;
                        h[key]++;
                    }
                }
            });

            // prefix sums: bin by bin, thread by thread, so slices stay in index order inside a bin
            int running = 0;
            if (threads == 1)
            {
                int[] h0 = hist[0];
                for (int b = 0; b < bins; b++) { int c = h0[b]; h0[b] = running; running += c; }
            }
            else
            {
                for (int b = 0; b < bins; b++)
                    for (int t = 0; t < threads; t++) { int[] ht = hist[t]; int c = ht[b]; ht[b] = running; running += c; }
            }

            // pass 3: scatter
            Run(threads, t =>
            {
                int a = t * per, b = Math.Min(count, a + per);
                fixed (int* h = hist[t]) fixed (float* o = order) fixed (ushort* q16 = k16) fixed (uint* q32 = k32)
                {
                    if (wide) for (int i = a; i < b; i++) o[h[q32[i]]++] = i;
                    else for (int i = a; i < b; i++) o[h[q16[i]]++] = i;
                }
            });
        }

        // ---- the same sort in slices, for platforms without threads (a web page must not stall while a large scene is ordered) ----
        float[] _sPositions, _sOrder; int _sCount, _sBins, _sPhase = -1, _sCursor; bool _sWide;
        float _sAx, _sAy, _sAz, _sOffset, _sMin, _sMax, _sScale;
        DepthKeys _sKeys;
        const int SliceItems = 16384;

        /// <summary>True between <see cref="Begin"/> and the <see cref="Step"/> call that returns true.</summary>
        public bool InProgress { get { return _sPhase >= 0; } }

        /// <summary>Starts a sort that is carried out by <see cref="Step"/> calls. The result is identical to <see cref="Sort"/>.</summary>
        public void Begin(float[] positions, int count, float ax, float ay, float az, float offset, float[] order, int binBits = 16)
        {
            if (positions == null || order == null) throw new ArgumentNullException();
            if (count < 0 || (long)count * 3 > positions.Length || count > order.Length) throw new ArgumentOutOfRangeException(nameof(count));
            if (binBits < 8) binBits = 8; if (binBits > MaxBinBits) binBits = MaxBinBits;
            _sPositions = positions; _sOrder = order; _sCount = count; _sBins = 1 << binBits; _sWide = binBits > 16;
            _sAx = ax; _sAy = ay; _sAz = az; _sOffset = offset; _sMin = float.PositiveInfinity; _sMax = float.NegativeInfinity;
            if (_hist == null || _hist.Length < 1) _hist = new int[1][];
            if (_hist[0] == null || _hist[0].Length != _sBins) _hist[0] = new int[_sBins]; else Array.Clear(_hist[0], 0, _sBins);
            if (_sWide) { if (_keys32 == null || _keys32.Length < count) _keys32 = new uint[count]; }
            else if (_keys16 == null || _keys16.Length < count) _keys16 = new ushort[count];
            _sPhase = 0; _sCursor = 0;
        }

        /// <summary>Works for about <paramref name="budgetMilliseconds"/>; returns true when the order is complete.</summary>
        public bool Step(double budgetMilliseconds)
        {
            if (_sPhase < 0) return true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            float[] positions = _sPositions, order = _sOrder; int count = _sCount;
            float ax = _sAx, ay = _sAy, az = _sAz, offset = _sOffset;
            int[] h0 = _hist[0];
            do
            {
                int a = _sCursor, b = Math.Min(count, a + SliceItems);
                if (_sPhase == 0)
                {
                    float lo = _sMin, hi = _sMax;
                    fixed (float* pp = positions)
                    {
                        float* p = pp + (long)a * 3;
                        for (int i = a; i < b; i++, p += 3)
                        {
                            float d = p[0] * ax + p[1] * ay + p[2] * az + offset;
                            if (d < lo) lo = d;
                            if (d > hi) hi = d;
                        }
                    }
                    _sMin = lo; _sMax = hi; _sCursor = b;
                    if (b >= count)
                    {
                        float range = hi - lo;
                        if (!(range > 0f) || float.IsInfinity(range) || float.IsNaN(range))
                        {
                            for (int i = 0; i < count; i++) order[i] = i;
                            return Finish();
                        }
                        _sScale = (_sBins - 1) / range; _sKeys = hi > 0f ? DepthKeys.For(lo, hi, _sBins) : default(DepthKeys); _sPhase = 1; _sCursor = 0;
                    }
                }
                else if (_sPhase == 1)
                {
                    float max = _sMax, scale = _sScale; uint top = (uint)_sBins - 1; bool wide = _sWide; DepthKeys keys = _sKeys;
                    fixed (float* pp = positions) fixed (int* h = h0) fixed (ushort* q16 = _keys16) fixed (uint* q32 = _keys32)
                    {
                        float* p = pp + (long)a * 3;
                        for (int i = a; i < b; i++, p += 3)
                        {
                            float d = p[0] * ax + p[1] * ay + p[2] * az + offset;
                            uint key;
                            if (max > 0f) key = keys.Key(d);
                            else
                            {
                                float k = (max - d) * scale;
                                key = k >= 0f ? (uint)k : 0u;
                                if (key > top) key = top;
                            }
                            if (wide) q32[i] = key; else q16[i] = (ushort)key;
                            h[key]++;
                        }
                    }
                    _sCursor = b;
                    if (b >= count)
                    {
                        int running = 0;
                        for (int k = 0; k < _sBins; k++) { int c = h0[k]; h0[k] = running; running += c; }
                        _sPhase = 2; _sCursor = 0;
                    }
                }
                else
                {
                    fixed (int* h = h0) fixed (float* o = order) fixed (ushort* q16 = _keys16) fixed (uint* q32 = _keys32)
                    {
                        if (_sWide) for (int i = a; i < b; i++) o[h[q32[i]]++] = i;
                        else for (int i = a; i < b; i++) o[h[q16[i]]++] = i;
                    }
                    _sCursor = b;
                    if (b >= count) return Finish();
                }
            } while (sw.Elapsed.TotalMilliseconds < budgetMilliseconds);
            return false;
        }

        bool Finish() { _sPhase = -1; _sPositions = null; _sOrder = null; return true; }

        /// <summary>Drops a sliced sort that is no longer wanted.</summary>
        public void Cancel() { Finish(); }

        static void Run(int threads, Action<int> body)
        {
            if (threads <= 1) { body(0); return; }
            Parallel.For(0, threads, body);
        }
    }
}
