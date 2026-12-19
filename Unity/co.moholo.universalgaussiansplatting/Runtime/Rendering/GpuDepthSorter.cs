// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Runs the compute-shader sorts (radix or bitonic) and writes the draw order into a render
    /// texture the splat pass reads. One instance serves all cameras of a renderer; the work
    /// buffers are shared, each camera owns its order texture.
    /// </summary>
    public sealed class GpuDepthSorter : IDisposable
    {
        /// <summary>Global override (test harness, -sortBlock): gaussians per block of the radix passes, which selects the one-thread-per-block passes; 0 = no override.</summary>
        public static int BlockOverride;
        /// <summary>Global override: false forces the one-thread-per-block passes for every sorter. True = each sorter follows its own <see cref="Tiled"/>.</summary>
        public static bool TiledRadix = true;
        /// <summary>This sorter's radix passes, set by the renderer from its settings (SplatPlatformDefaults): true = tiled.</summary>
        public bool Tiled = true;
        /// <summary>This sorter's block size for the one-thread-per-block passes; 0 = from the count.</summary>
        public int Block;
        bool UseTiled { get { return TiledRadix && BlockOverride <= 0 && Tiled; } }
        const int Tile = 2048;
        /// <summary>
        /// For measurements only: every radix pass (<see cref="RepeatSort"/>) or view-pass dispatch (<see cref="RepeatProject"/>)
        /// runs this many extra times with the same inputs and the same result, so the frame-time difference is that stage's cost.
        /// </summary>
        public static int RepeatSort, RepeatProject;
        /// <summary>Tiled radix: rank each tile in two 4-bit rounds instead of a bitonic sort of the tile. Same result.</summary>
        public static bool? LocalSplit;
        /// <summary>This sorter's tile ranking (set by the renderer from the platform table): true = two 4-bit rounds.</summary>
        public bool Split = true;
        /// <summary>
        /// View-pass draw: one triangle per gaussian that encloses its quad, instead of a quad of two triangles. Half the
        /// primitives and three vertices instead of four, for twice the area (the extra pixels are below the opacity cut-off,
        /// so the picture is the same). Null = the renderer decides (large scenes, where splats are small on screen).
        /// </summary>
        public static bool? TriangleSplats;

        // One GPU thread walks one block in order (that keeps the sort stable without wave operations). Small blocks mean
        // more threads and shorter walks, but the per-block table of 256 counters must not outgrow the data it describes.
        int BlockFor(int count)
        {
            if (UseTiled) return Tile;
            int bs = BlockOverride > 0 ? BlockOverride : Block;
            int block = bs > 0 ? Mathf.Clamp(Mathf.NextPowerOfTwo(bs), 16, 4096) : count < 1500000 ? 128 : count < 5000000 ? 256 : 1024;
            while ((count + block - 1) / block > 65535) block *= 2; // one dispatch row per block: stay inside the dispatch limit
            return block;
        }
        static ComputeShader s_shader;
        static bool s_looked;

        GraphicsBuffer _keysA, _valsA, _keysB, _valsB, _blockHist, _digitTotals, _groupSums, _sortArgs;
        const int ScanGroup = 64; // blocks per group of the two-level scan (SCAN_GROUP in the shader)
        int _capacity;
        int _kKeys, _kHistogram, _kHistClear, _kTileHist = -1, _kTileScatter = -1, _kTileSplit = -1, _kSortArgs = -1, _kScan, _kScanGroups2, _kPrefix, _kScatter, _kBitonic, _kWrite;

        /// <summary>True when this device can run the GPU sorts.</summary>
        public static bool Supported
        {
            get
            {
                if (!SystemInfo.supportsComputeShaders) return false;
                if (!SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.RFloat)) return false;
                return Shader != null;
            }
        }

        static ComputeShader Shader
        {
            get
            {
                if (!s_looked) { s_looked = true; s_shader = Resources.Load<ComputeShader>("MoholoSplatSort"); }
                return s_shader;
            }
        }

        public static RenderTexture CreateOrderTexture(int width, int height)
        {
            var rt = new RenderTexture(width, height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                enableRandomWrite = true, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false,
                name = "Splat Order (GPU)", hideFlags = HideFlags.HideAndDontSave,
            };
            rt.Create();
            return rt;
        }

        void Ensure(int padded, int blocks)
        {
            if (_keysA != null && _capacity >= padded && _blockHist.count >= blocks * 256) return;
            Dispose();
            _capacity = padded;
            _keysA = new GraphicsBuffer(GraphicsBuffer.Target.Structured, padded, 4);
            _valsA = new GraphicsBuffer(GraphicsBuffer.Target.Structured, padded, 4);
            _keysB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, padded, 4);
            _valsB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, padded, 4);
            _blockHist = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Math.Max(256, blocks * 256), 4);
            _digitTotals = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 256, 4);
            _groupSums = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Math.Max(1, (blocks + ScanGroup - 1) / ScanGroup) * 256, 4);
            ComputeShader cs = Shader;
            _kKeys = cs.FindKernel("Keys"); _kHistogram = cs.FindKernel("Histogram"); _kHistClear = cs.FindKernel("HistogramClear"); _kScan = cs.FindKernel("Scan"); _kScanGroups2 = cs.FindKernel("ScanBlockGroups"); _kPrefix = cs.FindKernel("DigitPrefix");
            _kScatter = cs.FindKernel("Scatter"); _kBitonic = cs.FindKernel("Bitonic"); _kWrite = cs.FindKernel("WriteOrder");
        }

        /// <summary>Sorts the keys already in the first buffer pair; returns the buffer that holds the ordered indices.</summary>
        GraphicsBuffer _bins, _binGroups;
        int _kCountClear = -1, _kCount, _kScanLocal, _kScanGroups, _kCountScatter;

        /// <summary>0 = radix, 1 = bitonic, 2 = counting.</summary>
        public int Algorithm;

        GraphicsBuffer CountingSort(ComputeShader cs, int count)
        {
            if (_bins == null)
            {
                _bins = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 65536, 4);
                _binGroups = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 256, 4);
                _kCountClear = cs.FindKernel("CountClear"); _kCount = cs.FindKernel("Count"); _kScanLocal = cs.FindKernel("ScanLocal");
                _kScanGroups = cs.FindKernel("ScanGroups"); _kCountScatter = cs.FindKernel("CountScatter");
            }
            cs.SetBuffer(_kCountClear, SplatShaderIds._Bins, _bins); cs.Dispatch(_kCountClear, 256, 1, 1);
            cs.SetBuffer(_kCount, SplatShaderIds._Bins, _bins); cs.SetBuffer(_kCount, SplatShaderIds._KeysA, _keysA); cs.Dispatch(_kCount, (count + 255) / 256, 1, 1);
            cs.SetBuffer(_kScanLocal, SplatShaderIds._Bins, _bins); cs.SetBuffer(_kScanLocal, SplatShaderIds._BinGroups, _binGroups); cs.Dispatch(_kScanLocal, 1, 1, 1);
            cs.SetBuffer(_kScanGroups, SplatShaderIds._BinGroups, _binGroups); cs.Dispatch(_kScanGroups, 1, 1, 1);
            cs.SetBuffer(_kCountScatter, SplatShaderIds._Bins, _bins); cs.SetBuffer(_kCountScatter, SplatShaderIds._BinGroups, _binGroups);
            cs.SetBuffer(_kCountScatter, SplatShaderIds._KeysA, _keysA); cs.SetBuffer(_kCountScatter, SplatShaderIds._ValsA, _valsA);
            cs.SetBuffer(_kCountScatter, SplatShaderIds._KeysB, _keysB); cs.SetBuffer(_kCountScatter, SplatShaderIds._ValsB, _valsB);
            cs.Dispatch(_kCountScatter, (count + 255) / 256, 1, 1);
            return _valsB;
        }

        // clustered: the tiled passes take their counts from the GPU (first pass over the listed key slots, dropping culled
        // keys; second pass over the kept ones), see _SortCount in the shader
        GraphicsBuffer SortKeys(ComputeShader cs, int count, int padded, int blocks, bool bitonic, bool clustered = false)
        {
            // the bitonic and counting kernels dispatch one row of workgroups: past 65535 x 256 keys only the radix passes can run
            bool oneRow = ((long)padded + 255) / 256 <= 65535;
            if (Algorithm == 2 && oneRow) return CountingSort(cs, count);
            if (!oneRow) bitonic = false;
            EnsureListInfo(); // the radix passes may read their counts from it (cluster mode); it must be bound either way
            foreach (int kk in new[] { _kScan, _kScanGroups2 }) cs.SetBuffer(kk, SplatShaderIds._SortCount, _listInfo);
            cs.SetBuffer(_kPrefix, SplatShaderIds._SortCountOut, _listInfo);
            GraphicsBuffer keys = _keysA, vals = _valsA, keys2 = _keysB, vals2 = _valsB;
            if (bitonic)
            {
                cs.SetBuffer(_kBitonic, SplatShaderIds._KeysA, keys); cs.SetBuffer(_kBitonic, SplatShaderIds._ValsA, vals);
                for (int k = 2; k <= padded; k <<= 1)
                    for (int j = k >> 1; j > 0; j >>= 1)
                    {
                        cs.SetInt(SplatShaderIds._StageSize, k); cs.SetInt(SplatShaderIds._StepSize, j);
                        cs.Dispatch(_kBitonic, (padded + 255) / 256, 1, 1);
                    }
            }
            else
            {
                for (int pass = 0; pass < 2; pass++)
                for (int rep = 0; rep <= RepeatSort; rep++)
                {
                    cs.SetInt(SplatShaderIds._Shift, pass * 8);
                    cs.SetInt(SplatShaderIds._CountFromBuffer, clustered ? pass + 1 : 0);
                    bool tiled = UseTiled;
                    if (tiled && _kTileHist < 0) { _kTileHist = cs.FindKernel("TileHistogram"); _kTileScatter = cs.FindKernel("TileScatter"); _kTileSplit = cs.FindKernel("TileScatterSplit"); }
                    int gx = Math.Min(blocks, 65535), gy = (blocks + 65534) / 65535;
                    // cluster mode: every dispatch of this pass is sized on the GPU for this pass's count
                    bool indirect = clustered && tiled;
                    if (indirect)
                    {
                        if (_kSortArgs < 0) _kSortArgs = cs.FindKernel("SortArgs");
                        if (_sortArgs == null) { _sortArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured, 6, 4); _sortArgs.SetData(new uint[] { 1, 1, 1, 1, 1, 1 }); }
                        cs.SetBuffer(_kSortArgs, SplatShaderIds._SortCount, _listInfo); cs.SetBuffer(_kSortArgs, SplatShaderIds._SortArgsOut, _sortArgs);
                        cs.Dispatch(_kSortArgs, 1, 1, 1);
                    }
                    if (tiled)
                    {
                        cs.SetBuffer(_kTileHist, SplatShaderIds._KeysA, keys); cs.SetBuffer(_kTileHist, SplatShaderIds._BlockHist, _blockHist); cs.SetBuffer(_kTileHist, SplatShaderIds._SortCount, _listInfo);
                        if (indirect) cs.DispatchIndirect(_kTileHist, _sortArgs, 0); else cs.Dispatch(_kTileHist, gx, gy, 1);
                    }
                    else
                    {
                        cs.SetBuffer(_kHistClear, SplatShaderIds._BlockHist, _blockHist);
                        cs.Dispatch(_kHistClear, 1, blocks, 1);
                        cs.SetBuffer(_kHistogram, SplatShaderIds._KeysA, keys); cs.SetBuffer(_kHistogram, SplatShaderIds._BlockHist, _blockHist);
                        cs.Dispatch(_kHistogram, (blocks + 63) / 64, 1, 1);
                    }
                    int groups = (blocks + ScanGroup - 1) / ScanGroup;
                    cs.SetInt(SplatShaderIds._NumGroups, groups);
                    cs.SetBuffer(_kScan, SplatShaderIds._BlockHist, _blockHist); cs.SetBuffer(_kScan, SplatShaderIds._GroupSums, _groupSums);
                    if (indirect) cs.DispatchIndirect(_kScan, _sortArgs, 12); else cs.Dispatch(_kScan, 1, groups, 1);
                    cs.SetBuffer(_kScanGroups2, SplatShaderIds._GroupSums, _groupSums); cs.SetBuffer(_kScanGroups2, SplatShaderIds._DigitTotals, _digitTotals);
                    cs.Dispatch(_kScanGroups2, 1, 1, 1);
                    cs.SetBuffer(_kPrefix, SplatShaderIds._DigitTotals, _digitTotals);
                    cs.Dispatch(_kPrefix, 1, 1, 1);
                    int ks = tiled ? ((LocalSplit ?? Split) ? _kTileSplit : _kTileScatter) : _kScatter;
                    cs.SetBuffer(ks, SplatShaderIds._KeysA, keys); cs.SetBuffer(ks, SplatShaderIds._ValsA, vals);
                    cs.SetBuffer(ks, SplatShaderIds._KeysB, keys2); cs.SetBuffer(ks, SplatShaderIds._ValsB, vals2);
                    cs.SetBuffer(ks, SplatShaderIds._BlockHist, _blockHist); cs.SetBuffer(ks, SplatShaderIds._DigitTotals, _digitTotals); cs.SetBuffer(ks, SplatShaderIds._GroupSums, _groupSums);
                    if (tiled) { cs.SetBuffer(ks, SplatShaderIds._SortCount, _listInfo); cs.SetBuffer(ks, SplatShaderIds._SortClusterList, _clusterList != null ? _clusterList : _listInfo); }
                    if (indirect) cs.DispatchIndirect(ks, _sortArgs, 0); else if (tiled) cs.Dispatch(ks, gx, gy, 1); else cs.Dispatch(ks, (blocks + 63) / 64, 1, 1);
                    if (rep < RepeatSort) continue; // the same pass again over the same input
                    GraphicsBuffer t = keys; keys = keys2; keys2 = t; t = vals; vals = vals2; vals2 = t;
                }
                cs.SetInt(SplatShaderIds._CountFromBuffer, 0);
            }
            return vals;
        }

        /// <summary>
        /// Sorts and writes the order. <paramref name="depthFar"/> / <paramref name="depthNear"/> bound
        /// dot(position, axis.xyz) + axis.w over the data (a conservative bound is fine).
        /// </summary>
        public void Sort(Texture positions, int count, int dataWidth, Vector4 axis, float depthNear, float depthFar, RenderTexture order, bool bitonic)
        {
            ComputeShader cs = Shader;
            if (cs == null || count <= 0) return;
            int padded = count;
            if (bitonic) { padded = 1; while (padded < count) padded <<= 1; }
            int block = BlockFor(count), blocks = (count + block - 1) / block;
            Ensure(padded, blocks);
            cs.SetInt(SplatShaderIds._Block, block);

            cs.SetInt(SplatShaderIds._Count, count); cs.SetInt(SplatShaderIds._Padded, padded); cs.SetInt(SplatShaderIds._DataWidth, dataWidth); cs.SetInt(SplatShaderIds._NumBlocks, blocks);
            cs.SetVector(SplatShaderIds._Axis, axis);
            SetDepthKeys(cs, DepthSorter.DepthKeys.For(depthNear, depthFar, 65536));

            cs.SetTexture(_kKeys, SplatShaderIds._Positions, positions);
            cs.SetBuffer(_kKeys, SplatShaderIds._KeysA, _keysA); cs.SetBuffer(_kKeys, SplatShaderIds._ValsA, _valsA);
            cs.Dispatch(_kKeys, (padded + 255) / 256, 1, 1);

            GraphicsBuffer vals = SortKeys(cs, count, padded, blocks, bitonic);
            cs.SetBuffer(_kWrite, SplatShaderIds._ValsA, vals);
            cs.SetTexture(_kWrite, SplatShaderIds._OrderOut, order);
            cs.Dispatch(_kWrite, (order.width + 7) / 8, (order.height + 7) / 8, 1);
        }

        // ---- view pass: project + cull + colour + keys in one kernel, then sort, then an indirect draw ----
        static ComputeShader s_view; static bool s_viewLooked;
        GraphicsBuffer _viewBuffer, _visible, _drawArgs;
        // The view records in up to MaxViewParts buffers when one buffer would exceed the device's limit (SplatGpuLimits):
        // part k holds records [k << _viewPartBits, (k + 1) << _viewPartBits); _viewBuffer is part 0. Unused parts are bound
        // to a one-record buffer.
        readonly GraphicsBuffer[] _viewParts = new GraphicsBuffer[MaxViewParts];
        GraphicsBuffer _viewDummy;
        int _viewPartCount = 1, _viewPartBits = 31;
        long _viewRecords;
        LocalKeyword _kwParts;
        /// <summary>Most buffers the view records may be split into (the draw and the view pass bind this many).</summary>
        public const int MaxViewParts = 4;
        /// <summary>Bytes per view record (ViewSplat in MoholoSplatView.compute).</summary>
        public const int ViewStride = 32;

        /// <summary>Records per part when the records are split: the largest power of two whose part fits one buffer.</summary>
        static long RecordsPerPart
        {
            get
            {
                long most = SplatGpuLimits.MaxElements(ViewStride), p = 1;
                while (p * 2 <= most && p < (1L << 30)) p *= 2;
                return p;
            }
        }

        public static long MaxViewRecords()
        {
            long one = SplatGpuLimits.MaxElements(ViewStride);
            return Math.Max(one, RecordsPerPart * MaxViewParts);
        }

        /// <summary>Most gaussians the view pass can project, sort and draw here for <paramref name="eyes"/> eyes (the records and the sort's key buffers must fit).</summary>
        public static int MaxViewPassGaussians(int eyes)
        {
            long n = MaxViewRecords() / Math.Max(1, eyes);
            // key and value slots: in cluster mode up to a full cluster per listed cluster (a few hundred more than the count)
            n = Math.Min(n, SplatGpuLimits.MaxElements(4) - 2 * SplatClusters.Size * 4);
            return (int)Math.Max(0, Math.Min(int.MaxValue, n));
        }

        /// <summary>True when the view records are split over several buffers (the draw then needs <see cref="BindView"/>).</summary>
        public bool ViewSplit { get { return _viewPartCount > 1; } }

        void AllocateView(long records)
        {
            ReleaseView();
            _viewRecords = records;
            if (SplatGpuLimits.BufferFits(records, ViewStride))
            {
                _viewPartCount = 1; _viewPartBits = 31;
                _viewBuffer = _viewParts[0] = new GraphicsBuffer(GraphicsBuffer.Target.Structured, (int)Math.Max(1, records), ViewStride);
            }
            else
            {
                long per = RecordsPerPart;
                int parts = (int)((records + per - 1) / per);
                if (parts > MaxViewParts) throw new ArgumentException("the view records (" + records + ") exceed " + MaxViewParts + " buffers of the device's largest size");
                int bits = 0; while ((1L << bits) < per) bits++;
                _viewPartCount = parts; _viewPartBits = bits;
                for (int k = 0; k < parts; k++) _viewParts[k] = new GraphicsBuffer(GraphicsBuffer.Target.Structured, (int)Math.Min(per, records - k * per), ViewStride);
                _viewBuffer = _viewParts[0];
                if (_viewDummy == null) _viewDummy = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, ViewStride);
            }
        }

        void ReleaseView()
        {
            for (int k = 0; k < MaxViewParts; k++) { if (_viewParts[k] != null) _viewParts[k].Dispose(); _viewParts[k] = null; }
            _viewBuffer = null; _viewRecords = 0; _viewPartCount = 1; _viewPartBits = 31;
        }

        // the view records of a view-pass kernel
        void BindViewParts(ComputeShader vs, int kernel)
        {
            vs.SetBuffer(kernel, SplatShaderIds._View, _viewBuffer);
            if (_viewPartCount <= 1) return;
            vs.SetBuffer(kernel, SplatShaderIds._ViewPart1, _viewParts[1] ?? _viewDummy);
            vs.SetBuffer(kernel, SplatShaderIds._ViewPart2, _viewParts[2] ?? _viewDummy);
            vs.SetBuffer(kernel, SplatShaderIds._ViewPart3, _viewParts[3] ?? _viewDummy);
        }

        /// <summary>Binds the view records for the draw (one buffer, or the parts with their keyword).</summary>
        public void BindView(MaterialPropertyBlock props, Material material)
        {
            props.SetBuffer(SplatShaderIds._View, _viewBuffer);
            bool split = _viewPartCount > 1;
            if (split)
            {
                props.SetBuffer(SplatShaderIds._ViewPart1, _viewParts[1] ?? _viewDummy);
                props.SetBuffer(SplatShaderIds._ViewPart2, _viewParts[2] ?? _viewDummy);
                props.SetBuffer(SplatShaderIds._ViewPart3, _viewParts[3] ?? _viewDummy);
                props.SetInteger(SplatShaderIds._ViewPartBits, _viewPartBits);
                material.EnableKeyword("MOHOLO_VIEW_PARTS");
            }
            else material.DisableKeyword("MOHOLO_VIEW_PARTS");
        }
        int _vkProject = -1, _vkFinish, _vkFinishClusters, _vkClusters, _vkPad, _vkCull, _vkList, _vkListWrite, _vkListArgs;
        // cluster mode: bounds (uploaded once per data version), flags, the list of the last sorted frame (frames that keep
        // the order project the same gaussians), its group ends and slot count, the indirect dispatch arguments
        GraphicsBuffer _clusterBounds, _clusterStart, _clusterFlags, _clusterList, _keptBits, _listGroups, _listInfo, _listArgs;
        SplatClusters _boundsOf; int _boundsVersion = -1;
        bool _hasList;

        /// <summary>True when cluster culling can run here: the tiled radix sort reads its count from the GPU.</summary>
        public bool ClusterModeAvailable { get { return Algorithm == 0 && UseTiled; } }
        LocalKeyword _kwSh1, _kwSh2, _kwSh3;

        static ComputeShader ViewShader
        {
            get { if (!s_viewLooked) { s_viewLooked = true; s_view = Resources.Load<ComputeShader>("MoholoSplatView"); } return s_view; }
        }

        /// <summary>
        /// Forces the answer of <see cref="ViewPassSupported"/> on devices that have compute shaders (null = decide by graphics API).
        /// For tests on APIs outside the list, for example desktop OpenGL 4.5, where structured buffers do work in the vertex stage.
        /// </summary>
        public static bool? ViewPassOverride;

        /// <summary>True when the device can run the view pass: compute shaders, and structured buffers readable in the vertex stage.</summary>
        public static bool ViewPassSupported
        {
            get
            {
                if (!Supported || ViewShader == null) return false;
                if (ViewPassOverride.HasValue) return ViewPassOverride.Value;
                return SplatDeviceInfo.Defaults.ViewPassApi; // the API list lives in SplatPlatformDefaults
            }
        }

        public GraphicsBuffer ViewBuffer { get { return _viewBuffer; } }
        public GraphicsBuffer DrawArgs { get { return _drawArgs; } }
        public GraphicsBuffer OrderBuffer { get; private set; }

        static void SetDepthKeys(ComputeShader shader, DepthSorter.DepthKeys k)
        {
            shader.SetInt(SplatShaderIds._KeyNearBits, unchecked((int)k.NearBits)); shader.SetFloat(SplatShaderIds._KeyScale, k.Scale); shader.SetInt(SplatShaderIds._KeyTop, unchecked((int)k.Top));
        }

        public struct ViewInputs
        {
            // A new animation frame can overwrite the same textures with the same dimensions.
            public int DataVersion;
            public Texture Positions, Scales, Rotations, Colors, Sh;
            /// <summary>The SH data in pages (Sh is page 0) and the rows of every page but the last; null or one page = Sh alone.</summary>
            public Texture[] ShPages;
            public int ShPageRows;
            public int Count, DataWidth;
            public Matrix4x4 SplatToWorld, View, Proj;
            public Vector4 CamInData, Layout, Params, Screen, Axis, Cull;
            /// <summary>Load-in effect (see UniversalGaussianRenderer.RevealSphere / RevealShape); zero = off.</summary>
            public Vector4 Reveal, RevealB;
            /// <summary>The masks acting on the renderer (null = none) and their version (the order of a sorted frame depends on them).</summary>
            public SplatMaskSet Masks;
            public int MasksVersion;
            public float DepthNear, DepthFar;
            /// <summary>False = keep the order of the previous call (the view records are still refreshed).</summary>
            public bool Sort;
            /// <summary>Which eye's records to write (0 or 1) and how many eyes the buffer holds. Only eye 0 produces sort keys.</summary>
            public int Eye, Eyes;
            /// <summary>True when the order always comes from elsewhere (CPU sort): no sort buffers are needed.</summary>
            public bool NeverSort;
            /// <summary>Gaussians per SH degree group (packed order: degree 0, 1, 2, 3) and each group's first SH texel.</summary>
            public int G0, G1, G2, G3, B0, B1, B2, B3;
            /// <summary>Highest SH degree to evaluate (a group of a higher degree is evaluated at this one).</summary>
            public int MaxShDegree;
            /// <summary>True = this call fills the records of both eyes (Eyes must be 2); View/Proj/CamInData are the first eye's, the B fields the second eye's.</summary>
            public bool BothEyes;
            /// <summary>The second eye's world-to-view and projection matrices and its position in the data's space (with <see cref="BothEyes"/>).</summary>
            public Matrix4x4 ViewB, ProjB;
            public Vector4 CamInDataB;
            /// <summary>
            /// Cluster mode: only the gaussians of clusters (<see cref="Clusters"/>) that may be seen are projected, sorted
            /// and drawn; the clusters are tested on the GPU on sorted frames (eyes <see cref="CullA"/>, <see cref="CullB"/>
            /// from <see cref="SplatClusterCuller.Pack"/>); frames that keep the order reuse the list of the last sort.
            /// Not with NeverSort or a sort other than the tiled radix (bitonic = false).
            /// </summary>
            public SplatClusters Clusters;
            public int ClustersVersion, CullEyes;
            /// <summary>The draw spends one triangle per gaussian instead of a quad (see <see cref="TriangleSplats"/>).</summary>
            public bool Triangles;
            public Vector4[] CullA, CullB;
        }

        static readonly int[] s_texelsForDegree = { 0, 3, 6, 12 };
        static int[] s_shPageIds;

        /// <summary>One thread per item in workgroups of 256; past 65535 workgroups the dispatch gets more rows (_RowThreads = threads per row).</summary>
        static void DispatchRows(ComputeShader cs, int kernel, int items)
        {
            int groups = (items + 255) / 256, gx = Math.Min(groups, 65535), gy = (groups + gx - 1) / gx;
            cs.SetInt(SplatShaderIds._RowThreads, gx * 256);
            cs.Dispatch(kernel, gx, gy, 1);
        }

        // the gaussians' textures for a view-pass kernel
        static void BindSplatData(ComputeShader vs, int kernel, ref ViewInputs v)
        {
            vs.SetTexture(kernel, SplatShaderIds._SplatPositions, v.Positions); vs.SetTexture(kernel, SplatShaderIds._SplatScales, v.Scales);
            vs.SetTexture(kernel, SplatShaderIds._SplatRotations, v.Rotations); vs.SetTexture(kernel, SplatShaderIds._SplatColors, v.Colors);
            vs.SetTexture(kernel, SplatShaderIds._SplatSh, v.Sh != null ? v.Sh : v.Colors);
            // further SH pages: every slot is bound (to the first page when there are fewer pages)
            int pages = v.ShPages != null && v.Sh != null ? v.ShPages.Length : 0;
            if (s_shPageIds == null)
            {
                var ids = new int[UniversalGaussianRenderer.MaxShPages];
                for (int k = 1; k < ids.Length; k++) ids[k] = UnityEngine.Shader.PropertyToID("_SplatSh" + k);
                s_shPageIds = ids;
            }
            for (int k = 1; k < UniversalGaussianRenderer.MaxShPages; k++)
                vs.SetTexture(kernel, s_shPageIds[k], k < pages ? v.ShPages[k] : (v.Sh != null ? v.Sh : v.Colors));
            vs.SetInt(SplatShaderIds._ShPageRows, pages > 1 ? v.ShPageRows : -1); // -1 = all of it in one page
        }

        /// <summary>Runs the view pass and the sort; afterwards ViewBuffer, OrderBuffer and DrawArgs describe this frame for this camera.</summary>
        public void ProjectAndSort(ref ViewInputs v, bool bitonic)
        {
            ComputeShader cs = Shader, vs = ViewShader;
            int count = v.Count, padded = count;
            if (bitonic && ((long)count + 255) / 256 > 65535) bitonic = false; // too large for the bitonic network's one-row dispatch: radix
            if (bitonic) { padded = 1; while (padded < count) padded <<= 1; }
            int block = BlockFor(count), blocks = (count + block - 1) / block;
            bool clustered = v.Clusters != null && !v.NeverSort && !bitonic && ClusterModeAvailable;
            if (v.NeverSort) { v.Sort = false; Ensure(1, 1); } // the kernel still needs its key buffers bound
            else if (clustered)
            {
                // key slots: up to one full cluster per listed cluster (the last cluster of a degree group may be shorter)
                int most = Math.Max(count, v.Clusters.Count * SplatClusters.Size);
                Ensure(most, (most + Tile - 1) / Tile);
            }
            else Ensure(padded, blocks);
            int eyes = Math.Max(1, v.Eyes);
            if (v.Eye > 0) v.Sort = false; // the second eye shares the first eye's order
            if (_viewBuffer == null || _viewRecords < (long)count * eyes)
            {
                if (_viewBuffer != null) { ReleaseView(); _visible.Dispose(); _drawArgs.Dispose(); _visible = _drawArgs = null; }
                _lastValid = false;
                AllocateView((long)count * eyes);
                _visible = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 4, 4);
                _visible.SetData(new uint[] { 0, 0, 0, 0 });
                // written by a compute kernel as plain words, read by the draw as indirect arguments
                _drawArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured, 5, 4);
                _drawArgs.SetData(new uint[] { 0, 1, 0, 0, 0 });
            }
            // a frame that keeps the order and sees exactly what the last call saw (a still camera on still data) already
            // has its records: nothing to compute
            if (!v.Sort && _lastValid && SameView(ref _last, ref v)) return;
            _lastValid = false;
            if (_vkProject < 0)
            {
                _vkProject = vs.FindKernel("Project"); _vkFinish = vs.FindKernel("Finish"); _vkClusters = vs.FindKernel("ProjectClusters"); _vkPad = vs.FindKernel("PadKeys");
                _vkCull = vs.FindKernel("CullClusters"); _vkList = vs.FindKernel("ListScan"); _vkListWrite = vs.FindKernel("ListWrite"); _vkListArgs = vs.FindKernel("ListArgs"); _vkFinishClusters = vs.FindKernel("FinishClusters");
                _kwSh1 = new LocalKeyword(vs, "MOHOLO_SH1"); _kwSh2 = new LocalKeyword(vs, "MOHOLO_SH2"); _kwSh3 = new LocalKeyword(vs, "MOHOLO_SH3");
                _kwParts = new LocalKeyword(vs, "MOHOLO_VIEW_PARTS");
            }
            vs.SetKeyword(_kwParts, _viewPartCount > 1);
            if (_viewPartCount > 1) vs.SetInt(SplatShaderIds._ViewPartBits, _viewPartBits);

            vs.SetInt(SplatShaderIds._Count, count); vs.SetInt(SplatShaderIds._WriteKeys, v.Sort ? 1 : 0); vs.SetInt(SplatShaderIds._ViewOffset, v.Eye * count); vs.SetInt(SplatShaderIds._KeepKeys, eyes > 1 ? 1 : 0);
            vs.SetMatrix(SplatShaderIds._SplatToWorld, v.SplatToWorld); vs.SetMatrix(SplatShaderIds._View3, v.View); vs.SetMatrix(SplatShaderIds._Proj, v.Proj);
            vs.SetVector(SplatShaderIds._CamInData, v.CamInData); vs.SetVector(SplatShaderIds._Layout, v.Layout); vs.SetVector(SplatShaderIds._Params, v.Params);
            vs.SetVector(SplatShaderIds._Screen, v.Screen); vs.SetVector(SplatShaderIds._Axis, v.Axis); vs.SetVector(SplatShaderIds._Cull, v.Cull);
            vs.SetVector(SplatShaderIds._Reveal, v.Reveal); vs.SetVector(SplatShaderIds._RevealB, v.RevealB);
            if (v.Masks != null) v.Masks.Apply(vs); else SplatMaskSet.Clear(vs);
            // real keys stay below the largest 16-bit value, which is reserved for culled gaussians
            DepthSorter.DepthKeys depthKeys = DepthSorter.DepthKeys.For(v.DepthNear, v.DepthFar, 65535);
            SetDepthKeys(vs, depthKeys);
            bool both = v.BothEyes && eyes == 2;
            vs.SetInt(SplatShaderIds._Eyes, both ? 2 : 1);
            if (both) { vs.SetMatrix(SplatShaderIds._View3B, v.ViewB); vs.SetMatrix(SplatShaderIds._ProjB, v.ProjB); vs.SetVector(SplatShaderIds._CamInDataB, v.CamInDataB); }
            // the records of this call serve a later identical frame, unless this is a fresh mono sort outside cluster mode: that
            // writes only the records of kept gaussians (its draw reads only those), while a frame keeping the order draws every slot
            _last = v; _lastValid = clustered || !v.Sort || eyes > 1;
            if (clustered) { ProjectClusters(ref v, bitonic); return; }
            _hasList = false;
            BindSplatData(vs, _vkProject, ref v);
            BindViewParts(vs, _vkProject); vs.SetBuffer(_vkProject, SplatShaderIds._KeysA, _keysA); vs.SetBuffer(_vkProject, SplatShaderIds._ValsA, _valsA);
            vs.SetBuffer(_vkProject, SplatShaderIds._Visible, _visible);
            // one dispatch per SH degree group, each with the kernel of exactly that degree: a gaussian never pays for bands it does not have
            int first = 0;
            for (int d = 0; d < 4; d++)
            {
                int n = d == 0 ? v.G0 : d == 1 ? v.G1 : d == 2 ? v.G2 : v.G3;
                if (n <= 0) continue;
                int eval = Math.Min(d, v.MaxShDegree);
                vs.SetKeyword(_kwSh1, eval == 1); vs.SetKeyword(_kwSh2, eval == 2); vs.SetKeyword(_kwSh3, eval == 3);
                vs.SetInt(SplatShaderIds._First, first); vs.SetInt(SplatShaderIds._End, first + n);
                vs.SetInt(SplatShaderIds._ShBase, d == 0 ? v.B0 : d == 1 ? v.B1 : d == 2 ? v.B2 : v.B3);
                Vector4 layout = v.Layout; layout.w = s_texelsForDegree[d]; vs.SetVector(SplatShaderIds._Layout, layout);
                for (int rep = 0; rep <= RepeatProject; rep++) DispatchRows(vs, _vkProject, n);
                first += n;
            }
            if (v.Sort && padded > count)
            {
                // slots after the last gaussian (the bitonic sort works on a power of two): mark them culled
                vs.SetKeyword(_kwSh1, false); vs.SetKeyword(_kwSh2, false); vs.SetKeyword(_kwSh3, false);
                vs.SetInt(SplatShaderIds._First, count); vs.SetInt(SplatShaderIds._End, padded); vs.SetInt(SplatShaderIds._ShBase, 0);
                DispatchRows(vs, _vkProject, padded - count);
            }
            if (!v.Sort) return; // the previous order stays; the caller draws every slot and culled gaussians collapse
            vs.SetInt(SplatShaderIds._VertsPerSplat, v.Triangles ? 3 : 6);
            vs.SetBuffer(_vkFinish, SplatShaderIds._Visible, _visible); vs.SetBuffer(_vkFinish, SplatShaderIds._DrawArgs, _drawArgs);
            vs.Dispatch(_vkFinish, 1, 1, 1);
            if (ReadCounts)
                AsyncGPUReadback.Request(_visible, r => { if (!r.hasError) { LastListedSlots = -1; LastKept = (int)r.GetData<uint>()[1]; } });

            cs.SetInt(SplatShaderIds._Count, count); cs.SetInt(SplatShaderIds._Padded, padded); cs.SetInt(SplatShaderIds._NumBlocks, blocks); cs.SetInt(SplatShaderIds._Block, block);
            OrderBuffer = SortKeys(cs, count, padded, blocks, bitonic);
        }

        ViewInputs _last; bool _lastValid;

        // exact comparison (the == operators of vectors and matrices allow a small difference)
        static bool SameView(ref ViewInputs a, ref ViewInputs b)
        {
            return a.DataVersion == b.DataVersion &&
                   ReferenceEquals(a.ShPages, b.ShPages) && a.ShPageRows == b.ShPageRows && a.Positions == b.Positions && a.Scales == b.Scales && a.Rotations == b.Rotations && a.Colors == b.Colors && a.Sh == b.Sh &&
                   a.Count == b.Count && a.DataWidth == b.DataWidth && a.SplatToWorld.Equals(b.SplatToWorld) && a.View.Equals(b.View) && a.Proj.Equals(b.Proj) &&
                   a.CamInData.Equals(b.CamInData) && a.Layout.Equals(b.Layout) && a.Params.Equals(b.Params) && a.Screen.Equals(b.Screen) && a.Axis.Equals(b.Axis) &&
                   a.Cull.Equals(b.Cull) && a.Reveal.Equals(b.Reveal) && a.RevealB.Equals(b.RevealB) && ReferenceEquals(a.Masks, b.Masks) && a.MasksVersion == b.MasksVersion && a.DepthNear == b.DepthNear && a.DepthFar == b.DepthFar &&
                   a.Eye == b.Eye && a.Eyes == b.Eyes && a.NeverSort == b.NeverSort && a.MaxShDegree == b.MaxShDegree && a.BothEyes == b.BothEyes &&
                   a.ViewB.Equals(b.ViewB) && a.ProjB.Equals(b.ProjB) && a.CamInDataB.Equals(b.CamInDataB) && ReferenceEquals(a.Clusters, b.Clusters) &&
                   a.ClustersVersion == b.ClustersVersion && a.Triangles == b.Triangles && a.G0 == b.G0 && a.G1 == b.G1 && a.G2 == b.G2 && a.G3 == b.G3 &&
                   a.B0 == b.B0 && a.B1 == b.B1 && a.B2 == b.B2 && a.B3 == b.B3;
        }

        /// <summary>True when cluster mode has a list from an earlier sort that a frame keeping the order can reuse.</summary>
        public bool HasClusterList { get { return _hasList; } }

        void EnsureListInfo()
        {
            if (_listInfo != null) return;
            _listInfo = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 8, 4);
            _listInfo.SetData(new uint[8]);
            _listArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured, 12, 4);
            _listArgs.SetData(new uint[12]);
        }

        void UploadClusters(SplatClusters c, int version)
        {
            if (ReferenceEquals(_boundsOf, c) && _boundsVersion == version && _clusterBounds != null) return;
            if (_clusterBounds == null || _clusterStart.count < c.Count)
            {
                if (_clusterBounds != null) { _clusterBounds.Dispose(); _clusterStart.Dispose(); _clusterFlags.Dispose(); _clusterList.Dispose(); _keptBits.Dispose(); _listGroups.Dispose(); }
                int cap = Math.Max(1, c.Count);
                _listGroups = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 2 * ((cap + 255) / 256), 4);
                _keptBits = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cap * 8, 4);
                _clusterBounds = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cap * 2, 16);
                _clusterStart = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cap, 4);
                _clusterFlags = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cap, 4);
                _clusterList = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cap, 4);
            }
            var b = new float[c.Count * 8];
            for (int q = 0; q < c.Count; q++)
            {
                int o = q * SplatClusters.Stride;
                for (int k = 0; k < 7; k++) b[q * 8 + k] = c.Bounds[o + k];
            }
            if (c.Count > 0) { _clusterBounds.SetData(b); _clusterStart.SetData(c.Start, 0, 0, c.Count); }
            _boundsOf = c; _boundsVersion = version; _hasList = false;
        }

        // cluster mode of ProjectAndSort: the uniforms are set; on a sorted frame cull and list the clusters, then project
        // the listed ones and sort their key slots (the count stays on the GPU)
        void ProjectClusters(ref ViewInputs v, bool bitonic)
        {
            ComputeShader cs = Shader, vs = ViewShader;
            SplatClusters c = v.Clusters;
            EnsureListInfo();
            UploadClusters(c, v.ClustersVersion);
            if (!v.Sort && !_hasList) return; // the caller sorts first
            if (v.Sort)
            {
                vs.SetInt(SplatShaderIds._ClusterCount, c.Count);
                vs.SetVectorArray(SplatShaderIds._CullA, v.CullA); vs.SetVectorArray(SplatShaderIds._CullB, v.CullEyes > 1 ? v.CullB : v.CullA);
                vs.SetInt(SplatShaderIds._CullEyes, v.CullEyes);
                int[] ge = c.GroupEnd;
                vs.SetVector(SplatShaderIds._ClusterGroupEnd, new Vector4(ge[0], ge[1], ge[2], ge[3]));
                // test and scan per workgroup of 256 clusters, scan the workgroups, write the list, the indirect arguments
                int groups = (c.Count + 255) / 256;
                vs.SetBuffer(_vkCull, SplatShaderIds._ClusterBounds, _clusterBounds); vs.SetBuffer(_vkCull, SplatShaderIds._ClusterFlags, _clusterFlags); vs.SetBuffer(_vkCull, SplatShaderIds._ListGroups, _listGroups);
                vs.Dispatch(_vkCull, groups, 1, 1);
                vs.SetBuffer(_vkList, SplatShaderIds._ListGroups, _listGroups); vs.SetBuffer(_vkList, SplatShaderIds._ClusterFlags, _clusterFlags); vs.SetBuffer(_vkList, SplatShaderIds._ListInfo, _listInfo);
                vs.Dispatch(_vkList, 1, 1, 1);
                vs.SetBuffer(_vkListWrite, SplatShaderIds._ListGroups, _listGroups); vs.SetBuffer(_vkListWrite, SplatShaderIds._ClusterFlags, _clusterFlags);
                vs.SetBuffer(_vkListWrite, SplatShaderIds._ClusterStart, _clusterStart); vs.SetBuffer(_vkListWrite, SplatShaderIds._ClusterListOut, _clusterList);
                vs.Dispatch(_vkListWrite, groups, 1, 1);
                vs.SetBuffer(_vkListArgs, SplatShaderIds._ListInfo, _listInfo); vs.SetBuffer(_vkListArgs, SplatShaderIds._ListArgs, _listArgs);
                vs.Dispatch(_vkListArgs, 1, 1, 1);
                _hasList = true;
            }
            int k = _vkClusters;
            BindSplatData(vs, k, ref v);
            BindViewParts(vs, k); vs.SetBuffer(k, SplatShaderIds._KeysA, _keysA); vs.SetBuffer(k, SplatShaderIds._ValsA, _valsA);
            vs.SetBuffer(k, SplatShaderIds._ClusterList, _clusterList); vs.SetBuffer(k, SplatShaderIds._KeptBits, _keptBits); vs.SetBuffer(k, SplatShaderIds._Visible, _visible);
            vs.SetFloat(SplatShaderIds._LargeArea, LargeQuadArea); vs.SetBuffer(k, SplatShaderIds._ListInfoIn, _listInfo);
            int first = 0;
            for (int d = 0; d < 4; d++)
            {
                int n = d == 0 ? v.G0 : d == 1 ? v.G1 : d == 2 ? v.G2 : v.G3;
                if (n > 0)
                {
                    int eval = Math.Min(d, v.MaxShDegree);
                    vs.SetKeyword(_kwSh1, eval == 1); vs.SetKeyword(_kwSh2, eval == 2); vs.SetKeyword(_kwSh3, eval == 3);
                    vs.SetInt(SplatShaderIds._First, first); vs.SetInt(SplatShaderIds._End, first + n); vs.SetInt(SplatShaderIds._Group, d);
                    vs.SetInt(SplatShaderIds._ShBase, d == 0 ? v.B0 : d == 1 ? v.B1 : d == 2 ? v.B2 : v.B3);
                    Vector4 layout = v.Layout; layout.w = s_texelsForDegree[d]; vs.SetVector(SplatShaderIds._Layout, layout);
                    if (DirectClusterDispatch)
                    {
                        // one workgroup per cluster of the group (an upper bound of the listed ones): workgroups past the list return at once
                        int inGroup = c.GroupEnd[d] - (d == 0 ? 0 : c.GroupEnd[d - 1]);
                        int gx = Math.Max(1, Math.Min(inGroup, 65535)), gy = Math.Max(1, (inGroup + 65534) / 65535);
                        for (int rep = 0; rep <= RepeatProject; rep++) vs.Dispatch(k, gx, gy, 1);
                    }
                    else
                        for (int rep = 0; rep <= RepeatProject; rep++) vs.DispatchIndirect(k, _listArgs, (uint)(d * 12));
                }
                first += n;
            }
            if (!v.Sort) return;
            // the sort is sized for every cluster; workgroups past the listed slots return at once
            int most = c.Count * SplatClusters.Size, blocks = (most + Tile - 1) / Tile;
            cs.SetInt(SplatShaderIds._Count, most); cs.SetInt(SplatShaderIds._Padded, most); cs.SetInt(SplatShaderIds._NumBlocks, blocks); cs.SetInt(SplatShaderIds._Block, Tile);
            OrderBuffer = SortKeys(cs, most, most, blocks, false, true);
            vs.SetInt(SplatShaderIds._VertsPerSplat, v.Triangles ? 3 : 6);
            vs.SetBuffer(_vkFinishClusters, SplatShaderIds._ListInfoIn, _listInfo); vs.SetBuffer(_vkFinishClusters, SplatShaderIds._Visible, _visible); vs.SetBuffer(_vkFinishClusters, SplatShaderIds._DrawArgs, _drawArgs);
            vs.Dispatch(_vkFinishClusters, 1, 1, 1);
            if (ReadCounts)
            {
                AsyncGPUReadback.Request(_listInfo, r => { if (!r.hasError) { var d = r.GetData<uint>(); LastListedSlots = (int)d[4]; LastKept = (int)d[5]; LastListInfo = string.Join(",", d.ToArray()); } });
                AsyncGPUReadback.Request(_listArgs, r => { if (!r.hasError) LastListArgs = string.Join(",", r.GetData<uint>().ToArray()); });
            }
            // the draw-shape statistic: how many kept gaussians are large on screen (read back, used a few frames later)
            if (!_largePending)
            {
                _largePending = true;
                if (_onLargeRead == null) _onLargeRead = OnLargeRead; // one delegate, not one per request
                AsyncGPUReadback.Request(_visible, _onLargeRead);
            }
        }

        /// <summary>
        /// Cluster mode: project the listed clusters with direct dispatches sized for every cluster of the group, instead of
        /// indirect ones sized for the listed clusters. Null = direct on WebGPU, indirect elsewhere (see the WebGPU notes in
        /// Documentation~/index.md).
        /// </summary>
        public static bool? ClusterDirectOverride;
        static bool DirectClusterDispatch { get { return ClusterDirectOverride ?? SystemInfo.graphicsDeviceType == GraphicsDeviceType.WebGPU; } }

        /// <summary>For measurements: read back, after each cluster-mode sort, the key slots of the listed clusters and the gaussians kept in the order.</summary>
        public static bool ReadCounts;
        /// <summary>Quad area (pixels) from which a kept gaussian counts as large for the draw-shape choice.</summary>
        public static float LargeQuadArea = 64f;
        /// <summary>Of the kept gaussians of the last read-back sort: how many were large, and how many there were.</summary>
        public int LargeKept = -1, StatKept;
        bool _largePending;
        Action<AsyncGPUReadbackRequest> _onLargeRead;
        void OnLargeRead(AsyncGPUReadbackRequest r)
        {
            _largePending = false;
            if (r.hasError) return;
            var d = r.GetData<uint>(); LargeKept = (int)d[3]; StatKept = (int)d[1];
        }
        public static int LastListedSlots, LastKept;
        /// <summary>For measurements and diagnosis (with <see cref="ReadCounts"/>): the words of the cluster list's info and indirect arguments of the last read-back sort.</summary>
        public static string LastListInfo = "", LastListArgs = "";

        public void Dispose()
        {
            _lastValid = false;
            if (_sortArgs != null) { _sortArgs.Dispose(); _sortArgs = null; }
            if (_viewBuffer != null) { ReleaseView(); _visible.Dispose(); _drawArgs.Dispose(); _visible = _drawArgs = null; }
            if (_viewDummy != null) { _viewDummy.Dispose(); _viewDummy = null; }
            if (_clusterBounds != null) { _clusterBounds.Dispose(); _clusterStart.Dispose(); _clusterFlags.Dispose(); _clusterList.Dispose(); _keptBits.Dispose(); _listGroups.Dispose(); _clusterBounds = _clusterStart = _clusterFlags = _clusterList = _keptBits = _listGroups = null; }
            if (_listInfo != null) { _listInfo.Dispose(); _listArgs.Dispose(); _listInfo = _listArgs = null; }
            _boundsOf = null; _hasList = false;
            if (_bins != null) { _bins.Dispose(); _binGroups.Dispose(); _bins = _binGroups = null; }
            if (_keysA != null) { _keysA.Dispose(); _valsA.Dispose(); _keysB.Dispose(); _valsB.Dispose(); _blockHist.Dispose(); _digitTotals.Dispose(); _groupSums.Dispose(); }
            _keysA = _valsA = _keysB = _valsB = _blockHist = _digitTotals = _groupSums = null; _capacity = 0;
        }
    }
}
