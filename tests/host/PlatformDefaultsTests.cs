// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting.HostTests
{
    /// <summary>
    /// The platform defaults table (SplatPlatformDefaults): the documented rows are pinned, and over every combination of
    /// platform, API, vendor, mobile and headset the table gives what the scattered rules it replaced gave.
    /// When a benchmark changes a default, change the rule, its row here and the documentation table together.
    /// </summary>
    public static class PlatformDefaultsTests
    {
        public static void Run()
        {
            T.Run("platform defaults: pinned rows", Pinned);
            T.Run("platform defaults: same as the rules they replaced, every combination", SameAsBefore);
            T.Run("platform defaults: build-time values fill what the device check cannot tell", Filled);
        }

        // name -> sort, tiled, viewPassMin, offscreen, indexed, threads(8 cores), readAhead(8 cores)
        static readonly object[][] Expected =
        {
            new object[] { "Windows, Direct3D 11, NVIDIA", true, true, 2500000, false, true, 7, 6 },
            new object[] { "Windows, Direct3D 11, other GPU", true, true, 0, false, true, 7, 6 },
            new object[] { "Windows, Direct3D 12, NVIDIA", true, true, 2500000, false, false, 7, 6 },
            new object[] { "Windows, Vulkan, NVIDIA", true, true, 2500000, false, false, 7, 6 },
            new object[] { "Windows, Vulkan, other GPU", true, true, 0, false, false, 7, 6 },
            new object[] { "Windows PC VR, Direct3D 11, NVIDIA", true, true, 0, false, true, 7, 6 },
            new object[] { "macOS, Metal", true, true, 0, false, true, 7, 6 },
            new object[] { "Linux, Vulkan, NVIDIA", true, true, 2500000, false, false, 7, 6 },
            new object[] { "Linux, OpenGL core", false, true, 0, false, false, 7, 6 },
            new object[] { "iOS, Metal", false, true, 0, true, true, 7, 6 },
            new object[] { "Android phone, Vulkan", false, true, 0, true, false, 7, 6 },
            new object[] { "Android phone, OpenGL ES 3", false, true, 0, true, false, 7, 6 },
            new object[] { "Quest / Android XR, Vulkan", false, true, 0, true, false, 7, 6 },
            new object[] { "visionOS, Metal", false, true, 0, true, true, 7, 6 },
            new object[] { "Browser, WebGL2", false, true, 0, false, true, 1, 1 },
            new object[] { "Browser, WebGPU", true, true, int.MaxValue, false, true, 1, 1 },
        };

        static void Pinned()
        {
            int seen = 0;
            foreach (var row in SplatPlatformDefaults.Rows())
            {
                object[] e = Array.Find(Expected, x => (string)x[0] == row.Key);
                T.True(e != null, "a pinned row for " + row.Key);
                SplatDefaults r = SplatPlatformDefaults.Resolve(row.Value);
                string got = r.GpuSort + " " + r.TiledRadix + " " + r.ViewPassMinGaussians + " " + r.Offscreen + " " + r.IndexedQuads + " " + r.SortThreads + " " + r.ReadAhead;
                string want = e[1] + " " + e[2] + " " + e[3] + " " + e[4] + " " + e[5] + " " + e[6] + " " + e[7];
                T.True(got == want, row.Key + ": " + want + " (got " + got + ")");
                // perf-culling: the two-round tile ranking made the tiled passes win on Apple GPUs too (M1 Max), so no per-block passes anywhere
                T.True(r.TiledRadixMaxGaussians == int.MaxValue && r.LargeRadixBlock == 0 && r.TileRankSplit, row.Key + ": radix passes tiled at every size");
                T.True(r.ClusterCulling && r.ClusterMinGaussians == 500000 && r.TriangleSplats && !r.DiscardBelowCutoff, row.Key + ": cluster culling defaults");
                T.True(r.ResortOnMove && r.WebDirectUpload && r.SlicedSortBudgetMs == 3.0, row.Key + ": the same-everywhere options");
                T.Eq(r.GpuSortMinGaussians, row.Key == "iOS, Metal" ? 1500000 : 0, row.Key + ": GPU sort from a scene size (iPhones only)");
                seen++;
            }
            T.Eq(seen, Expected.Length, "rows");
            string table = SplatPlatformDefaults.TableMarkdown();
            T.True(table.Contains("Quest / Android XR, Vulkan | CPU"), "the Markdown table");
            T.True(table.Contains("Browser, WebGPU | GPU radix"), "the WebGPU row of the Markdown table");
            foreach (var k in new[] { "sortMode", "radixPasses", "viewPassMinGaussians", "target", "indexedQuads", "sortThreads", "readAhead", "slicedSortBudgetMs", "resortOnMove", "webDirectUpload" })
                T.True(SplatPlatformDefaults.Sources.ContainsKey(k), "a measurement source for " + k);
        }

        static void SameAsBefore()
        {
            int n = 0;
            foreach (SplatPlatformClass p in Enum.GetValues(typeof(SplatPlatformClass)))
            foreach (SplatGraphicsApi api in Enum.GetValues(typeof(SplatGraphicsApi)))
            foreach (SplatGpuVendor v in Enum.GetValues(typeof(SplatGpuVendor)))
            for (int bits = 0; bits < 8; bits++)
            foreach (int cores in new[] { 1, 2, 4, 8, 16, 32 })
            foreach (int mem in new[] { 2048, 8000, 16384, 32768, 65536 })
            {
                var d = new SplatDevice { Platform = p, Api = api, Vendor = v, Mobile = (bits & 1) != 0, Headset = (bits & 2) != 0, Compute = (bits & 4) != 0, Cores = cores, MemoryMB = mem };
                SplatDefaults r = SplatPlatformDefaults.Resolve(d);
                bool web = p == SplatPlatformClass.Web;
                // the rules as they were written in the renderer and the component before the table (main a8b01df), (the 600k per-block rule for macOS Metal
                // of 2026-11-12 was undone by the two-round tile ranking, perf-culling)
                // (webgpu branch: WebGPU measured in Chrome on 2026-11-12: GPU sort on desktop browsers; view pass only in cluster mode without SH, from 1.5M)
                bool gpu = d.Compute && (api == SplatGraphicsApi.Direct3D11 || api == SplatGraphicsApi.Direct3D12 || ((api == SplatGraphicsApi.Vulkan || api == SplatGraphicsApi.Metal || api == SplatGraphicsApi.WebGPU) && !d.Mobile));
                int viewMin = api == SplatGraphicsApi.WebGPU ? int.MaxValue : v == SplatGpuVendor.Nvidia && !d.Mobile && !d.Headset ? 2500000 : 0;
                bool indexed = web || api == SplatGraphicsApi.Direct3D11 || api == SplatGraphicsApi.Metal;
                int ahead = web ? 1 : Math.Max(2, Math.Min(8, cores - 2));
                int threads = web ? 1 : Math.Max(1, Math.Min(12, cores - 1));
                bool viewApi = api == SplatGraphicsApi.Direct3D11 || api == SplatGraphicsApi.Direct3D12 || api == SplatGraphicsApi.Vulkan || api == SplatGraphicsApi.Metal || api == SplatGraphicsApi.WebGPU;
                if (r.GpuSort != gpu || r.ViewPassMinGaussians != viewMin || r.IndexedQuads != indexed || r.Offscreen != d.Mobile ||
                    r.ReadAhead != ahead || r.SortThreads != threads || r.ViewPassApi != viewApi || !r.TiledRadix || r.RadixBlock != 0 ||
                    r.TiledRadixMaxGaussians != int.MaxValue || r.LargeRadixBlock != 0)
                    throw new Exception("differs from the earlier rules for " + d + ": " + r);
                n++;
            }
            T.True(n > 10000, "combinations checked");
        }

        static void Filled()
        {
            var questBuild = new SplatDevice { Platform = SplatPlatformClass.AndroidXR, Api = SplatGraphicsApi.Vulkan, Mobile = true, Headset = true };
            var device = new SplatDevice { Platform = SplatPlatformClass.AndroidPhone, Api = SplatGraphicsApi.Unknown, Mobile = true, Compute = true, Cores = 8, MemoryMB = 12000 };
            SplatDevice f = device.FilledFrom(questBuild);
            T.True(f.Platform == SplatPlatformClass.AndroidXR && f.Headset && f.Api == SplatGraphicsApi.Vulkan && f.Cores == 8, "a Quest build fills the headset and the API");
            var pcvr = new SplatDevice { Platform = SplatPlatformClass.Windows, Api = SplatGraphicsApi.Direct3D11, Headset = true };
            var flat = new SplatDevice { Platform = SplatPlatformClass.Windows, Api = SplatGraphicsApi.Direct3D11, Vendor = SplatGpuVendor.Nvidia, Compute = true, Cores = 16, MemoryMB = 32768 };
            T.True(!flat.FilledFrom(pcvr).Headset, "a PC VR build running flat stays flat");
            T.True(flat.FilledFrom(pcvr).Vendor == SplatGpuVendor.Nvidia, "known values are kept");
        }
    }
}
