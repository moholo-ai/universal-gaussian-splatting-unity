// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>The platform class a default is chosen for.</summary>
    public enum SplatPlatformClass
    {
        Unknown, Windows, MacOS, Linux, IOS, AndroidPhone, AndroidXR, VisionOS, Web,
    }

    /// <summary>The graphics API a default is chosen for (independent of the engine's own enum, so the table is plain C#).</summary>
    public enum SplatGraphicsApi
    {
        Unknown, Direct3D11, Direct3D12, Vulkan, Metal, OpenGLCore, OpenGLES3, WebGL2, WebGPU, Other,
    }

    public enum SplatGpuVendor { Unknown, Nvidia, Other }

    /// <summary>
    /// What the defaults depend on. At run time it is read from the real device (UniversalGaussianRenderer.CurrentDevice);
    /// in the editor it is predicted from the active build target, with the GPU vendor unknown.
    /// </summary>
    public struct SplatDevice
    {
        public SplatPlatformClass Platform;
        public SplatGraphicsApi Api;
        public SplatGpuVendor Vendor;
        /// <summary>Phones, tablets and standalone headsets (the engine's "mobile platform").</summary>
        public bool Mobile;
        /// <summary>A headset is rendering (XR running), or, for a build, the build targets a headset.</summary>
        public bool Headset;
        /// <summary>Compute shaders are available (only needed to decide whether a GPU sort can run at all).</summary>
        public bool Compute;
        /// <summary>Logical processors; 0 = unknown.</summary>
        public int Cores;
        /// <summary>System memory in megabytes; 0 = unknown.</summary>
        public int MemoryMB;

        public override string ToString()
        {
            return Platform + " " + Api + (Vendor != SplatGpuVendor.Unknown ? " " + Vendor : "") + (Headset ? " headset" : "") + (Mobile ? " mobile" : "") +
                   (Cores > 0 ? " cores=" + Cores : "") + (MemoryMB > 0 ? " memMB=" + MemoryMB : "");
        }

        /// <summary>Fills what this device check could not tell (Unknown platform, API or vendor, 0 cores / memory) from <paramref name="known"/>, for example the values baked at build time.</summary>
        public SplatDevice FilledFrom(SplatDevice known)
        {
            SplatDevice d = this;
            if (d.Platform == SplatPlatformClass.Unknown) { d.Platform = known.Platform; d.Mobile |= known.Mobile; }
            if (d.Api == SplatGraphicsApi.Unknown) d.Api = known.Api;
            if (d.Vendor == SplatGpuVendor.Unknown) d.Vendor = known.Vendor;
            if (d.Cores <= 0) d.Cores = known.Cores;
            if (d.MemoryMB <= 0) d.MemoryMB = known.MemoryMB;
            // a headset build (Quest / Android XR) knows what a generic Android device check cannot. On desktops the headset
            // state stays what the device reports (a PC VR build may run flat).
            if (d.Platform == SplatPlatformClass.AndroidPhone && known.Platform == SplatPlatformClass.AndroidXR) { d.Platform = SplatPlatformClass.AndroidXR; d.Headset = true; }
            return d;
        }
    }

    /// <summary>The value of every automatic option for one device. See <see cref="SplatPlatformDefaults"/>.</summary>
    public sealed class SplatDefaults
    {
        /// <summary>Sort: true = GPU radix sort, false = CPU counting sort on worker threads.</summary>
        public bool GpuSort;
        /// <summary>Where <see cref="GpuSort"/> is false: scenes of at least this many gaussians take the GPU radix sort after all (0 = never).</summary>
        public int GpuSortMinGaussians;
        /// <summary>GPU radix sort passes: true = tiled (a workgroup per tile of 2048 keys), false = one thread per block.</summary>
        public bool TiledRadix = true;
        /// <summary>Block size of the one-thread-per-block passes; 0 = from the scene size (128 / 256 / 1024).</summary>
        public int RadixBlock;
        /// <summary>Tiled passes are used for scenes below this many gaussians; from here up the per-block passes with <see cref="LargeRadixBlock"/>.</summary>
        public int TiledRadixMaxGaussians = int.MaxValue;
        /// <summary>Block size of the per-block passes used from <see cref="TiledRadixMaxGaussians"/> up.</summary>
        public int LargeRadixBlock;
        /// <summary>The compute view pass is used from this many gaussians up.</summary>
        public int ViewPassMinGaussians;
        /// <summary>The same threshold for a scene drawn in cluster mode (a still scene packed in spatial order, mono camera).</summary>
        public int ViewPassMinClustered;
        /// <summary>The graphics API can run the compute view pass (structured buffers in the vertex stage). A capability, not a preference.</summary>
        public bool ViewPassApi;
        /// <summary>Blend into an off-screen layer and composite once (where the pipeline and camera allow it).</summary>
        public bool Offscreen;
        /// <summary>Four indexed vertices per gaussian instead of six plain ones.</summary>
        public bool IndexedQuads;
        /// <summary>Threads one CPU sort may use.</summary>
        public int SortThreads;
        /// <summary>Frames of an animated source decoded ahead of the playhead.</summary>
        public int ReadAhead;
        /// <summary>Milliseconds per frame of a sliced sort (platforms without threads).</summary>
        public double SlicedSortBudgetMs;
        /// <summary>Re-sort when the camera moves, not only when it turns.</summary>
        public bool ResortOnMove;
        /// <summary>Browser: write a worker's order straight into the order texture.</summary>
        public bool WebDirectUpload;
        /// <summary>View pass: skip whole clusters of gaussians outside the view before the per-gaussian work (same picture).</summary>
        public bool ClusterCulling;
        /// <summary>Smallest scene drawn in cluster mode.</summary>
        public int ClusterMinGaussians;
        /// <summary>Cluster mode: one triangle per gaussian around its footprint instead of a quad (same picture).</summary>
        public bool TriangleSplats;
        /// <summary>Triangles only while the share of kept gaussians whose quad covers more than 64 pixels stays below this.</summary>
        public float TriangleLargeMax;
        /// <summary>An SH scene below the view-pass threshold takes the view pass (cluster mode) while the camera may see at most this share of it.</summary>
        public float ShViewPassMaxShare;
        /// <summary>Tiled radix: rank each tile in two 4-bit rounds instead of a bitonic sort of the tile (same order).</summary>
        public bool TileRankSplit;
        /// <summary>View-pass draw: discard fragments below the opacity cut-off instead of blending zero (same picture).</summary>
        public bool DiscardBelowCutoff;

        public SplatDefaults Clone() { return (SplatDefaults)MemberwiseClone(); }

        /// <summary>One line, every value: what the build log and the inspector print.</summary>
        public override string ToString()
        {
            var iv = CultureInfo.InvariantCulture;
            return "sort=" + (GpuSort ? "GpuRadix" : "CpuCounting" + (GpuSortMinGaussians > 0 ? "(GpuRadix from " + GpuSortMinGaussians.ToString(iv) + ")" : "")) + " radix=" + (TiledRadix ? "tiled" + (TiledRadixMaxGaussians < int.MaxValue ? "<" + TiledRadixMaxGaussians.ToString(iv) + ",block" + LargeRadixBlock.ToString(iv) : "") : "block" + (RadixBlock > 0 ? RadixBlock.ToString(iv) : "(by size)")) +
                   " viewPass=" + (ViewPassApi ? (ViewPassMinGaussians == int.MaxValue ? "SH scenes never" : "from " + ViewPassMinGaussians.ToString(iv)) + " (clustered " + ViewPassMinClustered.ToString(iv) + ")" : "unavailable") + " target=" + (Offscreen ? "Offscreen" : "Direct") +
                   " indexedQuads=" + (IndexedQuads ? "on" : "off") + " sortThreads=" + SortThreads.ToString(iv) + " readAhead=" + ReadAhead.ToString(iv) +
                   " slicedSortMs=" + SlicedSortBudgetMs.ToString("0.#", iv) +
                   " resortOnMove=" + (ResortOnMove ? "on" : "off") + " webDirectUpload=" + (WebDirectUpload ? "on" : "off") +
                   " clusters=" + (ClusterCulling ? "from " + ClusterMinGaussians.ToString(iv) : "off") + " triangles=" + (TriangleSplats ? "on" : "off") +
                   " tileRank=" + (TileRankSplit ? "split" : "bitonic") + " discard=" + (DiscardBelowCutoff ? "on" : "off");
        }
    }

    /// <summary>
    /// THE table of automatic defaults: every option whose setting is Auto (or 0 / -1 = automatic) takes its value from
    /// <see cref="Resolve"/>. Nothing else in the package decides a default by platform. Each rule cites the measurement
    /// behind it; to change a default after a benchmark, change the rule here and its line in <see cref="Sources"/>, and
    /// the pinned rows in tests/host/PlatformDefaultsTests.cs.
    ///
    /// Precedence for every option: the component's own setting (anything but Auto) &gt; a global static override (the test
    /// harness: GpuDepthSorter.BlockOverride / TiledRadix, UniversalGaussianRenderer.IndexedQuadsOverride, ResortOnMove,
    /// WebDirectUpload, SlicedSortBudgetMs, DepthSorter.MaxThreads as a cap) &gt; this table for the device the player runs on.
    /// What the device check cannot tell (an unknown platform, API or vendor) is filled from the defaults baked for the
    /// build target at build time.
    /// </summary>
    public static class SplatPlatformDefaults
    {
        /// <summary>The scene size from which the view pass beats the vertex stage on NVIDIA desktop GPUs outside VR.</summary>
        public const int NvidiaViewPassMin = 2500000;
        /// <summary>The scene size from which the per-block radix passes (blocks of 1024) beat the tiled ones on Apple desktop GPUs.</summary>
        public const int MetalTiledRadixMax = 600000;
        /// <summary>Smallest scene drawn in cluster mode.</summary>
        public const int ClusterMin = 500000;
        /// <summary>The scene size from which the view pass (cluster mode, no SH bands) beats the vertex stage in a browser on WebGPU.</summary>
        public const int WebGpuViewPassMin = 1500000;
        /// <summary>The scene size from which iPhones sort on the GPU.</summary>
        public const int IosGpuSortMin = 1500000;

        public static SplatDefaults Resolve(SplatDevice d)
        {
            var r = new SplatDefaults();
            bool web = d.Platform == SplatPlatformClass.Web;
            int cores = d.Cores > 0 ? d.Cores : Environment.ProcessorCount;

            // ---- sort method
            // Desktop-class APIs: the GPU radix sort costs about a millisecond per million gaussians and is exactly in step with
            // the frame (RTX 4090, M5 Max; README "Speed"). Phones and headsets keep the GPU for drawing; their CPU cores sort
            // behind the frame. Quest Pro, 2026-11-11: VR biker CPU 60 fps vs tiled GPU 49.3; flat window
            // (three rounds, 2026-11-11) CPU beats tiled GPU on every scene: biker 57.8-60.2 vs 39.3-42.1, skull 38.2-42.6
            // vs 25.2, apartment 16.7-18.4 vs 9.6-9.9, horned lizard 14.1-16.2 vs 9.5-9.7. Galaxy S24: the same night's rerun
            // got no numbers (screen locked); phones keep the CPU sort (earlier S24 builds: 57-60 fps at the 60 Hz limit).
            // OpenGL, WebGL2 and unknown APIs: CPU (no compute shaders, or not measured there).
            // WebGPU (desktop browsers): the GPU radix sort. RTX 4090, Chrome 156, 2026-11-12, three interleaved rounds:
            // a GPU sort costs 0.06-0.13 ms there against 2-44 ms for the worker (biker 153k to bicycle 3.1M); apartment 661k 982 vs 1144 fps
            // and horned lizard 784 vs 842 (worker ahead while the scene is small), bicycle 2.0M 874 vs 1086 with the vertex stage but
            // 1629 with the view pass, which needs the GPU sort. Phone browsers keep the worker (not measured).
            switch (d.Api)
            {
                case SplatGraphicsApi.Direct3D11:
                case SplatGraphicsApi.Direct3D12: r.GpuSort = true; break;
                case SplatGraphicsApi.Vulkan:
                case SplatGraphicsApi.Metal:
                case SplatGraphicsApi.WebGPU: r.GpuSort = !d.Mobile; break;
                default: r.GpuSort = false; break;
            }
            if (!d.Compute) r.GpuSort = false;
            // iPhone (Metal, not a headset): with cluster culling the GPU sort draws only the clusters in view, which the CPU
            // order cannot. iPhone 14 (A15), 2026-11-12, three rounds, fps CPU / GPU radix: biker 153k 58.4 /
            // 59.9, skull 247k 60.0 / 60.0, apartment 661k 39.8 / 34.8, horned lizard 786k 34.6 / 33.9, bicycle 1.0M 60.0 /
            // 60.0, 2.0M 37.8 / 50.6, 3.1M 26.6 / 30.9, 6.1M 12.4 / 19.2. So the CPU below, the GPU sort from 1.5M.
            // Android phones (S24, Adreno 750) keep the CPU sort at every size (GPU far behind, 3.1M 10.3 vs 22.5).
            if (!r.GpuSort && d.Compute && d.Api == SplatGraphicsApi.Metal && d.Platform == SplatPlatformClass.IOS && !d.Headset) r.GpuSortMinGaussians = IosGpuSortMin;

            // ---- GPU radix passes
            // Tiled passes everywhere: RTX 4090 6.1M 349 -> 568 fps on D3D11, 328 -> 509 on Vulkan; Quest Pro VR
            // skull 28.7 vs 22.6 with the one-thread-per-block passes; Quest flat window 25-55 % faster than block 1024
            // (three rounds: biker 39.3-42.1 vs 30.3-31.8, skull 25.2 vs 19.4-21.1, apartment 9.6-9.9 vs 6.5-6.6, horned
            // lizard 9.5-9.7 vs 6.3). The block passes stay for comparison.
            r.TiledRadix = true;
            r.RadixBlock = 0;
            // Apple desktop GPUs (Metal, not mobile), with bitonic tiles: from about 600k gaussians the per-block passes with
            // blocks of 1024 were faster. M5 Max, 2026-11-12, URP, two rounds (fps tiled vs block
            // 1024): apartment 661k 499 vs 518, horned lizard 786k 440 vs 477, bicycle 1M 849 vs 882, 2M 379 vs 416,
            // 3.1M 244 vs 263, 6.1M 117 vs 126; tiled wins below (biker 153k 1553 vs 1420, skull 247k 868 vs 825). The
            // built-in pipeline shows the same pattern. Until a Metal-tuned tiled variant exists. M1 Max: not yet measured.
            // With the two-round tile ranking (TileRankSplit, perf-culling) the tiled passes are far ahead on Apple GPUs as well:
            // M1 Max, built-in, 2026-11-12, fps split / bitonic tiles / block 1024:
            // biker 938 / 923 / 470, skull 501 / 483 / 291, apartment 223 / 218 / 189, horned lizard 176 / 158 / 162,
            // bicycle 6.1M 129 / 93 / 70. Cluster culling needs the tiled passes. So no per-block passes on Metal any more.
            // M5 Max with the split ranking: to be re-measured.
            r.TiledRadixMaxGaussians = int.MaxValue; r.LargeRadixBlock = 0;
            r.TileRankSplit = true;

            // ---- cluster culling (view pass)
            // RTX 4090, URP Vulkan 1024x768, 6.1M bicycle, GPU ms (perf-culling, 2026-11-12): orbit 1.97 -> 1.32, looking
            // away 1.52 -> 0.26; built-in device test 6.1M 515 -> 1143 fps (Vulkan), 567 -> 1078 (D3D11), 523 -> 1079 (D3D12).
            // Below about 500k the extra passes cost more than they save (biker 153k 23 % slower, skull 247k 2 %, apartment
            // 661k level, horned lizard 786k faster).
            r.ClusterCulling = true;
            r.ClusterMinGaussians = ClusterMin;
            // One triangle per gaussian in cluster mode: 6.1M bicycle orbit 1.19 -> 1.06 ms (URP Vulkan); on the close 153k
            // biker the larger area made it 4 % slower, hence only where clusters run (large scenes, small splats).
            r.TriangleSplats = true;
            // Share of large kept gaussians (quad over 64 px): 6.1M bicycle orbit 0.08 (triangles 1003 fps, quads 860), apartment
            // inside view 0.63 (quads 2510, triangles 2414), horned lizard 0.26 (triangles 1913-1941, quads 1776), RTX 4090 URP Vulkan.
            r.TriangleLargeMax = 0.45f;
            // SH scenes below NVIDIA's view-pass threshold: the view pass in cluster mode while little of the scene may be seen
            // (horned lizard 786k SH3, RTX 4090 URP Vulkan: looking away 3789 fps vertex stage vs 4942 view pass).
            r.ShViewPassMaxShare = d.Vendor == SplatGpuVendor.Nvidia && !d.Mobile && !d.Headset ? 0.4f : 0f;
            // Discarding below the cut-off: no difference measured (6.1M orbit 1.057 vs 1.060 ms): off.
            r.DiscardBelowCutoff = false;

            // ---- compute view pass
            // Structured buffers in the vertex stage: Direct3D 11/12, Vulkan, Metal (desktop OpenGL works but is not in the
            // list; GpuDepthSorter.ViewPassOverride forces it for tests).
            // WebGPU: storage buffers in the vertex stage are core WebGPU; the view pass, cluster culling and the GPU sorts match
            // the reference rasteriser in Chrome (RTX 4090 Direct3D 12 backend and SwiftShader, 2026-11-12).
            r.ViewPassApi = d.Api == SplatGraphicsApi.Direct3D11 || d.Api == SplatGraphicsApi.Direct3D12 || d.Api == SplatGraphicsApi.Vulkan || d.Api == SplatGraphicsApi.Metal ||
                            d.Api == SplatGraphicsApi.WebGPU;
            // RTX 4090: the vertex stage is 7-25 % faster below about 2.5 million gaussians (D3D11, D3D12, Vulkan), 30-60 %
            // slower at six million; M5 Max: the view pass wins at every size; headsets: the view pass draws both eyes from
            // one projection. So only NVIDIA desktop outside VR waits for large scenes.
            r.ViewPassMinGaussians = d.Vendor == SplatGpuVendor.Nvidia && !d.Mobile && !d.Headset ? NvidiaViewPassMin : 0;
            // With cluster culling the view pass wins much earlier on NVIDIA: from the cluster threshold (see below). RTX 4090,
            // URP Vulkan, 3 rounds, orbit fps vertex stage / view pass in cluster mode: bicycle 1.0M 3795 / 5049, 2.0M 1885 /
            // 3081, apartment 661k 2314 / 2414; horned lizard 786k (SH3) 2043 / 1952 orbiting but 3789 / 4942 looking away.
            r.ViewPassMinClustered = r.ViewPassMinGaussians > 0 ? Math.Min(r.ViewPassMinGaussians, ClusterMin) : 0;
            // WebGPU (the GPU vendor is not known in a browser): scenes without SH bands take the view pass in cluster mode
            // from WebGpuViewPassMin, scenes with SH bands keep the vertex stage (the view pass evaluates SH several times
            // slower there). RTX 4090, Chrome 156, 2026-11-12, fps vertex stage / view pass in cluster mode: bicycle 1.0M 1920 / 1765,
            // 2.0M 874 / 1629, 3.1M 569 / 1282; horned lizard 786k SH3 784 / 107 (499 without clusters), skull 247k SH3 1935 / 1592.
            if (d.Api == SplatGraphicsApi.WebGPU) { r.ViewPassMinGaussians = int.MaxValue; r.ViewPassMinClustered = WebGpuViewPassMin; }

            // ---- blend target
            // Phones and tablets: blending into the back buffer is several times slower on tile-based GPUs. Desktop GPUs,
            // Apple's included: direct measured faster (M5 Max, three interleaved runs: 16-30 % on four of five scenes, level
            // on the fifth). Stereo cameras never get the layer (a structural rule in the renderer, not a default).
            r.Offscreen = d.Mobile;

            // ---- indexed quads
            // Faster on Direct3D 11 and Metal, slower on Direct3D 12 and Vulkan; browsers: never slower by more than 1 %,
            // 3-8 % faster on four of six scene / machine pairs.
            r.IndexedQuads = web || d.Api == SplatGraphicsApi.Direct3D11 || d.Api == SplatGraphicsApi.Metal;

            // ---- CPU sort threads, read-ahead
            // Browsers have no threads (the order comes from a web worker); elsewhere one core is left to the main thread,
            // capped at 12 (6.1M gaussians sort in about 8-13 ms on desktop CPUs, DESIGN.md).
            r.SortThreads = web ? 1 : Math.Max(1, Math.Min(12, cores - 1));
            r.ReadAhead = web ? 1 : Math.Max(2, Math.Min(8, cores - 2));

            // ---- the rest: the same everywhere
            r.SlicedSortBudgetMs = 3.0; // no-thread platforms only: 3 ms of a 16.7 ms frame
            r.ResortOnMove = true;      // keys are relative to the camera; off only to show what it is for
            r.WebDirectUpload = true;   // browsers: the worker's order goes straight into the texture
            return r;
        }

        /// <summary>Where each rule comes from: shown in the inspector's tooltips and the build log.</summary>
        public static readonly IReadOnlyDictionary<string, string> Sources = new Dictionary<string, string>
        {
            { "sortMode", "GPU radix on desktop D3D11/D3D12/Vulkan/Metal (about 1 ms per million gaussians) and WebGPU in desktop browsers (RTX 4090, Chrome 156: 0.06-0.13 ms per sort; the view pass of large scenes needs it); CPU on phones and headsets (Quest Pro VR biker 60 vs 49.3 fps, flat window CPU beats tiled GPU on all four scenes, 2026-11-11) and on OpenGL / WebGL2; iPhones take the GPU sort from 1.5M gaussians (iPhone 14: 2.0M 37.8 -> 50.6 fps, 6.1M 12.4 -> 19.2; apartment 661k 39.8 vs 34.8 stays CPU)." },
            { "radixPasses", "Tiled (RTX 4090 6.1M 349 -> 568 fps D3D11, 328 -> 509 Vulkan; Quest Pro skull 28.7 vs 22.6 VR, 25-55 % faster than block 1024 flat). Tiled at every size since the two-round tile ranking (M1 Max: 6.1M 129 vs 70 fps for block 1024, skull 501 vs 291); M5 Max to be re-measured (with bitonic tiles block 1024 won from 600k)." },
            { "tileRankSplit", "Two 4-bit rounds per tile instead of a bitonic sort: RTX 4090 URP Vulkan 6.1M orbit 1.32 -> 1.27 ms; M1 Max 6.1M 93 -> 129 fps." },
            { "clusterCulling", "On from 500k gaussians: RTX 4090 URP Vulkan 6.1M orbit 1.97 -> 1.32 ms, looking away 1.52 -> 0.26 ms; below 500k slower (biker 153k -23 %)." },
            { "triangleSplats", "On where clusters run: 6.1M orbit 1.19 -> 1.06 ms; on the close 153k biker 4 % slower." },
            { "discardBelowCutoff", "Off: no difference measured (6.1M orbit 1.057 vs 1.060 ms)." },
            { "viewPassMinGaussians", "2.5M on NVIDIA desktop outside VR (vertex stage 7-25 % faster below that on an RTX 4090); 0 elsewhere (M5 Max: the view pass wins at every size). A scene in cluster mode without SH bands from 500k (RTX 4090 URP Vulkan orbit: 1.0M 3795 -> 5049 fps, 2.0M 1885 -> 3081, apartment 2314 -> 2414); with SH the vertex stage stays faster (horned lizard SH3 2043 vs 1952). WebGPU (browsers, vendor unknown): scenes without SH in cluster mode from 1.5M (RTX 4090 Chrome 156: 2.0M 874 -> 1629 fps, 1.0M 1920 -> 1765), SH scenes never (horned lizard 784 -> 107)." },
            { "target", "Off-screen layer on phones and tablets (tile-based blending); direct on desktop, Apple included (M5 Max: direct 16-30 % faster on four of five scenes)." },
            { "indexedQuads", "On for Direct3D 11, Metal and browsers (browsers 3-8 % faster on four of six pairs); off for Direct3D 12, Vulkan and OpenGL (slower there)." },
            { "sortThreads", "Cores - 1, at most 12; 1 in browsers (no threads)." },
            { "readAhead", "Cores - 2, between 2 and 8; 1 in browsers." },
            { "slicedSortBudgetMs", "3 ms per frame where there are no threads." },
            { "resortOnMove", "On everywhere: depth keys are relative to the camera." },
            { "webDirectUpload", "On everywhere: the worker's order goes straight into the texture." },
        };

        /// <summary>One representative device per row of the documented table (vendor unknown unless the row is about it).</summary>
        public static IEnumerable<KeyValuePair<string, SplatDevice>> Rows()
        {
            yield return Row("Windows, Direct3D 11, NVIDIA", SplatPlatformClass.Windows, SplatGraphicsApi.Direct3D11, SplatGpuVendor.Nvidia, false, false, 32768);
            yield return Row("Windows, Direct3D 11, other GPU", SplatPlatformClass.Windows, SplatGraphicsApi.Direct3D11, SplatGpuVendor.Other, false, false, 32768);
            yield return Row("Windows, Direct3D 12, NVIDIA", SplatPlatformClass.Windows, SplatGraphicsApi.Direct3D12, SplatGpuVendor.Nvidia, false, false, 32768);
            yield return Row("Windows, Vulkan, NVIDIA", SplatPlatformClass.Windows, SplatGraphicsApi.Vulkan, SplatGpuVendor.Nvidia, false, false, 32768);
            yield return Row("Windows, Vulkan, other GPU", SplatPlatformClass.Windows, SplatGraphicsApi.Vulkan, SplatGpuVendor.Other, false, false, 32768);
            yield return Row("Windows PC VR, Direct3D 11, NVIDIA", SplatPlatformClass.Windows, SplatGraphicsApi.Direct3D11, SplatGpuVendor.Nvidia, false, true, 32768);
            yield return Row("macOS, Metal", SplatPlatformClass.MacOS, SplatGraphicsApi.Metal, SplatGpuVendor.Other, false, false, 65536);
            yield return Row("Linux, Vulkan, NVIDIA", SplatPlatformClass.Linux, SplatGraphicsApi.Vulkan, SplatGpuVendor.Nvidia, false, false, 32768);
            yield return Row("Linux, OpenGL core", SplatPlatformClass.Linux, SplatGraphicsApi.OpenGLCore, SplatGpuVendor.Other, false, false, 32768);
            yield return Row("iOS, Metal", SplatPlatformClass.IOS, SplatGraphicsApi.Metal, SplatGpuVendor.Other, true, false, 6144);
            yield return Row("Android phone, Vulkan", SplatPlatformClass.AndroidPhone, SplatGraphicsApi.Vulkan, SplatGpuVendor.Other, true, false, 8192);
            yield return Row("Android phone, OpenGL ES 3", SplatPlatformClass.AndroidPhone, SplatGraphicsApi.OpenGLES3, SplatGpuVendor.Other, true, false, 8192);
            yield return Row("Quest / Android XR, Vulkan", SplatPlatformClass.AndroidXR, SplatGraphicsApi.Vulkan, SplatGpuVendor.Other, true, true, 12288);
            yield return Row("visionOS, Metal", SplatPlatformClass.VisionOS, SplatGraphicsApi.Metal, SplatGpuVendor.Other, true, true, 16384);
            yield return Row("Browser, WebGL2", SplatPlatformClass.Web, SplatGraphicsApi.WebGL2, SplatGpuVendor.Unknown, false, false, 0);
            yield return Row("Browser, WebGPU", SplatPlatformClass.Web, SplatGraphicsApi.WebGPU, SplatGpuVendor.Unknown, false, false, 0);
        }

        static KeyValuePair<string, SplatDevice> Row(string name, SplatPlatformClass p, SplatGraphicsApi api, SplatGpuVendor v, bool mobile, bool headset, int memMB)
        {
            bool compute = api != SplatGraphicsApi.WebGL2; // WebGL2 has no compute shaders
            return new KeyValuePair<string, SplatDevice>(name, new SplatDevice { Platform = p, Api = api, Vendor = v, Mobile = mobile, Headset = headset, Compute = compute, Cores = 8, MemoryMB = memMB });
        }

        /// <summary>The documented table as Markdown (cores = 8 for the CPU rows).</summary>
        public static string TableMarkdown()
        {
            var sb = new StringBuilder();
            sb.Append("| Platform | Sort | Radix passes | View pass from | Target | Indexed quads | Sort threads | Read-ahead |\n|---|---|---|---|---|---|---|---|\n");
            var iv = CultureInfo.InvariantCulture;
            foreach (var row in Rows())
            {
                SplatDefaults r = Resolve(row.Value);
                sb.Append("| ").Append(row.Key).Append(" | ").Append(r.GpuSort ? "GPU radix" : r.GpuSortMinGaussians > 0 ? "CPU, GPU radix from " + r.GpuSortMinGaussians.ToString("N0", iv) : "CPU").Append(" | ")
                  .Append(r.TiledRadix ? (r.TiledRadixMaxGaussians < int.MaxValue ? "tiled below " + r.TiledRadixMaxGaussians.ToString("N0", iv) + ", block " + r.LargeRadixBlock.ToString(iv) + " above" : "tiled") : "block")
                  .Append(" | ").Append(!r.ViewPassApi ? "n/a" : r.ViewPassMinGaussians == int.MaxValue ? "no SH: " + r.ViewPassMinClustered.ToString("N0", iv) + "; SH: never" : r.ViewPassMinGaussians.ToString("N0", iv)).Append(" | ").Append(r.Offscreen ? "off-screen" : "direct")
                  .Append(" | ").Append(r.IndexedQuads ? "on" : "off").Append(" | ").Append(r.SortThreads.ToString(iv)).Append(" | ").Append(r.ReadAhead.ToString(iv)).Append(" |\n");
            }
            return sb.ToString();
        }
    }
}
