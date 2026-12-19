// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Draws one set of gaussians. Works in the built-in, universal and high-definition pipelines
    /// without a renderer feature: the pass is a regular transparent draw, depth-tested against the
    /// scene. Each camera gets its own back-to-front order.
    /// </summary>
    public enum SplatAntialiasing
    {
        /// <summary>Compensate when the source says it was trained with anti-aliasing.</summary>
        Auto,
        /// <summary>Never compensate (the classic look; small or distant gaussians keep their full opacity).</summary>
        Off,
        /// <summary>Always compensate: gaussians smaller than a pixel fade instead of thickening. Fewer fragments at a distance.</summary>
        On,
    }

    public enum SplatTargetMode
    {
        /// <summary>Off-screen where it is known to be faster (tile-based GPUs) and the pipeline allows it; otherwise direct.</summary>
        Auto,
        /// <summary>Blend straight into the camera target.</summary>
        Direct,
        /// <summary>Draw the gaussians into an off-screen layer that shares the camera's depth buffer, then put the layer over the image once. Same pixels; much cheaper blending on tile-based GPUs.</summary>
        Offscreen,
    }

    public enum SplatSortMode
    {
        /// <summary>The fastest method known for this platform (see UniversalGaussianRenderer.DefaultSortMode).</summary>
        Auto,
        /// <summary>Counting sort on worker threads. Runs everywhere; finishes behind the frame, so the image never waits for it.</summary>
        CpuCounting,
        /// <summary>Radix sort in compute shaders. In step with the frame; needs compute shaders.</summary>
        GpuRadix,
        /// <summary>Counting sort in compute shaders: the fewest, fully parallel passes. In step with the frame; gaussians at exactly the same quantised depth have no defined order.</summary>
        GpuCounting,
        /// <summary>Bitonic network in compute shaders. In step with the frame; many passes, for comparison and for GPUs that favour it.</summary>
        GpuBitonic,
    }

    /// <summary>
    /// The Universal Gaussian Renderer: draws the gaussians the Universal Gaussian Splatting component gives it. With the
    /// player on the same GameObject its settings are shown in the player's inspector; on its own it is fed through
    /// <see cref="SetData(GaussianFrame)"/> from code. Formerly GaussianSplatRenderer: the script keeps
    /// its GUID, so scenes and prefabs saved with the old name keep the component and its settings. Scripts that name the
    /// old type need the new name (MovedFrom records the rename; Unity's API updater does not apply it to a package
    /// compiled from source, measured on 6000.0 and 6000.3).
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("Moholo/Universal Gaussian Renderer")]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Moholo.UniversalGaussianSplatting", sourceAssembly: "Moholo.UniversalGaussianSplatting", sourceClassName: "GaussianSplatRenderer")]
    public sealed partial class UniversalGaussianRenderer : MonoBehaviour
    {
        public const int DataWidth = 2048;

        [Tooltip("Multiplies every gaussian's size.")]
        [Range(0.01f, 4f)] public float splatScale = 1f;
        [Tooltip("Multiplies every gaussian's opacity.")]
        [Range(0f, 4f)] public float opacityScale = 1f;
        [Tooltip("Highest spherical-harmonics degree to draw (0 = flat colour, fastest).")]
        [Range(0, 3)] public int maxShDegree = 3;
        [Tooltip("Opacity compensation for gaussians smaller than a pixel. Auto follows the source file.")]
        public SplatAntialiasing antialiasing = SplatAntialiasing.Auto;
                [Tooltip("Flip the Y axis of the data (most captures are stored Y-down).")]
        public bool flipY = true;
        [Tooltip("How the gaussians are ordered back to front. Auto picks the best known method for the platform; GPU modes fall back to the CPU sort where compute shaders are missing.")]
        public SplatSortMode sortMode = SplatSortMode.Auto;
                [Tooltip("Sort on a worker thread where the platform has threads. Off = sort on the main thread.")]
        public bool threadedSort = true;
        [Tooltip("Depth bins used by the sort, as a power of two (16 = 65536 bins).")]
        [Range(12, 20)] public int sortBits = 16;
        [Tooltip("On devices with compute shaders, project, cull and colour each gaussian once per frame in a compute pass and draw only the visible ones. Off = everything in the vertex stage (the path used where compute shaders are missing).")]
        public bool viewPass = true;
        [Tooltip("The view pass is used from this many gaussians up. -1 = automatic: on NVIDIA desktop GPUs outside VR the vertex stage is faster for scenes below about 2.5 million gaussians (measured 7-25 % on an RTX 4090 on Direct3D 11, Direct3D 12 and Vulkan); everywhere else the view pass is used for every scene.")]
        public int viewPassMinGaussians = -1;
        [Tooltip("Where the gaussians are blended. Auto uses an off-screen layer on tile-based GPUs (Apple, mobile), where blending into the back buffer is several times slower. The image is the same.")]
        public SplatTargetMode target = SplatTargetMode.Auto;
        [Tooltip("Draw this entire splat layer earlier (negative) or later (positive) in the transparent queue. Use for separate backdrops and subjects. Nonzero offsets use direct rendering. Zero keeps automatic sorting.")]
        [Range(-99, 99)] public int renderQueueOffset;
        /// <summary>
        /// The opacity under which a pixel of a splat is not drawn: 1/255. A splat whose opacity is below it changes
        /// no pixel, so it is not drawn either. Fixed: no setting may draw fewer gaussians.
        /// </summary>
        public const float AlphaCutoff = 1f / 255f;
        [Tooltip("Largest splat half-size in standard deviations. 0 = exact (each splat ends where it drops under the opacity cut-off, at most 3.4). Smaller (gsplat-unity uses 2.83) draws fewer pixels: faster, but changes the image. RTX 4090 URP Vulkan, 2.83: 6.1M bicycle 1006 -> 1038 fps, apartment 2507 -> 2612, horned lizard 2017 -> 2156; reference shots 67-71 -> 54-60 dB.")]
        [Range(0f, 3.4f)] public float maxExtentSigma = 0f;
        float EffectiveMaxExtent { get { return maxExtentSigma > 0f ? Mathf.Clamp(maxExtentSigma, 0.5f, 3.4f) : 3.4f; } }
                [Tooltip("Keep the current draw order (diagnostics; a moving camera will show blending errors).")]
        public bool freezeSort;
        /// <summary>Measurement only: after 30 sorts of the same camera and gaussian count, no depth sort runs even when the content changes (the last order stays). Wrong picture; shows the cost of a frame without its sort.</summary>
        public static bool DebugKeepOrder;
        int _keepOrderSorts, _keepOrderCount; bool _keepOrderStereo, _keepOrderSaid;
        [Tooltip("Shader diagnostics: 0 = normal, 1 = positions only, 2 = no scale / rotation fetch, 3 = collapse every quad.")]
        [Range(0, 5)] public int debugMode;

        Texture2D _positions, _scales, _rotations, _colors, _sh;
        // the SH data in pages (one texture each; page 0 is _sh), rows per page, and whether the textures may be written again
        Texture2D[] _shPages = new Texture2D[0];
        int _shPageRows;
        bool _dataReadable = true;
        bool _largeFaultLogged;
        Material _material;
        float[] _cpuPositions;
        int _count, _shDegree, _shWidth;
        // identity of the packed order: it changes when a frame arrives whose gaussians are packed in another order
        int _orderId; byte[] _orderedBy; int[] _spatialOrder;
        // groups of consecutive gaussians with bounds: whole groups outside the view are skipped before any per-gaussian work
        SplatClusters _clusters;
        readonly int[] _groupCount = new int[4], _groupShBase = new int[4];
        Bounds _localBounds, _coreBounds;
        bool _sourceAntialiased;
        readonly Dictionary<Camera, CameraState> _cameras = new Dictionary<Camera, CameraState>();
        readonly List<Camera> _stale = new List<Camera>();
        int _dataVersion;
        static Shader s_shader;

        GpuDepthSorter _gpuSorter;
        bool _sortFaultLogged, _layerQueued;
        // the view pass failed to set up its buffers for this data (logged once; the vertex stage draws instead where it can),
        // and the one-time warnings of a scene larger than the device's buffers
        bool _viewPassFailed, _viewFitLogged;
        Material _viewMaterial;
        static Shader s_viewShader;
        MaterialPropertyBlock _viewProps;
        // the view being submitted: camera position in the data's space and how far it may move before an order is stale
        Vector3 _eye; float _moveLimit;
        Vector3 _viewSortedEye;
        Camera _viewSortedCamera; Vector4 _viewSortedAxis; int _viewSortedVersion = -1, _viewSortedAlgorithm = -1;
        bool _viewSortedClustered;
        // What decided which gaussians the last view-pass sort keyed: the sort places only the gaussians in or near the picture
        // that are not too faint or small (the load effect included); the others sort behind everything in no defined order, and
        // in cluster mode clusters outside the picture are left out. An order is therefore reusable only while all of these stay
        // as they were, even when the camera neither moves nor turns (a zoom, a resized window, the load effect running or ending).
        Matrix4x4 _viewSortedProj; Vector4 _viewSortedScreen, _viewSortedParams, _viewSortedCull, _viewSortedReveal, _viewSortedRevealB;
        readonly Vector4[] _cullA = new Vector4[6], _cullB = new Vector4[6];

        /// <summary>
        /// Skip whole clusters of gaussians (see <see cref="SplatClusters"/>) that the camera cannot see before the view pass,
        /// the sort and the draw. Same image. On; off for measurements.
        /// </summary>
        public static bool? ClusterCulling;
        /// <summary>
        /// Smallest scene drawn in cluster mode: below it the few extra passes cost more than the culling saves (RTX 4090:
        /// 153k gaussians 23 % slower, 247k 2 %, 661k level, 786k and up faster).
        /// </summary>
        public static int? ClusterMinCount;
        bool _triangles, _shapeChosen, _trianglesAuto = true;
        /// <summary>For measurements only: the view-pass draw is submitted this many extra times (the picture is then wrong; the frame-time difference is the draw's cost).</summary>
        public static int RepeatDraw;
        /// <summary>View-pass draw: discard fragments below the opacity cut-off instead of blending zero (same picture).</summary>
        public static bool? DiscardBelowCutoff;


        Material _compositeMaterial;
        static Shader s_compositeShader;
        static readonly int s_layerId = Shader.PropertyToID("_MoholoSplatLayer");
        readonly Dictionary<Camera, CommandBuffer> _layerCommands = new Dictionary<Camera, CommandBuffer>();

        /// <summary>True when the last submit drew through the off-screen layer.</summary>
        public bool OffscreenActive { get; private set; }

        /// <summary>
        /// True when this camera renders both eyes of a headset. A camera of a VR application that draws into a texture of
        /// its own (a spectator view, a mirror, a capture) or targets no eye is an ordinary single-view camera, even though
        /// the application as a whole runs in stereo.
        /// </summary>
        static bool IsStereo(Camera camera)
        {
            if (!camera.stereoEnabled || camera.stereoTargetEye == StereoTargetEyeMask.None) return false;
            RenderTexture target = camera.targetTexture;
            return target == null || target.vrUsage != VRTextureUsage.None;
        }

        /// <summary>Whether this camera gets the off-screen layer: built-in pipeline, no multisampled target (the layer must share the camera's depth buffer).</summary>
        bool UseOffscreen(Camera camera)
        {
            if (target == SplatTargetMode.Direct || renderQueueOffset != 0) return false;
            if (GraphicsSettings.currentRenderPipeline != null) return false; // scriptable pipelines get their own pass
            if (IsStereo(camera)) return false;
            Rect vr = camera.rect;
            if (vr.x != 0f || vr.y != 0f || vr.width != 1f || vr.height != 1f) return false; // the composite covers the whole target
            bool msaa = camera.allowMSAA && QualitySettings.antiAliasing > 1 && (camera.targetTexture == null || camera.targetTexture.antiAliasing > 1);
            if (msaa) return false;
            if (target == SplatTargetMode.Offscreen) return true;
            // Auto: the platform table (phones and tablets; see SplatPlatformDefaults)
            return PlatformDefaults.Offscreen;
        }

        /// <summary>
        /// Global override of indexedQuads set to Auto (test harness, -indexed): four vertices per gaussian through an index
        /// buffer instead of six plain ones. Null = the platform table (SplatPlatformDefaults).
        /// </summary>
        public static bool? IndexedQuadsOverride;

        bool IndexedQuads { get { return EffectiveIndexedQuads; } }
        GraphicsBuffer _quadIndices;

        /// <summary>Index buffer for <paramref name="count"/> quads (0 1 2, 2 1 3 per quad), or null when indexed drawing is off.</summary>
        GraphicsBuffer QuadIndices(int count)
        {
            if (!IndexedQuads) return null;
            if (_quadIndices != null && _quadIndices.count >= count * 6) return _quadIndices;
            // six indices per quad: past the device's largest buffer the quads are drawn without an index buffer (same picture)
            if (!SplatGpuLimits.BufferFits((long)count * 6, 4)) { if (_quadIndices != null) { _quadIndices.Dispose(); _quadIndices = null; } return null; }
            // a count that creeps up (a moving source) must not rebuild the buffer every frame: grow by a quarter at least
            if (_quadIndices != null) { count = (int)Math.Max(count, Math.Min(SplatGpuLimits.MaxElements(4) / 6, (long)(_quadIndices.count / 6) * 5 / 4)); _quadIndices.Dispose(); }
            _quadIndices = new GraphicsBuffer(GraphicsBuffer.Target.Index, count * 6, 4);
            const int step = 1 << 18; // quads per upload, to keep the temporary small
            var tmp = new Unity.Collections.NativeArray<uint>(Math.Min(count, step) * 6, Unity.Collections.Allocator.Temp, Unity.Collections.NativeArrayOptions.UninitializedMemory);
            for (int first = 0; first < count; first += step)
            {
                int n = Math.Min(step, count - first);
                for (int q = 0; q < n; q++)
                {
                    uint b = (uint)(first + q) * 4u; int o = q * 6;
                    tmp[o] = b; tmp[o + 1] = b + 1; tmp[o + 2] = b + 2; tmp[o + 3] = b + 2; tmp[o + 4] = b + 1; tmp[o + 5] = b + 3;
                }
                _quadIndices.SetData(tmp, 0, first * 6, n * 6);
            }
            tmp.Dispose();
            return _quadIndices;
        }

        static void SetIndexed(Material m, bool on) { if (on) m.EnableKeyword("MOHOLO_INDEXED"); else m.DisableKeyword("MOHOLO_INDEXED"); }

        /// <summary>Queues "draw into the layer, composite" on the camera instead of a direct draw.</summary>
        void SubmitOffscreen(Camera camera, Material material, MaterialPropertyBlock props, GraphicsBuffer indirectArgs, int vertexCount, GraphicsBuffer indices)
        {
            if (s_compositeShader == null) s_compositeShader = Resources.Load<Shader>("MoholoSplatComposite");
            if (_compositeMaterial == null) _compositeMaterial = new Material(s_compositeShader) { hideFlags = HideFlags.HideAndDontSave };
            CommandBuffer cmd;
            if (!_layerCommands.TryGetValue(camera, out cmd))
            {
                cmd = new CommandBuffer { name = "Moholo Universal Splatting" };
                camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, cmd);
                _layerCommands[camera] = cmd;
            }
            _layerQueued = true;
            cmd.Clear();
            var desc = new RenderTextureDescriptor(camera.pixelWidth, camera.pixelHeight, RenderTextureFormat.ARGBHalf, 0) { msaaSamples = 1, sRGB = false };
            cmd.GetTemporaryRT(s_layerId, desc, FilterMode.Point);
            // colour: the layer; depth: the camera's own buffer, so scene geometry still hides gaussians per pixel
            cmd.SetRenderTarget(new RenderTargetIdentifier(s_layerId), new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget));
            cmd.ClearRenderTarget(false, true, Color.clear);
            if (indices != null)
            {
                if (indirectArgs != null) cmd.DrawProceduralIndirect(indices, Matrix4x4.identity, material, 0, MeshTopology.Triangles, indirectArgs, 0, props);
                else cmd.DrawProcedural(indices, Matrix4x4.identity, material, 0, MeshTopology.Triangles, vertexCount, 1, props);
            }
            else if (indirectArgs != null) cmd.DrawProceduralIndirect(Matrix4x4.identity, material, 0, MeshTopology.Triangles, indirectArgs, 0, props);
            else cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, vertexCount, 1, props);
            cmd.Blit(new RenderTargetIdentifier(s_layerId), BuiltinRenderTextureType.CameraTarget, _compositeMaterial);
            cmd.ReleaseTemporaryRT(s_layerId);
        }

        void RemoveLayerCommand(Camera camera)
        {
            CommandBuffer cmd;
            if (!_layerCommands.TryGetValue(camera, out cmd)) return;
            if (camera != null) camera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, cmd);
            cmd.Release();
            _layerCommands.Remove(camera);
        }

        /// <summary>True when the compute view pass is drawing this renderer.</summary>
        public bool ViewPassActive { get; private set; }

        /// <summary>
        /// Load-in effect, set by whoever animates it (the player component): gaussians inside a sphere are shown, with a
        /// soft edge where they also grow to size. xyz = centre in the data's own space, w = radius.
        /// </summary>
        [NonSerialized] public Vector4 RevealSphere;
        /// <summary>x = 1 / width of the soft edge, y = scale at the edge (1 = no growing), z = fade of everything (0..1), w = 1 when the effect is on.</summary>
        [NonSerialized] public Vector4 RevealShape;

        // Smallest scene the view pass is used for. The automatic value is one answer for the whole frame (never per
        // camera), so the cameras of a frame all take the same path.
        int ViewPassMin
        {
            get
            {
                // -1: the platform table (NVIDIA desktop outside VR waits for large scenes, less long for a scene in cluster mode)
                int m = EffectiveViewPassMinGaussians;
                // (scenes without SH bands: with SH the per-gaussian colour reads make the view pass lose to the vertex stage
                // at mid sizes, RTX 4090 horned lizard 786k SH3 orbit 2043 vertex stage vs 1952 view pass)
                if (viewPassMinGaussians < 0 && _clusters != null && EffectiveClusterCulling && Math.Min(_shDegree, maxShDegree) == 0)
                    m = Math.Min(m, PlatformDefaults.ViewPassMinClustered);
                return m;
            }
        }

        /// <summary>What Auto resolves to on this device.</summary>
        public static SplatSortMode DefaultSortMode
        {
            get
            {
                // the platform table (SplatPlatformDefaults): GPU radix on desktop-class APIs, CPU on phones and headsets
                return PlatformDefaults.GpuSort && GpuDepthSorter.Supported ? SplatSortMode.GpuRadix : SplatSortMode.CpuCounting;
            }
        }

        /// <summary>What Auto resolves to on this device for a scene of <paramref name="count"/> gaussians (some platforms change method with the size).</summary>
        public static SplatSortMode DefaultSortModeFor(int count)
        {
            SplatDefaults d = PlatformDefaults;
            if (!d.GpuSort && d.GpuSortMinGaussians > 0 && count >= d.GpuSortMinGaussians && GpuDepthSorter.Supported) return SplatSortMode.GpuRadix;
            return DefaultSortMode;
        }

        /// <summary>The sort actually in use (Auto resolved, GPU modes checked against the device).</summary>
        public SplatSortMode ActiveSortMode
        {
            get
            {
                SplatSortMode m = sortMode == SplatSortMode.Auto ? DefaultSortModeFor(_count) : sortMode;
                if (m != SplatSortMode.CpuCounting && !GpuDepthSorter.Supported) m = SplatSortMode.CpuCounting;
                return m;
            }
        }

        /// <summary>Global override of slicedSortBudgetMs = 0: milliseconds per frame a sort may take on platforms without threads. Null = the platform table.</summary>
        public static double? SlicedSortBudgetMs;
        /// <summary>Below this many gaussians a sort on a platform without threads runs in one go.</summary>
        public const int SlicedSortMinCount = 60000;

        sealed class CameraState
        {
            public RenderTexture GpuOrder;
            public bool GpuHasOrder;
            public Texture2D Order;
            public float[] Front, Back;      // Front is what the texture shows; Back is being written
            public DepthSorter Sorter = new DepthSorter();
            public MaterialPropertyBlock Props = new MaterialPropertyBlock();
            public Task Pending;
            public Vector4 SortedAxis, RequestedAxis, SortedAxisGpu;
            public Vector3 SortedEye, RequestedEye, SortedEyeGpu;
            public int SortedVersion = -1, RequestedVersion = -1, OrderCount = -1, OrderId = -1;
            public int DataVersionGpu = -1;
            public bool HasOrder;
            public int DataVersion = -1;
            public int LastFrame;
            public double SliceStart;
            // browser builds: the sort worker of this camera (0 = none yet, -1 = unusable), the data version its copy of the
            // centres belongs to, whether a request is out, and whether the answer to that request is still wanted
            public int WebSort, WebPositionsVersion = -1;
            public bool WebPending, WebDrop;
            public double LastSortMs;
            // packed draw of an SH scene: this camera's colour of every gaussian, and the camera position and data it was made for
            public RenderTexture ShColor; public Vector4 ShColorKey; public int ShColorVersion = -1;
            // browser worker culling (UniversalGaussianRenderer.WebCull.cs): entries of the order on screen and of the one asked for, and the view of the last request
            public int DrawCount = -1, NextDrawCount = -1; public bool CullHavePrev; public Vector3 CullEyePrev, CullFwdPrev;
            // the projection, picture size and splat scale of the last culled request: the culled order holds only what that view saw
            public Matrix4x4 CullProj; public Vector3 CullScreen;
        }

        /// <summary>Number of gaussians currently on the GPU.</summary>
        public int Count { get { return _count; } }
        /// <summary>SH degree actually drawn (may be lower than the source on small devices).</summary>
        public int ShDegree { get { return _shDegree; } }
        /// <summary>Bounds of the gaussian centres in the data's own space.</summary>
        public Bounds LocalBounds { get { return _localBounds; } }
        /// <summary>Bounds of the bulk of the scene (2nd to 98th percentile per axis), in the data's own space. Use this to frame a camera.</summary>
        public Bounds CoreBounds { get { return _coreBounds; } }
        /// <summary>Set by the player from the source's metadata; drives SplatAntialiasing.Auto.</summary>
        public bool SourceAntialiased { get { return _sourceAntialiased; } set { _sourceAntialiased = value; } }
        /// <summary>Milliseconds the most recent sort took (any camera).</summary>
        public double LastSortMilliseconds { get; private set; }
        /// <summary>Number of sorts completed since the data was set.</summary>
        public int SortCount { get; private set; }
        /// <summary>Number of draws submitted since the data was set (one per camera per frame).</summary>
        public int SubmitCount { get; private set; }
        public bool HasData { get { return _count > 0 && DataOnGpu; } }

        readonly SplatMaskSet _masks = new SplatMaskSet();
        /// <summary>The masks acting on this renderer (SplatMask components), as of the last draw.</summary>
        public SplatMaskSet Masks { get { return _masks; } }
        int _viewSortedMasks;

        /// <summary>Matrix from the data's space to world space.</summary>
        public Matrix4x4 SplatToWorld
        {
            get { return transform.localToWorldMatrix * (flipY ? Matrix4x4.Scale(new Vector3(1f, -1f, 1f)) : Matrix4x4.identity); }
        }

        void OnEnable()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            DepthSorter.MaxThreads = 1;
#endif
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            Camera.onPreCull += OnPreCullCamera;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            Camera.onPreCull -= OnPreCullCamera;
            // In the editor a script reload or entering play mode drops every managed reference: free the GPU data now, or it is
            // orphaned (hundreds of megabytes per reload). The player notices the empty renderer and opens its source again.
            if (!Application.isPlaying) Clear(); else ReleaseCameras();
        }

        void OnDestroy() { Clear(); }

        /// <summary>Removes the data and frees every GPU resource.</summary>
        public void Clear()
        {
            ReleaseCameras();
            ReleasePositionStream();
            Release(_positions); Release(_scales); Release(_rotations); Release(_colors); ReleaseShPages();
            _positions = _scales = _rotations = _colors = _sh = null;
            if (_quadIndices != null) { _quadIndices.Dispose(); _quadIndices = null; }
            Release(_material); _material = null;
            Release(_viewMaterial); _viewMaterial = null;
            ReleasePacked(); Release(_packMaterial); _packMaterial = null;
            Release(_shColorMaterial); _shColorMaterial = null; if (_shColorCommands != null) { _shColorCommands.Release(); _shColorCommands = null; }
            Release(_compositeMaterial); _compositeMaterial = null;
            _cpuPositions = null; _count = 0; _shDegree = 0; _clusters = null;
            _viewPassFailed = false; _viewFitLogged = false;
            SortCount = 0; SubmitCount = 0;
            _dataVersion++;
        }

        void ReleaseCameras()
        {
            foreach (Camera c in new List<Camera>(_layerCommands.Keys)) RemoveLayerCommand(c);
            if (_gpuSorter != null) { _gpuSorter.Dispose(); _gpuSorter = null; }
            foreach (var kv in _cameras)
            {
                if (kv.Value.GpuOrder != null) { kv.Value.GpuOrder.Release(); Release(kv.Value.GpuOrder); }
                // a sort still running writes into arrays it owns; only the texture needs freeing
                Release(kv.Value.Order);
                ReleaseWebSort(kv.Value); ReleaseShColor(kv.Value);
            }
            _cameras.Clear();
        }

        void ReleaseShPages()
        {
            foreach (Texture2D t in _shPages) Release(t);
            _shPages = new Texture2D[0]; _sh = null; _shPageRows = 0;
        }

        /// <summary>SH pages the view pass reads (one texture each).</summary>
        public const int MaxShPages = 8;

        /// <summary>
        /// True when the data can only be drawn by the view pass with a GPU sort: more gaussians than an order texture
        /// indexes exactly, or SH data in more than one page. Such data is packed only where the view pass exists.
        /// </summary>
        public bool NeedsViewPass { get { return (_count > SplatPacking.MaxCount || _shPages.Length > 1); } }

        static void ReleaseWebSort(CameraState st)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (st.WebSort > 0) WebSortWorker.Destroy(st.WebSort);
            st.WebSort = 0; st.WebPending = false; st.WebPositionsVersion = -1;
#endif
        }

        static void Release(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        /// <summary>
        /// Packs a frame for this device. Thread-safe; call from a worker, then pass the result to SetData.
        /// <paramref name="viewPass"/>: the device runs the view pass (GpuDepthSorter.ViewPassSupported, read on the main thread);
        /// then scenes beyond the limits of the other paths (more than 16.7 million gaussians, SH data larger than one texture)
        /// are packed for it instead of being refused or losing SH bands.
        /// </summary>
        public static SplatPacking Pack(GaussianFrame frame, int maxTextureSize, int maxShDegree, SplatPacking reuse = null, bool coreBounds = true, byte[] degrees = null, bool viewPass = false,
                                        bool spatial = false)
        {
            int width = SplatPacking.WidthFor(frame.Count, Math.Min(DataWidth, maxTextureSize), maxTextureSize);
            return SplatPacking.Pack(frame, width, maxTextureSize, maxShDegree, reuse, coreBounds, degrees,
                                     viewPass ? MaxShPages : 1, viewPass ? SplatPacking.MaxViewPassCount : SplatPacking.MaxCount, spatial);
        }

        /// <summary>The same packing for a source that packs itself (see IDirectPackSource): no frame is built. Thread-safe.</summary>
        public static SplatPacking Pack(IDirectPackSource source, int count, int maxTextureSize, int maxShDegree, float bandTolerance, bool viewPass, out GaussianFrame centres)
        {
            int width = SplatPacking.WidthFor(count, Math.Min(DataWidth, maxTextureSize), maxTextureSize);
            return source.PackDirect(width, maxTextureSize, maxShDegree, bandTolerance, viewPass ? MaxShPages : 1, viewPass ? SplatPacking.MaxViewPassCount : SplatPacking.MaxCount, out centres);
        }

        /// <summary>Uploads a frame. Main thread. For large frames prefer Pack on a worker + SetData(packing, frame).</summary>
        public void SetData(GaussianFrame frame)
        {
            if (frame == null) { Clear(); return; }
            SetData(Pack(frame, SystemInfo.maxTextureSize, maxShDegree, null, true, null, GpuDepthSorter.ViewPassSupported), frame);
        }

        /// <summary>Uploads a packed frame. Main thread.</summary>
        public void SetData(SplatPacking p, GaussianFrame frame)
        {
            if (p == null || frame == null) { Clear(); return; }
            ReleasePositionStream();
            int pages = p.ShDegree > 0 ? p.ShPageCount : 0;
            bool packed = PackedWanted;
            bool sameLayout = _dataReadable && _positions != null && _packedData == packed && _positions.width == p.Width && _positions.height == p.Height &&
                              _shDegree == p.ShDegree && (_sh == null ? 0 : _sh.width) == p.ShWidth && _shPages.Length == pages &&
                              (pages <= 1 ? (_sh == null ? 0 : _sh.height) == p.ShHeight : _shPageRows == p.ShPageRows && _shPages[pages - 1].height == PageRows(p, pages - 1));
            if (!sameLayout)
            {
                Release(_positions); Release(_scales); Release(_rotations); Release(_colors); ReleaseShPages();
                _packedData = packed;
                _positions = NewTexture(p.Width, p.Height, TextureFormat.RGBAFloat, "Splat Positions");
                _scales = NewTexture(p.Width, p.Height, TextureFormat.RGBAHalf, "Splat Scales");
                _rotations = NewTexture(p.Width, p.Height, TextureFormat.RGBAHalf, "Splat Rotations");
                _colors = NewTexture(p.Width, p.Height, TextureFormat.RGBAHalf, "Splat Colors");
                _shPages = new Texture2D[pages];
                for (int k = 0; k < pages; k++) _shPages[k] = NewTexture(p.ShWidth, PageRows(p, k), TextureFormat.RGBAHalf, pages > 1 ? "Splat SH " + k : "Splat SH");
                _sh = pages > 0 ? _shPages[0] : null;
                _shPageRows = p.ShPageRows;
            }
            // data of a still scene is uploaded once: the engine's own copy of it is then dropped (gigabytes for a large scene),
            // and a later upload makes new textures
            bool keep = !p.UploadOnce;
            SplatNativeData n = p.Native;
            if (n != null)
            {
                // texels in unmanaged memory: each block is freed as soon as its texture is uploaded (a still scene's packing)
                Upload(_positions, ref n.Positions, n.PositionBytes, n, keep); Upload(_scales, ref n.Scales, n.HalfBlockBytes, n, keep);
                Upload(_rotations, ref n.Rotations, n.HalfBlockBytes, n, keep); Upload(_colors, ref n.Colors, n.HalfBlockBytes, n, keep);
                for (int k = 0; k < pages; k++) Upload(_shPages[k], ref n.ShPages[k], n.ShPageHalves[k] * 2, n, keep);
                if (!keep) n.Dispose();
            }
            else
            {
                _positions.SetPixelData(p.Positions, 0); _positions.Apply(false, !keep);
                _scales.SetPixelData(p.Scales, 0); _scales.Apply(false, !keep);
                _rotations.SetPixelData(p.Rotations, 0); _rotations.Apply(false, !keep);
                _colors.SetPixelData(p.Colors, 0); _colors.Apply(false, !keep);
                for (int k = 0; k < pages; k++) { _shPages[k].SetPixelData(p.ShPages[k], 0); _shPages[k].Apply(false, !keep); }
            }
            // browsers: the four textures become the packed layout of the vertex-stage draw (UniversalGaussianRenderer.Packed.cs)
            if (_packedData) PackOnGpu(p.Width, p.Height, keep);
            _dataReadable = keep;

            if (p.Count != _count) { _viewPassFailed = false; _viewFitLogged = false; }
            _count = p.Count; _shDegree = p.ShDegree; _shWidth = p.ShWidth;
            // an order made for one packed order is not an order for another: degrees that change between frames re-order
            if (!ReferenceEquals(p.OrderedBy, _orderedBy) || !ReferenceEquals(p.SpatialOrder, _spatialOrder)) { _orderedBy = p.OrderedBy; _spatialOrder = p.SpatialOrder; _orderId++; }
            _clusters = p.Clusters;
            // degree groups are packed in their own order; the CPU sort must index the same order
            _cpuPositions = p.SortPositions ?? frame.Positions;
            Array.Copy(p.GroupCount, _groupCount, 4); Array.Copy(p.GroupShBase, _groupShBase, 4);
            float[] b = p.Bounds, c = p.CoreBounds; // computed with the packing, off the render thread
            _localBounds = new Bounds(new Vector3((b[0] + b[3]) * 0.5f, (b[1] + b[4]) * 0.5f, (b[2] + b[5]) * 0.5f), new Vector3(b[3] - b[0], b[4] - b[1], b[5] - b[2]));
            // frames of an animation after the first keep the core of the first (it is a framing hint, and costs a sort per frame)
            if (p.HasCoreBounds) _coreBounds = new Bounds(new Vector3((c[0] + c[3]) * 0.5f, (c[1] + c[4]) * 0.5f, (c[2] + c[5]) * 0.5f), new Vector3(c[3] - c[0], c[4] - c[1], c[5] - c[2]));
            _dataVersion++;
            EnsureMaterial();
        }

        static void Upload(Texture2D t, ref IntPtr block, long bytes, SplatNativeData owner, bool keep)
        {
            if (block == IntPtr.Zero) throw new InvalidOperationException("the packing's unmanaged texel data was already freed");
            t.LoadRawTextureData(block, checked((int)bytes));
            t.Apply(false, !keep);
            if (!keep) owner.Free(ref block);
        }

        static int PageRows(SplatPacking p, int page) { return Math.Min(p.ShPageRows, p.ShHeight - page * p.ShPageRows); }

        static Texture2D NewTexture(int w, int h, TextureFormat format, string name)
        {
            var t = new Texture2D(w, h, format, false, true);
            t.name = name; t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Clamp; t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        void EnsureMaterial()
        {
            if (_material != null && (_material.shader == s_packedShader) == _packedData) return;
            Release(_material); _material = null;
            if (_packedData)
            {
                Shader ps = LoadSplatShader(true);
                if (ps == null) { Debug.LogError("Moholo Universal Splatting: shader 'Hidden/Moholo/SplatPacked' is missing. Reinstall the package (its Runtime/Resources folder holds the shader)."); return; }
                _material = new Material(ps) { name = "Moholo Splat Packed", hideFlags = HideFlags.HideAndDontSave };
                return;
            }
            if (s_shader == null) s_shader = Resources.Load<Shader>("MoholoSplat");
            if (s_shader == null) s_shader = Shader.Find("Hidden/Moholo/Splat");
            if (s_shader == null) { Debug.LogError("Moholo Universal Splatting: shader 'Hidden/Moholo/Splat' is missing. Reinstall the package (its Runtime/Resources folder holds the shader)."); return; }
            _material = new Material(s_shader) { name = "Moholo Splat", hideFlags = HideFlags.HideAndDontSave };
        }

        void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera) { Submit(camera); }
        void OnPreCullCamera(Camera camera) { if (GraphicsSettings.currentRenderPipeline == null) Submit(camera); }

        void LateUpdate()
        {
            // forget cameras that stopped rendering (closed scene views, destroyed cameras)
            int frame = Time.renderedFrameCount;
            _stale.Clear();
            foreach (var kv in _cameras)
                if (kv.Key == null || frame - kv.Value.LastFrame > 120) _stale.Add(kv.Key);
            for (int i = 0; i < _stale.Count; i++)
            {
                CameraState s;
                if (!ReferenceEquals(_stale[i], null) && _cameras.TryGetValue(_stale[i], out s))
                {
                    if (s.GpuOrder != null) { s.GpuOrder.Release(); Release(s.GpuOrder); }
                    Release(s.Order); ReleaseWebSort(s); ReleaseShColor(s); _cameras.Remove(_stale[i]);
                }
            }
            if (_layerCommands.Count > 0)
            {
                // command buffers of cameras that were destroyed or stopped drawing this renderer
                var gone = new List<Camera>();
                foreach (var kv in _layerCommands) if (kv.Key == null || !_cameras.ContainsKey(kv.Key)) gone.Add(kv.Key);
                foreach (Camera c in gone) RemoveLayerCommand(c);
            }
            if (_stale.Count > 0 && _cameras.Count > 0)
            {
                // entries whose key object was destroyed cannot be removed by key lookup of a dead object in all cases
                var dead = new List<Camera>();
                foreach (var kv in _cameras) if (kv.Key == null) dead.Add(kv.Key);
                foreach (var c in dead) { Release(_cameras[c].Order); ReleaseWebSort(_cameras[c]); ReleaseShColor(_cameras[c]); _cameras.Remove(c); }
            }
        }

        void Submit(Camera camera)
        {
            _layerQueued = false;
            SubmitCamera(camera);
            // a camera that did not get the off-screen layer this frame must not replay last frame's commands
            if (!_layerQueued && !ReferenceEquals(camera, null)) RemoveLayerCommand(camera);
        }

        // An SH scene that waits for the view pass (NVIDIA below 2.5M) still takes it, in cluster mode, while the camera sees
        // little of it: then the view pass skips most gaussians, which the vertex stage cannot (RTX 4090, horned lizard 786k
        // SH3: looking away 3789 fps vertex stage vs 4942 view pass; orbiting the vertex stage is faster, 2043 vs 1952). The
        // share comes from the cluster test run on the CPU over super-clusters; one camera only, so a frame's cameras agree.
        bool _shViewPass; int _shViewPassFrame = -1000;
        bool ShSceneViewPass(Camera camera, Matrix4x4 toWorld)
        {
            if (viewPassMinGaussians >= 0 || _clusters == null || _cameras.Count != 1 || IsStereo(camera)) return false;
            if (!EffectiveClusterCulling || _count < EffectiveClusterMinGaussians || Math.Min(_shDegree, maxShDegree) == 0) return false;
            float max = PlatformDefaults.ShViewPassMaxShare;
            if (max <= 0f) return false;
            // the test runs on the main thread: super-clusters only (about a hundred boxes per million gaussians), every 16 frames
            int frame = Time.frameCount;
            if (frame - _shViewPassFrame < 16 && frame >= _shViewPassFrame) return _shViewPass;
            _shViewPassFrame = frame;
            float grow = RevealShape.w > 0.5f ? Mathf.Max(1f, RevealShape.y) : 1f;
            SplatClusterCuller.Eye e = SplatClusterCuller.MakeEye(camera.worldToCameraMatrix, camera.projectionMatrix, toWorld, camera.nearClipPlane, camera.pixelWidth, camera.pixelHeight, splatScale * grow, 0.3f);
            float share = SplatClusterCuller.VisibleShare(ref e, _clusters, _count);
            _shViewPass = _shViewPass ? share < max * 1.2f : share < max; // a margin, so that the path does not flip back and forth
            return _shViewPass;
        }

        void SetLayerOrder(Material material)
        {
            int queue = (int)RenderQueue.Transparent + Mathf.Clamp(renderQueueOffset, -99, 99);
            if (material.renderQueue != queue) material.renderQueue = queue;
        }

        void SubmitCamera(Camera camera)
        {
            if (!HasData || camera == null) return;
            if (camera.cameraType == CameraType.Preview || camera.cameraType == CameraType.Reflection) return;
            if ((camera.cullingMask & (1 << gameObject.layer)) == 0) return;
            if (_material == null) return;

            bool large = NeedsViewPass;
            if (large && !(GpuDepthSorter.ViewPassSupported && GpuDepthSorter.Supported))
            {
                if (!_largeFaultLogged) { _largeFaultLogged = true; Debug.LogError("Moholo Universal Splatting: " + _count + " gaussians need the compute view pass, which this device does not have.", this); }
                return;
            }
            CameraState st;
            if (!_cameras.TryGetValue(camera, out st)) { st = new CameraState(); _cameras[camera] = st; }
            st.LastFrame = Time.renderedFrameCount;

            Matrix4x4 toWorld = SplatToWorld;
            SplatMask.Collect(this, toWorld, _masks);
            // depth axis in data space: third row of (view * model), negated so larger = farther
            Matrix4x4 mv = camera.worldToCameraMatrix * toWorld;
            var axis = new Vector4(-mv.m20, -mv.m21, -mv.m22, -mv.m23);
            SetEye(camera, toWorld, axis);
            _cullCamera = camera; _cullToWorld = toWorld;

            if (st.DataVersion != _dataVersion)
            {
                bool sameShape = st.HasOrder && st.OrderCount == _count && st.OrderId == _orderId && st.Order != null && st.Order.width == DataTexWidth && st.Order.height == DataTexHeight;
                if (sameShape)
                {
                    // Same gaussians, new values (an animation frame): the previous order is still a good order.
                    // Keep drawing with it; UpdateSort sees the version change and re-sorts on a worker.
                    st.DataVersion = _dataVersion;
                }
                else
                {
                    if (st.Pending != null && !st.Pending.IsCompleted) return; // a sort over the old arrays is still writing: let it drain
                    st.Sorter.Cancel(); // a sliced sort still works on the old arrays
                    if (st.WebPending) st.WebDrop = true; // and a worker's answer would be for the old gaussians
                    st.Pending = null; st.HasOrder = false; st.DataVersion = _dataVersion; st.OrderCount = _count; st.OrderId = _orderId;
                    if (!large) EnsureOrderStorage(st); // large data is only ever ordered on the GPU

                }
            }
            SplatSortMode mode = ActiveSortMode;
            if (large && mode == SplatSortMode.CpuCounting) mode = SplatSortMode.GpuRadix;
            ViewPassActive = large || (viewPass && !_viewPassFailed && GpuDepthSorter.ViewPassSupported && (_count >= ViewPassMin || ShSceneViewPass(camera, toWorld)));
            if (_gpuSorter != null) { _gpuSorter.Algorithm = mode == SplatSortMode.GpuBitonic ? 1 : mode == SplatSortMode.GpuCounting ? 2 : 0; ConfigureSorter(_gpuSorter); }
            if (ViewPassActive && mode == SplatSortMode.CpuCounting)
            {
                // CPU order (texture) + compute view records: the cheapest GPU path, used on phones and headsets
                UpdateSort(st, axis);
                if (!st.HasOrder) return;
                if (SubmitViewPass(camera, toWorld, axis, false, st.Order)) return;
            }
            else if (ViewPassActive && SubmitViewPass(camera, toWorld, axis, mode == SplatSortMode.GpuBitonic, null)) return;
            if (large) return; // no other path can draw it
            ViewPassActive = false; // the view pass could not take this data here: the vertex stage draws it
            Texture orderTexture;
            if (mode == SplatSortMode.CpuCounting)
            {
                UpdateSort(st, axis);
                if (!st.HasOrder) return;
                orderTexture = st.Order;
            }
            else
            {
                if (!UpdateGpuSort(st, axis, mode == SplatSortMode.GpuBitonic)) return;
                orderTexture = st.GpuOrder;
            }

            var props = st.Props;
            props.SetTexture(SplatShaderIds._SplatPositions, DrawPositions);
            props.SetTexture(SplatShaderIds._SplatScales, _scales != null ? (Texture)_scales : DrawPositions);
            props.SetTexture(SplatShaderIds._SplatRotations, _rotations != null ? (Texture)_rotations : DrawPositions);
            props.SetTexture(SplatShaderIds._SplatColors, DrawColors);
            props.SetTexture(SplatShaderIds._SplatSh, _sh != null ? (Texture)_sh : DrawColors);
            props.SetTexture(SplatShaderIds._SplatOrder, orderTexture);
            props.SetMatrix(SplatShaderIds._SplatToWorld, toWorld);
            props.SetMatrix(SplatShaderIds._WorldToSplat, toWorld.inverse);
            props.SetVector(SplatShaderIds._SplatLayout, new Vector4(DataTexWidth, orderTexture.width, Math.Max(1, _shWidth), 0));
            // degree groups: index where groups 0, 1, 2 end (group 3 runs to the end) and each group's first SH texel
            props.SetVector(SplatShaderIds._SplatGroupEnd, new Vector4(_groupCount[0], _groupCount[0] + _groupCount[1], _groupCount[0] + _groupCount[1] + _groupCount[2], _count));
            props.SetVector(SplatShaderIds._SplatGroupShBase, new Vector4(_groupShBase[0] & 4095, _groupShBase[1] & 4095, _groupShBase[2] & 4095, _groupShBase[3] & 4095));
            props.SetVector(SplatShaderIds._SplatGroupShBaseHi, new Vector4(_groupShBase[0] >> 12, _groupShBase[1] >> 12, _groupShBase[2] >> 12, _groupShBase[3] >> 12));
            props.SetVector(SplatShaderIds._SplatParams, new Vector4(splatScale, opacityScale, QualitySettings.activeColorSpace == ColorSpace.Linear ? 1f : 0f, 0.3f));
            props.SetVector(SplatShaderIds._SplatReveal, RevealSphere); props.SetVector(SplatShaderIds._SplatRevealB, RevealShape);
            _masks.Apply(props);

            props.SetFloat(SplatShaderIds._SplatDebug, debugMode);
            if (_packedData) { props.SetFloat(SplatShaderIds._SplatDiscard, EffectiveDiscardBelowCutoff ? 1f : 0f); BindPackedDebug(props); }
            props.SetFloat(SplatShaderIds._SplatCutoff, AlphaCutoff);
            props.SetFloat(SplatShaderIds._SplatMaxExtent, EffectiveMaxExtent);
            bool aa = antialiasing == SplatAntialiasing.On || (antialiasing == SplatAntialiasing.Auto && _sourceAntialiased);
            props.SetFloat(SplatShaderIds._SplatAntialias, aa ? 1f : 0f);
            int degree = Math.Min(_shDegree, maxShDegree);
            bool shColor = _packedData && degree > 0 && UpdateShColor(st, camera, toWorld, degree);
            ShColorActive = shColor;
            if (_packedData) { SetKeyword("MOHOLO_SHCOLOR", shColor); if (shColor) { props.SetTexture(s_shColorId, st.ShColor); degree = 0; } }
            SetKeyword("MOHOLO_SH1", degree == 1); SetKeyword("MOHOLO_SH2", degree == 2); SetKeyword("MOHOLO_SH3", degree == 3);

            SetLayerOrder(_material);
            var rp = new RenderParams(_material)
            {
                camera = camera,
                layer = gameObject.layer,
                matProps = props,
                worldBounds = WorldBounds(toWorld),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off,
            };
            OffscreenActive = UseOffscreen(camera);
            GraphicsBuffer indices = QuadIndices(_count);
            SetIndexed(_material, indices != null);
            int drawn = mode == SplatSortMode.CpuCounting ? CpuDrawCount(st) : _count;
            if (OffscreenActive) SubmitOffscreen(camera, _material, props, null, drawn * 6, indices);
            else
            {
                RemoveLayerCommand(camera);
                if (indices != null) Graphics.RenderPrimitivesIndexed(rp, MeshTopology.Triangles, indices, drawn * 6);
                else Graphics.RenderPrimitives(rp, MeshTopology.Triangles, drawn * 6, 1);
            }
            SubmitCount++;
        }

        void SetEye(Camera camera, Matrix4x4 toWorld, Vector4 axis)
        {
            _eye = toWorld.inverse.MultiplyPoint3x4(camera.transform.position);
            // world units per data unit along the view, so the limit is a tenth of the near distance in the data's own units
            float scale = new Vector3(axis.x, axis.y, axis.z).magnitude;
            _moveLimit = scale > 1e-12f ? 0.1f * camera.nearClipPlane / scale : 0f;
        }

        /// <summary>Compute view pass + sort + indirect draw of the visible gaussians. Returns false when the pass could not be set up.</summary>
        bool SubmitViewPass(Camera camera, Matrix4x4 toWorld, Vector4 axis, bool bitonic, Texture cpuOrder)
        {
            if (s_viewShader == null) s_viewShader = Resources.Load<Shader>("MoholoSplatViewDraw");
            if (s_viewShader == null || !s_viewShader.isSupported) return false;
            if (_viewMaterial == null) _viewMaterial = new Material(s_viewShader) { name = "Moholo Splat (view pass)", hideFlags = HideFlags.HideAndDontSave };
            if (_gpuSorter == null) _gpuSorter = new GpuDepthSorter();
            _gpuSorter.Algorithm = ActiveSortMode == SplatSortMode.GpuBitonic ? 1 : ActiveSortMode == SplatSortMode.GpuCounting ? 2 : 0; ConfigureSorter(_gpuSorter);
            if (_viewProps == null) _viewProps = new MaterialPropertyBlock();

            // The view records, the sort keys and the draw's index buffer must each fit the device's largest buffer
            // (SplatGpuLimits): past one buffer the records are split (GpuDepthSorter, up to four buffers). Larger scenes require vertex projection.
            Material drawMaterial = _viewMaterial;
            bool stereoView = IsStereo(camera);
            int drawCount = _count;
            int fit = GpuDepthSorter.MaxViewPassGaussians(stereoView ? 2 : 1);
            if (_count > fit)
            {
                bool vertexStage = !NeedsViewPass;
                if (!_viewFitLogged)
                {
                    _viewFitLogged = true;
                    Debug.LogWarning("Moholo Universal Splatting: " + _count + " gaussians need more GPU buffer memory per buffer than this device allows (" +
                        (SplatGpuLimits.MaxBufferBytes >> 20) + " MB): " + (vertexStage ? "they are drawn in the vertex stage instead of the compute view pass." :
                        "the scene cannot be drawn here (never drawn in part: a lower frame rate is acceptable, fewer gaussians is not)."), this);
                }
                return false;   // the vertex stage draws it instead, or nothing: never a part of the scene
            }

            Vector3 c = _localBounds.center, e = _localBounds.extents;
            float mid = c.x * axis.x + c.y * axis.y + c.z * axis.z + axis.w;
            float half = Mathf.Abs(e.x * axis.x) + Mathf.Abs(e.y * axis.y) + Mathf.Abs(e.z * axis.z);
            bool aa = antialiasing == SplatAntialiasing.On || (antialiasing == SplatAntialiasing.Auto && _sourceAntialiased);
            int degree = Math.Min(_shDegree, maxShDegree);
            int dataWidth = _positions != null ? _positions.width : 1;
            // a part of the data: the degree groups are cut at the end (packed order: degree 0, 1, 2, 3)
            int g0 = Math.Min(_groupCount[0], drawCount), g1 = Math.Min(_groupCount[1], drawCount - g0), g2 = Math.Min(_groupCount[2], drawCount - g0 - g1);
            int g3 = Math.Min(_groupCount[3], drawCount - g0 - g1 - g2);
            var v = new GpuDepthSorter.ViewInputs
            {
                DataVersion = _dataVersion,
                Positions = ActivePositions, Scales = _scales, Rotations = _rotations, Colors = _colors, Sh = _sh,
                ShPages = _shPages, ShPageRows = _shPageRows,
                Count = drawCount, DataWidth = dataWidth, MaxShDegree = degree,
                G0 = g0, G1 = g1, G2 = g2, G3 = g3,
                B0 = _groupShBase[0], B1 = _groupShBase[1], B2 = _groupShBase[2], B3 = _groupShBase[3],
                SplatToWorld = toWorld, View = camera.worldToCameraMatrix, Proj = camera.projectionMatrix,
                CamInData = toWorld.inverse.MultiplyPoint3x4(camera.transform.position),
                Layout = new Vector4(dataWidth, 0, Math.Max(1, _shWidth), 0),
                Params = new Vector4(splatScale, opacityScale, QualitySettings.activeColorSpace == ColorSpace.Linear ? 1f : 0f, 0.3f),
                Reveal = RevealSphere, RevealB = RevealShape,
                Masks = _masks, MasksVersion = _masks.Version,
                Screen = new Vector4(camera.pixelWidth, camera.pixelHeight, camera.nearClipPlane, aa ? 1f : 0f),
                Axis = axis, Cull = new Vector4(0f, AlphaCutoff, EffectiveMaxExtent, 0),
                DepthNear = mid - half, DepthFar = mid + half,
            };
            // the work buffers are shared by all cameras: an order is reusable only by the camera that made it
            bool stereo = IsStereo(camera);
            v.Eyes = stereo ? 2 : 1;
            v.NeverSort = cpuOrder != null;
            // stereo stays on the unclustered path until cluster mode has been checked in a headset (the stereo code paths exist)
            bool clustered = !stereo && drawCount == _count && EffectiveClusterCulling && _count >= EffectiveClusterMinGaussians && cpuOrder == null && _clusters != null && _clusters.Count > 0 && !bitonic && _gpuSorter.ClusterModeAvailable;
            v.Sort = cpuOrder == null && (_viewSortedCamera != camera || _viewSortedVersion != _dataVersion || _viewSortedAlgorithm != _gpuSorter.Algorithm ||
                     _gpuSorter.OrderBuffer == null || _viewSortedClustered != clustered || (clustered && !_gpuSorter.HasClusterList) ||
                     !SameKeying(ref v) || (!freezeSort && NeedsResort(_viewSortedAxis, axis, _viewSortedEye)));
            // measurement: the order of the last sort is kept although the content changed (the picture is then wrong where the
            // order changed; the time of the pass without its sort can be read). Only an order made for this camera, this count
            // and this screen is kept, and only after 30 sorts of that kind in a row: an order from before the content or the
            // eye resolution settled does not fit the sorter's buffers and draws nothing.
            bool wanted = v.Sort;
            bool sameShape = _gpuSorter.OrderBuffer != null && _viewSortedCamera == camera && _viewSortedAlgorithm == _gpuSorter.Algorithm &&
                             _keepOrderCount == drawCount && _keepOrderStereo == stereo && _viewSortedClustered == clustered;
            if (!sameShape) _keepOrderSorts = 0;
            if (DebugKeepOrder && wanted && sameShape && _keepOrderSorts >= 30)
            {
                v.Sort = false;
                if (!_keepOrderSaid) { _keepOrderSaid = true; Debug.Log("SPLAT_KEEP_ORDER on: " + drawCount + " gaussians, order kept from frame " + UnityEngine.Time.frameCount); }
            }
            if (v.Sort) { _keepOrderSorts = sameShape ? _keepOrderSorts + 1 : 1; _keepOrderCount = drawCount; _keepOrderStereo = stereo; }
            // the draw shape is chosen on frames that sort (their draw arguments are written then) and kept until the next sort
            if (v.Sort || !_shapeChosen) { _triangles = EffectiveTriangleSplats(clustered); _shapeChosen = true; }
            v.Triangles = _triangles;
            if (clustered)
            {
                v.Clusters = _clusters; v.ClustersVersion = _dataVersion; v.CullA = _cullA; v.CullB = _cullB;
                if (v.Sort)
                {
                    float grow = RevealShape.w > 0.5f ? Mathf.Max(1f, RevealShape.y) : 1f;
                    float sigmaMul = splatScale * grow;
                    SplatClusterCuller.Eye ea, eb;
                    if (stereo)
                    {
                        float ew = SplatXr.EyeWidth(camera), eh = SplatXr.EyeHeight(camera);
                        ea = SplatClusterCuller.MakeEye(camera.GetStereoViewMatrix(Camera.StereoscopicEye.Left), camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left), toWorld, camera.nearClipPlane, ew, eh, sigmaMul, v.Params.w);
                        eb = SplatClusterCuller.MakeEye(camera.GetStereoViewMatrix(Camera.StereoscopicEye.Right), camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right), toWorld, camera.nearClipPlane, ew, eh, sigmaMul, v.Params.w);
                        SplatClusterCuller.Pack(ref eb, _cullB);
                    }
                    else ea = SplatClusterCuller.MakeEye(v.View, v.Proj, toWorld, camera.nearClipPlane, v.Screen.x, v.Screen.y, sigmaMul, v.Params.w);
                    SplatClusterCuller.Pack(ref ea, _cullA);
                    v.CullEyes = stereo ? 2 : 1;
                }
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (stereo)
                {
                    // one set of records per eye; the order (one for both eyes) comes from the head's centre axis
                    var screen = new Vector4(SplatXr.EyeWidth(camera), SplatXr.EyeHeight(camera), camera.nearClipPlane, v.Screen.w);
                    // the kernel handles both eyes in one dispatch: a gaussian's data is read once and projected twice
                    Matrix4x4 worldToData = toWorld.inverse;
                    v.View = camera.GetStereoViewMatrix(Camera.StereoscopicEye.Left); v.Proj = camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left);
                    v.ViewB = camera.GetStereoViewMatrix(Camera.StereoscopicEye.Right); v.ProjB = camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right);
                    v.CamInData = worldToData.MultiplyPoint3x4(v.View.inverse.MultiplyPoint3x4(Vector3.zero));
                    v.CamInDataB = worldToData.MultiplyPoint3x4(v.ViewB.inverse.MultiplyPoint3x4(Vector3.zero));
                    v.Screen = screen; v.Eye = 0; v.BothEyes = true;
                    _gpuSorter.ProjectAndSort(ref v, bitonic);
                }
                else _gpuSorter.ProjectAndSort(ref v, bitonic);
            }
            catch (Exception ex)
            {
                // a buffer the device refused (or any other set-up failure): say so once and leave the view pass for this data,
                // instead of an empty frame every frame
                _viewPassFailed = true;
                Debug.LogError("Moholo Universal Splatting: the compute view pass could not run for " + _count + " gaussians (" + ex.Message + "); " +
                               (NeedsViewPass ? "nothing else can draw this data here." : "the vertex stage draws it instead."), this);
                _gpuSorter.Dispose(); _gpuSorter = null; _viewSortedCamera = null;
                return false;
            }
            if (v.Sort)
            {
                LastSortMilliseconds = sw.Elapsed.TotalMilliseconds;
                SortCount++;
                _viewSortedCamera = camera; _viewSortedAxis = axis; _viewSortedEye = _eye; _viewSortedVersion = _dataVersion; _viewSortedAlgorithm = _gpuSorter.Algorithm;
                _viewSortedClustered = clustered;
                _viewSortedProj = camera.projectionMatrix; _viewSortedScreen = v.Screen; _viewSortedParams = v.Params; _viewSortedCull = v.Cull;
                _viewSortedReveal = v.Reveal; _viewSortedRevealB = v.RevealB;
                _viewSortedMasks = v.MasksVersion;
            }

            _viewProps.SetFloat(SplatShaderIds._SplatCutoff, AlphaCutoff);
            _viewProps.SetFloat(SplatShaderIds._SplatDiscard, EffectiveDiscardBelowCutoff ? 1f : 0f);
            _gpuSorter.BindView(_viewProps, _viewMaterial);
            if (cpuOrder != null) { drawMaterial.EnableKeyword("MOHOLO_ORDER_TEXTURE"); _viewProps.SetTexture(SplatShaderIds._SplatOrder, cpuOrder); }
            else { drawMaterial.DisableKeyword("MOHOLO_ORDER_TEXTURE"); _viewProps.SetBuffer(SplatShaderIds._Order, _gpuSorter.OrderBuffer); }
            _viewProps.SetVector(SplatShaderIds._SplatLayout, new Vector4(drawCount, cpuOrder != null ? cpuOrder.width : 1, 0, 0));
            // the footprint axes are in pixels of the resolution the view pass assumed; the draw must divide by the same numbers
            _viewProps.SetVector(SplatShaderIds._SplatScreen, stereo ? new Vector4(SplatXr.EyeWidth(camera), SplatXr.EyeHeight(camera), 0, 0) : new Vector4(v.Screen.x, v.Screen.y, 0, 0));
            // only a fresh mono sort leaves the visible gaussians as a prefix of the order; with clusters the order holds only
            // gaussians of listed clusters, the counted ones first, on every frame until the next sort
            bool prefix = clustered || (v.Sort && !stereo);
            SetLayerOrder(drawMaterial);
            var rp = new RenderParams(drawMaterial)
            {
                camera = camera, layer = gameObject.layer, matProps = _viewProps, worldBounds = WorldBounds(toWorld),
                shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                lightProbeUsage = LightProbeUsage.Off, reflectionProbeUsage = ReflectionProbeUsage.Off,
            };
            // right after a sort the visible gaussians are a prefix of the order; with a reused order every slot is drawn
            OffscreenActive = UseOffscreen(camera);
            // one triangle per gaussian (GpuDepthSorter.TriangleSplats) or a quad of two
            bool tri = v.Triangles;
            GraphicsBuffer indices = tri ? null : QuadIndices(drawCount);
            SetIndexed(drawMaterial, indices != null);
            if (tri) drawMaterial.EnableKeyword("MOHOLO_TRIANGLE"); else drawMaterial.DisableKeyword("MOHOLO_TRIANGLE");
            int verts = drawCount * (tri ? 3 : 6);
            if (OffscreenActive) SubmitOffscreen(camera, drawMaterial, _viewProps, prefix ? _gpuSorter.DrawArgs : null, verts, indices);
            else
            {
                RemoveLayerCommand(camera);
                for (int rep = 0; rep <= RepeatDraw; rep++)
                {
                    if (indices != null)
                    {
                        if (prefix) Graphics.RenderPrimitivesIndexedIndirect(rp, MeshTopology.Triangles, indices, _gpuSorter.DrawArgs, 1);
                        else Graphics.RenderPrimitivesIndexed(rp, MeshTopology.Triangles, indices, verts);
                    }
                    else if (prefix) Graphics.RenderPrimitivesIndirect(rp, MeshTopology.Triangles, _gpuSorter.DrawArgs, 1);
                    else Graphics.RenderPrimitives(rp, MeshTopology.Triangles, verts, 1);
                }
            }
            SubmitCount++;
            return true;
        }

        // exact comparison (the == operators of vectors and matrices allow a small difference); v.Proj is the camera's own projection here
        bool SameKeying(ref GpuDepthSorter.ViewInputs v)
        {
            return v.Proj.Equals(_viewSortedProj) && v.Screen.Equals(_viewSortedScreen) && v.Params.Equals(_viewSortedParams) && v.Cull.Equals(_viewSortedCull) &&
                   v.Reveal.Equals(_viewSortedReveal) && v.RevealB.Equals(_viewSortedRevealB) && v.MasksVersion == _viewSortedMasks;
        }

        /// <summary>Sorts on the GPU when the view direction changed. Returns false when no order exists yet.</summary>
        bool UpdateGpuSort(CameraState st, Vector4 axis, bool bitonic)
        {
            int w = _positions.width, h = _positions.height;
            if (st.GpuOrder == null || st.GpuOrder.width != w || st.GpuOrder.height != h || !st.GpuOrder.IsCreated())
            {
                if (st.GpuOrder != null) { st.GpuOrder.Release(); Release(st.GpuOrder); }
                st.GpuOrder = GpuDepthSorter.CreateOrderTexture(w, h);
                st.GpuHasOrder = false;
            }
            bool changed = !st.GpuHasOrder || st.DataVersionGpu != _dataVersion || (!freezeSort && NeedsResort(st.SortedAxisGpu, axis, st.SortedEyeGpu));
            if (!changed) return true;
            if (_gpuSorter == null) _gpuSorter = new GpuDepthSorter();
            _gpuSorter.Algorithm = ActiveSortMode == SplatSortMode.GpuBitonic ? 1 : ActiveSortMode == SplatSortMode.GpuCounting ? 2 : 0; ConfigureSorter(_gpuSorter);
            // conservative depth range from the corners of the bounds
            Vector3 c = _localBounds.center, e = _localBounds.extents;
            float mid = c.x * axis.x + c.y * axis.y + c.z * axis.z + axis.w;
            float half = Mathf.Abs(e.x * axis.x) + Mathf.Abs(e.y * axis.y) + Mathf.Abs(e.z * axis.z);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _gpuSorter.Sort(ActivePositions, _count, w, axis, mid - half, mid + half, st.GpuOrder, bitonic);
            LastSortMilliseconds = sw.Elapsed.TotalMilliseconds; // submission time only: the GPU runs the sort inside the frame
            st.SortedAxisGpu = axis; st.SortedEyeGpu = _eye; st.DataVersionGpu = _dataVersion; st.GpuHasOrder = true;
            SortCount++;
            return true;
        }

        void SetKeyword(string name, bool on)
        {
            if (on) _material.EnableKeyword(name); else _material.DisableKeyword(name);
        }

        Bounds WorldBounds(Matrix4x4 toWorld)
        {
            Vector3 c = _localBounds.center, e = _localBounds.extents + Vector3.one * 0.5f;
            Vector3 wc = toWorld.MultiplyPoint3x4(c);
            Vector3 we = new Vector3(
                Mathf.Abs(toWorld.m00) * e.x + Mathf.Abs(toWorld.m01) * e.y + Mathf.Abs(toWorld.m02) * e.z,
                Mathf.Abs(toWorld.m10) * e.x + Mathf.Abs(toWorld.m11) * e.y + Mathf.Abs(toWorld.m12) * e.z,
                Mathf.Abs(toWorld.m20) * e.x + Mathf.Abs(toWorld.m21) * e.y + Mathf.Abs(toWorld.m22) * e.z);
            return new Bounds(wc, we * 2f);
        }

        void EnsureOrderStorage(CameraState st)
        {
            int w = DataTexWidth, h = DataTexHeight;
            if (st.Order == null || st.Order.width != w || st.Order.height != h)
            {
                Release(st.Order);
                st.Order = NewTexture(w, h, TextureFormat.RFloat, "Splat Order");
                st.Front = new float[w * h];
                st.Back = new float[w * h];
            }
        }

        static bool ThreadsAvailable
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#else
                return true;
#endif
            }
        }

        void UpdateSort(CameraState st, Vector4 axis)
        {
            // a finished background sort becomes the visible order
            if (st.Pending != null && st.Pending.IsCompleted)
            {
                bool ok = st.Pending.Status == TaskStatus.RanToCompletion;
                if (!ok && st.Pending.Exception != null && !_sortFaultLogged)
                {
                    _sortFaultLogged = true;
                    Debug.LogError("Moholo Universal Splatting: the depth sort failed: " + st.Pending.Exception.GetBaseException().Message, this);
                }
                st.Pending = null;
                if (ok) Present(st);
            }
            if (st.Sorter.InProgress)
            {
                // no threads on this platform: the sort advances a few milliseconds per frame
                if (!st.Sorter.Step(EffectiveSlicedSortBudgetMs)) return;
                st.LastSortMs = (Time.realtimeSinceStartupAsDouble - st.SliceStart) * 1000.0;
                Present(st);
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            // browser: large scenes are ordered by a web worker; the previous order stays on screen until the answer comes
            bool workerWanted = threadedSort && st.HasOrder && _count >= SlicedSortMinCount && st.WebSort >= 0 && !st.Sorter.InProgress;
            if (st.WebPending && !workerWanted)
            {
                // the settings no longer ask for the worker: let its answer go instead of waiting for it forever
                st.WebPending = false; st.WebDrop = false;
                if (st.WebSort > 0) { WebSortWorker.Destroy(st.WebSort); st.WebSort = 0; st.WebPositionsVersion = -1; }
            }
            if (workerWanted)
            {
                if (st.WebSort == 0) { st.WebSort = WebSortWorker.Create(); if (st.WebSort == 0) st.WebSort = -1; }
                if (st.WebSort > 0)
                {
                    if (st.WebPending)
                    {
                        // the order goes straight into the texture when the browser lets us; an answer that is no longer wanted
                        // (a blocking sort replaced it) is taken through the arrays and dropped
                        bool direct = !st.WebDrop && EffectiveWebDirectUpload;
                        int got = direct ? WebSortWorker.PollToTexture(st.WebSort, st.Order, _count) : 3;
                        if (got == 3) { direct = false; got = WebSortWorker.Poll(st.WebSort, st.Back, _count); }
                        if (got == 0) return;
                        st.WebPending = false;
                        if (got < 0) { WebSortWorker.Destroy(st.WebSort); st.WebSort = -1; }
                        else if (got == 1 && !st.WebDrop)
                        {
                            st.LastSortMs = WebSortWorker.Milliseconds(st.WebSort);
                            st.NextDrawCount = WebSortWorker.Visible(st.WebSort);
                            if (direct) Presented(st); else Present(st);
                        }
                        st.WebDrop = false;
                    }
                    if (st.WebSort > 0)
                    {
                        bool stale = st.SortedVersion != _dataVersion || (!freezeSort && NeedsResort(st.SortedAxis, axis, st.SortedEye)) || WebCullViewChanged(st);
                        if (!stale) return;
                        if (st.WebPositionsVersion != _dataVersion) { WebSortWorker.SetPositions(st.WebSort, _cpuPositions, _count); WebSortWorker.SetClusters(st.WebSort, WebCullClusters); st.WebPositionsVersion = _dataVersion; }
                        st.RequestedAxis = axis; st.RequestedEye = _eye; st.RequestedVersion = _dataVersion;
                        if (WebSortRequest(st, axis, sortBits)) { st.WebPending = true; return; }
                        // the worker took no request although none is out: it has failed; fall back to the sort below for good
                        WebSortWorker.Destroy(st.WebSort); st.WebSort = -1;
                    }
                }
            }
#endif
            bool changed = !st.HasOrder || st.SortedVersion != _dataVersion || (!freezeSort && NeedsResort(st.SortedAxis, axis, st.SortedEye));
            if (!changed || st.Pending != null) return;

            float[] positions = _cpuPositions; int count = _count; int bits = sortBits;
            float[] target = st.Back; DepthSorter sorter = st.Sorter; sorter.Threads = EffectiveSortThreads;
            st.RequestedAxis = axis; st.RequestedEye = _eye; st.RequestedVersion = _dataVersion; st.NextDrawCount = count;
            if (threadedSort && ThreadsAvailable && st.HasOrder)
            {
#if UNITY_EDITOR
                // edit mode renders on demand: make sure a frame comes after the sort lands
                if (!Application.isPlaying) UnityEditor.EditorApplication.delayCall += UnityEditor.SceneView.RepaintAll;
#endif
                st.Pending = Task.Run(() =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    sorter.Sort(positions, count, axis.x, axis.y, axis.z, axis.w, target, bits);
                    st.LastSortMs = sw.Elapsed.TotalMilliseconds;
                });
            }
            else if (threadedSort && st.HasOrder && count >= SlicedSortMinCount)
            {
                st.SliceStart = Time.realtimeSinceStartupAsDouble;
                sorter.Begin(positions, count, axis.x, axis.y, axis.z, axis.w, target, bits);
            }
            else
            {
                // first order for this camera, or a small scene on a platform without threads: sort now
                var sw = System.Diagnostics.Stopwatch.StartNew();
                sorter.Sort(positions, count, axis.x, axis.y, axis.z, axis.w, target, bits);
                st.LastSortMs = sw.Elapsed.TotalMilliseconds;
                Present(st);
            }
        }

        /// <summary>Global override of webDirectUpload = Auto (browser builds; test harness, -webDirect). Null = the platform table.</summary>
        public static bool? WebDirectUpload;

        void Present(CameraState st)
        {
            float[] t = st.Front; st.Front = st.Back; st.Back = t;
            st.Order.SetPixelData(st.Front, 0);
            st.Order.Apply(false, false);
            Presented(st);
        }

        /// <summary>The order texture now shows the order that was requested last.</summary>
        void Presented(CameraState st)
        {
            st.SortedAxis = st.RequestedAxis; st.SortedEye = st.RequestedEye; st.SortedVersion = st.RequestedVersion; st.DrawCount = st.NextDrawCount;
            st.HasOrder = true;
            LastSortMilliseconds = st.LastSortMs;
            SortCount++;
#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.SceneView.RepaintAll();
#endif
        }

        /// <summary>Global override of resortOnMove = Auto (test harness, -resortOnMove). Null = the platform table (on).</summary>
        public static bool? ResortOnMove;

        /// <summary>
        /// True when an order made for another view is no longer good for this one. Turning the view reorders gaussians.
        /// So does moving it, since the depth keys are relative to the camera: gaussians that were behind it or far away
        /// when the order was made have coarse or shared keys, and on the GPU-sorted path gaussians that were outside the
        /// picture have no place in the order at all. A move of a small fraction of the near distance is tolerated.
        /// </summary>
        bool NeedsResort(Vector4 sorted, Vector4 now, Vector3 sortedEye)
        {
            var a = new Vector3(sorted.x, sorted.y, sorted.z); var b = new Vector3(now.x, now.y, now.z);
            float la = a.magnitude, lb = b.magnitude;
            if (la < 1e-12f || lb < 1e-12f) return true;
            if (Vector3.Dot(a, b) / (la * lb) < 0.999995f) return true;
            return EffectiveResortOnMove && (_eye - sortedEye).sqrMagnitude > _moveLimit * _moveLimit;
        }

        /// <summary>How the CPU order is produced on this platform right now: "thread", "worker" or "worker+direct" (browser), "slices" or "blocking". For diagnostics.</summary>
        public string CpuSortPath
        {
            get
            {
                foreach (var kv in _cameras) if (kv.Value.WebSort > 0) return EffectiveWebDirectUpload ? "worker+direct" : "worker";
                if (threadedSort && ThreadsAvailable) return "thread";
                return threadedSort && _count >= SlicedSortMinCount ? "slices" : "blocking";
            }
        }

        /// <summary>True while a camera's order is being produced in the background (a thread, time slices or a browser worker).</summary>
        public bool SortInProgress
        {
            get
            {
                foreach (var kv in _cameras)
                {
                    CameraState st = kv.Value;
                    if ((st.Pending != null && !st.Pending.IsCompleted) || st.Sorter.InProgress || st.WebPending) return true;
                }
                return false;
            }
        }

        /// <summary>For tests: the centres in packed order (three floats each) that the CPU sort orders; the order texture indexes these.</summary>
        public float[] CpuSortPositions { get { return _cpuPositions; } }

        /// <summary>For tests: the order texture a camera is drawn with on the CPU-sorted path (null on the GPU-sorted paths), and the view axis that order was made for.</summary>
        public Texture CpuOrderTexture(Camera camera, out Vector4 sortedAxis)
        {
            CameraState st; sortedAxis = default(Vector4);
            if (camera == null || !_cameras.TryGetValue(camera, out st) || !st.HasOrder) return null;
            sortedAxis = st.SortedAxis;
            return st.Order;
        }

        /// <summary>Blocks until every camera that has drawn this renderer shows an order for its current view. For captures and tests.</summary>
        public void FinishSorts()
        {
            foreach (var kv in _cameras)
            {
                var st = kv.Value;
                if (st.Pending != null) { try { st.Pending.Wait(); } catch (AggregateException) { } }
                if (st.Sorter.InProgress) { st.Sorter.Step(double.MaxValue); Present(st); }
#if UNITY_WEBGL && !UNITY_EDITOR
                if (st.WebPending && st.Order != null && _cpuPositions != null)
                {
                    // a worker cannot be waited for: order the requested view here, and let the worker's answer go
                    Vector4 a = st.RequestedAxis;
                    st.Sorter.Sort(_cpuPositions, _count, a.x, a.y, a.z, a.w, st.Back, sortBits);
                    st.WebDrop = true; st.NextDrawCount = _count;
                    Present(st);
                }
#endif
            }
        }

        void OnDrawGizmosSelected()
        {
            if (!HasData) return;
            Gizmos.matrix = SplatToWorld;
            Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.6f);
            Gizmos.DrawWireCube(_localBounds.center, _localBounds.size);
        }
    }
}
