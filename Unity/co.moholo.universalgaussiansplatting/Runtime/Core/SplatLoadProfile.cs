// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Diagnostics;
using System.Text;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Wall-clock milliseconds of the stages of the most recent load of a still scene (any player). Written by the loader on
    /// its worker and by the renderer's upload on the main thread; for diagnostics and measurements only. Stages that run at
    /// the same time on several threads are measured once, as the time the whole stage took.
    /// </summary>
    public static class SplatLoadProfile
    {
        /// <summary>The stages, in the order they run.</summary>
        public enum Stage
        {
            /// <summary>Opening the file and reading its header.</summary>
            Open,
            /// <summary>A first read of the rows for the centres (and SH band detection) only, on several threads, so that the rows are then packed straight into their final places.</summary>
            Centres,
            /// <summary>Reading, converting, sanitising and packing the rows (and SH band detection), on several threads.</summary>
            Rows,
            /// <summary>Bounds of the bulk of the scene (sets the grid of the spatial order).</summary>
            CoreBounds,
            /// <summary>The spatial order of the gaussians.</summary>
            SpatialOrder,
            /// <summary>Moving the packed rows into their final places (spatial order, degree groups, SH pages), where they were not packed there at once.</summary>
            Relayout,
            /// <summary>Cluster bounds for the culling.</summary>
            Clusters,
            /// <summary>Bounds of all centres.</summary>
            Bounds,
            /// <summary>Main thread: textures created and uploaded.</summary>
            Upload,
            /// <summary>Main thread: the memory of a large packing given back after the upload.</summary>
            Collect,
        }

        static readonly double[] s_ms = new double[Enum.GetValues(typeof(Stage)).Length];
        static readonly long[] s_mem = new long[Enum.GetValues(typeof(Stage)).Length];

        /// <summary>For diagnostics: a memory figure (bytes) recorded at the end of each stage, for example the size of a
        /// browser page's heap. Null = none recorded.</summary>
        public static Func<long> MemoryProbe;

        /// <summary>Milliseconds of a stage in the last load (0 when it did not run).</summary>
        public static double Ms(Stage s) { return s_ms[(int)s]; }

        /// <summary>Clears every stage (the start of a load).</summary>
        public static void Reset() { lock (s_ms) { Array.Clear(s_ms, 0, s_ms.Length); Array.Clear(s_mem, 0, s_mem.Length); } }

        /// <summary>Records the time since <paramref name="startTicks"/> (a Stopwatch timestamp) as that stage, and returns now.</summary>
        public static long Mark(Stage s, long startTicks)
        {
            long now = Stopwatch.GetTimestamp();
            Func<long> probe = MemoryProbe;
            long mem = probe != null ? probe() : 0;
            lock (s_ms) { s_ms[(int)s] = (now - startTicks) * 1000.0 / Stopwatch.Frequency; s_mem[(int)s] = mem; }
            return now;
        }

        /// <summary>A Stopwatch timestamp, for <see cref="Mark"/>.</summary>
        public static long Now { get { return Stopwatch.GetTimestamp(); } }

        /// <summary>One line: "open=0.1 rows=12.3 ..." in milliseconds (with "@<MB>" where a <see cref="MemoryProbe"/> recorded memory).</summary>
        public static string Line()
        {
            var b = new StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            lock (s_ms)
                foreach (Stage s in Enum.GetValues(typeof(Stage)))
                {
                    if (b.Length > 0) b.Append(' ');
                    b.Append(s.ToString().ToLowerInvariant()).Append('=').Append(s_ms[(int)s].ToString("0.0", inv));
                    if (s_mem[(int)s] > 0) b.Append('@').Append((s_mem[(int)s] >> 20).ToString(inv)).Append("MB");
                }
            return b.ToString();
        }
    }
}
