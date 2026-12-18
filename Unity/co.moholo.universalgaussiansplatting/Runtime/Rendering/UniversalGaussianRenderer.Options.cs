// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>An on/off option whose default comes from the platform table.</summary>
    public enum SplatToggle
    {
        /// <summary>The best known value for the platform (SplatPlatformDefaults).</summary>
        Auto,
        Off,
        On,
    }

    /// <summary>How the GPU radix sort runs its passes.</summary>
    public enum SplatRadixPasses
    {
        /// <summary>The best known passes for the platform (tiled everywhere at present).</summary>
        Auto,
        /// <summary>A workgroup per tile of 2048 keys: shared-memory histogram, stable local sort, contiguous scatter.</summary>
        Tiled,
        /// <summary>One GPU thread walks one block of gaussians (the earlier passes; block size from radixBlockSize).</summary>
        PerBlock,
    }

    /// <summary>
    /// The performance options that have no field in the renderer's main file. Every one defaults to Auto, which takes
    /// the value of <see cref="SplatPlatformDefaults"/> for the device the player runs on; the global statics of the test
    /// harness override Auto, a value set here overrides both.
    /// </summary>
    public sealed partial class UniversalGaussianRenderer
    {
        [Tooltip("GPU radix sort passes. Auto = the best known for the platform (tiled). PerBlock = one thread per block, sized by Radix Block Size.")]
        public SplatRadixPasses radixPasses = SplatRadixPasses.Auto;
        [Tooltip("Gaussians per block of the per-block radix passes (a power of two, 16 - 4096). 0 = from the scene size (128 below 1.5M, 256 below 5M, 1024 above).")]
        [Range(0, 4096)] public int radixBlockSize = 0;
        [Tooltip("Four indexed vertices per gaussian instead of six plain ones. Same image. Auto = on for Direct3D 11, Metal and browsers, off for Direct3D 12, Vulkan and OpenGL (measured).")]
        public SplatToggle indexedQuads = SplatToggle.Auto;
        [Tooltip("Threads one CPU sort may use. 0 = automatic (cores - 1, at most 12; 1 in browsers).")]
        [Range(0, 64)] public int sortThreads = 0;
        [Tooltip("Re-sort when the camera moves, not only when it turns. Auto = on (depth keys are relative to the camera; Off shows the blending errors it prevents).")]
        public SplatToggle resortOnMove = SplatToggle.Auto;
        [Tooltip("Browsers: write the sort worker's order straight into the order texture. Auto = on. Off goes through managed arrays (for comparison).")]
        public SplatToggle webDirectUpload = SplatToggle.Auto;
        [Tooltip("Platforms without threads: milliseconds per frame a large sort may take (it is spread over frames). 0 = automatic (3 ms).")]
        [Range(0f, 33f)] public float slicedSortBudgetMs = 0f;
        [Tooltip("View pass: skip whole clusters of gaussians outside the view before the per-gaussian work, sort and draw only the visible ones. Same image. Auto = on from Cluster Min Gaussians.")]
        public SplatToggle clusterCulling = SplatToggle.Auto;
        [Tooltip("Smallest scene drawn with cluster culling (below it the extra passes cost more than they save). -1 = automatic (500,000).")]
        public int clusterMinGaussians = -1;
        [Tooltip("With cluster culling: one triangle per gaussian around its footprint instead of a quad of two. Same image. Auto = on.")]
        public SplatToggle triangleSplats = SplatToggle.Auto;
        [Tooltip("Tiled radix sort: rank each tile in two 4-bit rounds instead of a bitonic sort of the tile. Same order. Auto = on.")]
        public SplatToggle tileRankSplit = SplatToggle.Auto;
        [Tooltip("View-pass draw: discard fragments below the opacity cut-off instead of blending zero. Same image. Auto = off (no difference measured).")]
        public SplatToggle discardBelowCutoff = SplatToggle.Auto;

        /// <summary>What every automatic option resolves to on this device (the platform table for the real device).</summary>
        public static SplatDefaults PlatformDefaults { get { return SplatDeviceInfo.Defaults; } }

        /// <summary>The radix passes in use: true = tiled.</summary>
        public bool EffectiveTiledRadix
        {
            get
            {
                if (radixPasses == SplatRadixPasses.Tiled) return true;
                if (radixPasses == SplatRadixPasses.PerBlock) return false;
                SplatDefaults d = PlatformDefaults;
                return d.TiledRadix && _count < d.TiledRadixMaxGaussians;
            }
        }

        public bool EffectiveIndexedQuads
        {
            get
            {
                if (indexedQuads != SplatToggle.Auto) return indexedQuads == SplatToggle.On;
                if (IndexedQuadsOverride.HasValue) return IndexedQuadsOverride.Value;
                return PlatformDefaults.IndexedQuads;
            }
        }

        public bool EffectiveResortOnMove
        {
            get
            {
                if (resortOnMove != SplatToggle.Auto) return resortOnMove == SplatToggle.On;
                if (ResortOnMove.HasValue) return ResortOnMove.Value;
                return PlatformDefaults.ResortOnMove;
            }
        }

        public bool EffectiveWebDirectUpload
        {
            get
            {
                if (webDirectUpload != SplatToggle.Auto) return webDirectUpload == SplatToggle.On;
                if (WebDirectUpload.HasValue) return WebDirectUpload.Value;
                return PlatformDefaults.WebDirectUpload;
            }
        }

        public double EffectiveSlicedSortBudgetMs
        {
            get
            {
                if (slicedSortBudgetMs > 0f) return slicedSortBudgetMs;
                if (SlicedSortBudgetMs.HasValue) return SlicedSortBudgetMs.Value;
                return PlatformDefaults.SlicedSortBudgetMs;
            }
        }

        /// <summary>Threads of one CPU sort (1 where the platform has none).</summary>
        public int EffectiveSortThreads
        {
            get
            {
                if (!ThreadsAvailable) return 1;
                if (sortThreads > 0) return sortThreads;
                if (DepthSorter.MaxThreadsOverridden) return DepthSorter.MaxThreads;
                return PlatformDefaults.SortThreads;
            }
        }

        public bool EffectiveClusterCulling
        {
            get
            {
                if (clusterCulling != SplatToggle.Auto) return clusterCulling == SplatToggle.On;
                if (ClusterCulling.HasValue) return ClusterCulling.Value;
                return PlatformDefaults.ClusterCulling;
            }
        }

        public int EffectiveClusterMinGaussians
        {
            get
            {
                if (clusterMinGaussians >= 0) return clusterMinGaussians;
                if (ClusterMinCount.HasValue) return ClusterMinCount.Value;
                return PlatformDefaults.ClusterMinGaussians;
            }
        }

        /// <summary>
        /// One triangle per gaussian: only where cluster mode runs, and only while few kept gaussians are large on screen (a
        /// triangle has 1.3 times the quad's area: it saves vertices and costs fragments), unless set.
        /// </summary>
        public bool EffectiveTriangleSplats(bool clustered)
        {
            if (triangleSplats != SplatToggle.Auto) return triangleSplats == SplatToggle.On;
            if (GpuDepthSorter.TriangleSplats.HasValue) return GpuDepthSorter.TriangleSplats.Value;
            if (!(PlatformDefaults.TriangleSplats && clustered)) return false;
            float f = LargeFraction;
            if (f < 0f) return true;
            float max = PlatformDefaults.TriangleLargeMax;
            _trianglesAuto = _trianglesAuto ? f < max : f < max * 0.8f; // a margin, so that the shape does not flip back and forth
            return _trianglesAuto;
        }

        /// <summary>Of the gaussians kept by the last read-back cluster-mode sort, the share that is large on screen (-1 = not known).</summary>
        public float LargeFraction { get { return _gpuSorter != null && _gpuSorter.LargeKept >= 0 && _gpuSorter.StatKept > 0 ? (float)_gpuSorter.LargeKept / _gpuSorter.StatKept : -1f; } }

        public bool EffectiveTileRankSplit
        {
            get
            {
                if (tileRankSplit != SplatToggle.Auto) return tileRankSplit == SplatToggle.On;
                if (GpuDepthSorter.LocalSplit.HasValue) return GpuDepthSorter.LocalSplit.Value;
                return PlatformDefaults.TileRankSplit;
            }
        }

        public bool EffectiveDiscardBelowCutoff
        {
            get
            {
                if (discardBelowCutoff != SplatToggle.Auto) return discardBelowCutoff == SplatToggle.On;
                if (DiscardBelowCutoff.HasValue) return DiscardBelowCutoff.Value;
                return PlatformDefaults.DiscardBelowCutoff;
            }
        }

        /// <summary>The view pass threshold in use (viewPassMinGaussians, or the platform's when it is -1).</summary>
        public int EffectiveViewPassMinGaussians { get { return viewPassMinGaussians >= 0 ? viewPassMinGaussians : PlatformDefaults.ViewPassMinGaussians; } }

        void ConfigureSorter(GpuDepthSorter s)
        {
            s.Tiled = EffectiveTiledRadix;
            s.Split = EffectiveTileRankSplit;
            SplatDefaults d = PlatformDefaults;
            bool large = radixPasses == SplatRadixPasses.Auto && d.TiledRadix && _count >= d.TiledRadixMaxGaussians;
            s.Block = radixBlockSize > 0 ? radixBlockSize : large ? d.LargeRadixBlock : d.RadixBlock;
        }
    }
}
