// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Networking;
using Moholo.UniversalGaussianSplatting.Codecs;

namespace Moholo.UniversalGaussianSplatting
{
    public enum SplatPlayerStatus { Idle, Loading, Ready, Playing, Paused, Error }

    /// <summary>How a scene appears once it is loaded.</summary>
    public enum SplatLoadEffect
    {
        /// <summary>It is simply there.</summary>
        None = 0,
        /// <summary>Everything fades in.</summary>
        Fade = 1,
        /// <summary>Everything fades in while growing to size.</summary>
        Grow = 2,
        /// <summary>The scene builds outward from the camera behind a soft edge.</summary>
        RevealFromCamera = 3,
        /// <summary>The scene builds outward from its own centre behind a soft edge.</summary>
        RevealFromCentre = 4,
    }

    /// <summary>
    /// Opens a gaussian-splat file or URL (format auto-detected) and feeds a UniversalGaussianRenderer.
    /// Drop it on a GameObject, set Source, done. Runs in edit mode too, so a scene shows its splats without playing.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(UniversalGaussianRenderer))]
    [AddComponentMenu("Moholo/Universal Gaussian Splatting")]
    public sealed class UniversalGaussianSplatting : MonoBehaviour
    {
        [Tooltip("An imported splat asset. When set, it is used instead of Source.")]
        public GaussianSplatAsset asset;
        [Tooltip("File path, path relative to StreamingAssets, or http(s) URL. Any supported format.")]
        public string source = "";
        [Tooltip("Open the source when the component is enabled.")]
        public bool openOnEnable = true;
        [Tooltip("Start playing animated sources as soon as they are open.")]
        public bool autoPlay = true;
        [Tooltip("Start again at the first frame when an animated source reaches its end.")]
        public bool loop = true;
        [Tooltip("Edit mode (not playing): off = an animated source shows its first frame and stands still, nothing more is read; on = it plays in the Scene view as it does in Play mode.")]
        public bool previewInEditor;
        [Tooltip("Clips: while the masks (Splat Mask) stand still, the gaussians they remove are dropped right after decoding, before packing, upload and sorting. A moving mask is applied when drawing only.")]
        public bool maskDiscard = true;
        [Tooltip("Still scenes: leave out the gaussians the masks remove when the scene is loaded (less memory, less to sort and draw). For masks that do not move afterwards: what was left out comes back only when the scene is opened again.")]
        public bool bakeMasksAtLoad;
        [Tooltip("How a scene appears once it is loaded. Fade: everything fades in. Grow: everything fades in while growing to size. Reveal: the scene builds outward from the camera (or from its own centre) behind a soft edge. None: it is simply there.")]
        public SplatLoadEffect loadEffect = SplatLoadEffect.None;
        [Tooltip("Length of the load-in effect in seconds.")]
        [Min(0.05f)] public float loadEffectSeconds = 2.5f;
        [Tooltip("Kept for compatibility. Streamed scenes with levels of detail draw every leaf at the level its authored distance gives; this number changes nothing. Scenes without levels are always loaded whole.")]
        public int maxGaussians = 0;
        [Tooltip("Authored level-of-detail distances for a streamed scene (lod-meta.json), in the scene's own units, ascending: nearer than the first = finest level, nearer than the second = next level, ... An author setting, fixed for the scene: never changed by frame rate or memory. Empty = the file's 'lodDistances', else the default (a twentieth of the scene's largest side, doubling per level).")]
        public float[] lodDistances = new float[0];
        [Tooltip("The camera whose position decides what a streamed scene loads. Empty = the main camera.")]
        public Camera viewCamera;
        [Tooltip("SH bands of a gaussian whose coefficients are all at most this large are not evaluated. 0 skips only bands that are exactly zero (the image is unchanged). A small value such as 0.01 trades a little view-dependent colour for speed. Negative turns the check off.")]
        public float shBandTolerance = 0f;

        [Serializable] public sealed class StatusEvent : UnityEvent<SplatPlayerStatus> { }
        [Serializable] public sealed class ErrorEvent : UnityEvent<string> { }
        [Tooltip("Called when a source has opened and its first frame is shown.")]
        public UnityEvent onOpened = new UnityEvent();
        [Tooltip("Called with the message when a source cannot be opened or read.")]
        public ErrorEvent onError = new ErrorEvent();
        [Tooltip("Called with the new state whenever it changes (Idle, Loading, Ready, Playing, Paused, Error).")]
        public StatusEvent onStatusChanged = new StatusEvent();

        IGaussianSource _source;
        UniversalGaussianRenderer _renderer;
        int _generation;
        double _time;
        int _shownFrame = -1;
        SplatPlayerStatus _status = SplatPlayerStatus.Idle;

        /// <summary>
        /// Set by code that draws this clip between its frames (motion at display time): the clip then needs the display's own
        /// frame rate, and the frame rate cap of <see cref="SplatClipFrameRate"/> is off while it plays.
        /// </summary>
        [NonSerialized] public bool needsDisplayRate;
        public SplatPlayerStatus Status { get { return _status; } }
        /// <summary>The last error, written for the person who opened the file. Empty when there is none.</summary>
        public string Error { get; private set; } = "";
        /// <summary>Description of the open source, or null.</summary>
        public GaussianSourceInfo Info { get { return _source != null ? _source.Info : null; } }
        /// <summary>The open source, or null. For tools that need the decoded data itself; the player keeps ownership.</summary>
        public IGaussianSource Source { get { return _source; } }
        public int Count { get { return Renderer.Count; } }
        public int Frame { get { return ExternalFrame != null ? Math.Max(0, ExternalFrame()) : Math.Max(0, _shownFrame); } }
        public double Time { get { return ExternalTime != null ? ExternalTime() : _time; } }
        /// <summary>
        /// Set by a format module that shows this player's source by its own means (its own clock and draw path) while it does
        /// so: <see cref="Frame"/> and <see cref="Time"/> then report what is on screen. Null (the default): the player's own.
        /// </summary>
        [NonSerialized] public Func<int> ExternalFrame;
        [NonSerialized] public Func<double> ExternalTime;
        /// <summary>Bytes read for the current source.</summary>
        public long Bytes { get; private set; }
        /// <summary>Milliseconds spent decoding the current source.</summary>
        public double LoadMilliseconds { get; private set; }

        public UniversalGaussianRenderer Renderer
        {
            get
            {
                if (_renderer == null)
                {
                    _renderer = GetComponent<UniversalGaussianRenderer>();
                    if (_renderer == null) _renderer = gameObject.AddComponent<UniversalGaussianRenderer>();
                    // one component for the person using it: the renderer's settings are drawn in this component's inspector
                    _renderer.hideFlags |= HideFlags.HideInInspector;
                }
                return _renderer;
            }
        }

        void OnEnable()
        {
            // the renderer frees its GPU data when it is disabled in the editor: a source that was open has to be opened again
            bool lost = _status != SplatPlayerStatus.Idle && _status != SplatPlayerStatus.Loading && _status != SplatPlayerStatus.Error && !Renderer.HasData;
            if (lost) { Reopen(); return; }
            if (!openOnEnable || _status != SplatPlayerStatus.Idle) return;
            if (asset != null) Open(asset);
            else if (!string.IsNullOrEmpty(source)) Open(source);
        }

        /// <summary>Opens an imported asset.</summary>
        public void Open(GaussianSplatAsset splatAsset)
        {
            if (splatAsset == null || splatAsset.Data == null || splatAsset.Data.Length == 0) { Close(); Fail("The splat asset is empty."); return; }
            asset = splatAsset;
            string keep = source;
            Open(splatAsset.FileName, splatAsset.Data);
            source = keep;
        }

        /// <summary>Opens whatever the component is set to (asset first, then source). For the inspector's reload button.</summary>
        public void Reopen()
        {
            if (asset != null) Open(asset);
            else Open(source);
        }

        void OnDisable()
        {
#if UNITY_EDITOR
            StopEditorPump();
#endif
            // a download in progress is a coroutine and dies with the component: do not stay "Loading" forever
            if (_status == SplatPlayerStatus.Loading && _work == null) Close();
        }

        void OnDestroy() {
#if UNITY_EDITOR
            StopEditorPump();
#endif
            if (_lowMemoryHooked) { Application.lowMemory -= OnLowMemory; _lowMemoryHooked = false; } Close(); ReleaseDownload(); }

        void SetStatus(SplatPlayerStatus s)
        {
            if (_status == s) return;
            _status = s;
            if (onStatusChanged != null) onStatusChanged.Invoke(s);
        }

        void Fail(string message)
        {
            Error = message ?? "Unknown error.";
            Debug.LogError("Moholo Universal Splatting: " + Error, this);
            SetStatus(SplatPlayerStatus.Error);
            if (onError != null) onError.Invoke(Error);
        }

        /// <summary>Closes the current source and frees its memory.</summary>
        public void Close()
        {
            _generation++;
            _loadMasks = bakeMasksAtLoad ? MasksNow() : null; MaskedAtLoad = 0; _cpuMasks = null; _shownStamp = 0; _masksSeen = -1; _staleFrames = false;
            if (_source != null) { try { _source.Dispose(); } catch (Exception) { } _source = null; }
            if (_work == null) ReleaseDownload(); // a decode still running reads it; the next open releases it
            if (_renderer != null) _renderer.Clear();
            _positionBounds = null;
            _viewShown = null; _viewPackShown = null; _viewPackSpare = null; _viewWork = null;
            _shownFrame = -1; _time = 0; Bytes = 0; Error = ""; FramesShown = 0; FramesDropped = 0; _statDecoded = 0; _statDiscarded = 0; _statDecodeTicks = 0; _ahead.Clear();
            SetStatus(SplatPlayerStatus.Idle);
        }

        /// <summary>Opens a file path, StreamingAssets-relative path or URL.</summary>
        public void Open(string pathOrUrl)
        {
            Close();
            source = pathOrUrl ?? "";
            if (string.IsNullOrEmpty(source)) { Fail("No source set."); return; }
            SetStatus(SplatPlayerStatus.Loading);
            int gen = _generation;
            string resolved = Resolve(source);
            if (IsPackedStreamedScene(resolved))
            {
                // a streamed scene inside the app package (Android StreamingAssets): copied out once, then read from disk
                if (Application.isPlaying) StartCoroutine(UnpackStreamedScene(resolved, gen));
                else Fail("A streamed scene inside the app package opens in play mode only.");
                return;
            }
            Func<string, SplatLoadOptions, IGaussianSource> opener = IsUrl(resolved) ? SplatUrlOpeners.Find(resolved) : null;
            if (opener != null)
            {
                // a streamed source: opened from the URL directly, never downloaded whole
                int maxSh = Renderer.maxShDegree;
                RunWorker(() =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    IGaussianSource src = opener(resolved, new SplatLoadOptions { MaxShDegree = maxSh });
                    if (src == null) throw new SplatFormatException("Could not open '" + resolved + "'.");
                    try { Prepared pr = PrepareFirstFrame(src); pr.Ms = sw.Elapsed.TotalMilliseconds; return pr; }
                    catch (Exception) { src.Dispose(); throw; }
                }, gen, false); // a network open: in edit mode the editor keeps running while it loads
            }
            else if (IsUrl(resolved))
            {
                if (Application.isPlaying) StartCoroutine(Download(resolved, gen));
#if UNITY_EDITOR
                else StartEditorRoutine(Download(resolved, gen));
#endif
            }
            else OpenFileAsync(resolved, gen);
        }

        /// <summary>Opens bytes already in memory. <paramref name="fileName"/> helps detection of headerless formats.</summary>
        public void Open(string fileName, byte[] data)
        {
            Close();
            SetStatus(SplatPlayerStatus.Loading);
            Bytes = data != null ? data.Length : 0;
            DecodeAsync(new MemorySplatStorage(fileName ?? "", data), _generation);
        }

        /// <summary>Uses a source created by the caller (an optional module, a procedural source).</summary>
        public void Open(IGaussianSource opened)
        {
            Close();
            if (opened == null) { Fail("No source."); return; }
            SetStatus(SplatPlayerStatus.Loading);
            int gen = _generation;
            RunWorker(() => PrepareFirstFrame(opened), gen);
        }

        public void Play() { if (_source != null && _status != SplatPlayerStatus.Error && _status != SplatPlayerStatus.Loading) SetStatus(SplatPlayerStatus.Playing); }
        public void Pause() { if (_status == SplatPlayerStatus.Playing) SetStatus(SplatPlayerStatus.Paused); }
        public void Stop()
        {
            if (_source == null) return;
            if (_status == SplatPlayerStatus.Playing || _status == SplatPlayerStatus.Paused) SetStatus(SplatPlayerStatus.Ready);
            Seek(0); // after the status change, so the first frame is put on screen
        }
        public void Seek(double seconds)
        {
            _time = Math.Max(0, seconds);
            if (_source != null && _source.Info.IsAnimated && _status != SplatPlayerStatus.Playing) ShowCurrentFrameNow();
        }

        static bool IsUrl(string s)
        {
            return s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                   s.StartsWith("jar:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
        }

        static string Resolve(string s)
        {
            if (IsUrl(s) || Path.IsPathRooted(s)) return s;
            if (File.Exists(s) || Directory.Exists(s)) return s;
            // relative: StreamingAssets (a URL on Android and the web)
            string sa = Application.streamingAssetsPath;
            return sa.Contains("://") ? sa + "/" + s : Path.Combine(sa, s);
        }

        IGaussianDeformer _deformer;

        /// <summary>
        /// Installs (or with null removes) a stage that moves gaussians between the source and the
        /// renderer, for example a rig supplied by an optional module. It runs on the decode worker
        /// for every frame shown; call Reopen or Seek to apply it to a still source.
        /// </summary>
        public void SetDeformer(IGaussianDeformer deformer)
        {
            _deformer = deformer;
        }

        /// <summary>Runs the deformer, if any, and returns the frame to draw.</summary>
        GaussianFrame Deformed(GaussianFrame input, double time)
        {
            IGaussianDeformer d = _deformer;
            if (d == null) return input;
            // frames are prepared in parallel and stay alive until shown, so each gets its own output
            GaussianFrame o = new GaussianFrame(input.Count, input.ShDegree);
            // the deformer may leave attributes it does not move untouched: start from the source values
            Array.Copy(input.Positions, o.Positions, input.Count * 3); Array.Copy(input.Scales, o.Scales, input.Count * 3);
            Array.Copy(input.Rotations, o.Rotations, input.Count * 4); Array.Copy(input.Opacities, o.Opacities, input.Count);
            Array.Copy(input.ShDc, o.ShDc, input.Count * 3);
            if (input.ShRest != null) Array.Copy(input.ShRest, o.ShRest, input.ShRest.Length);
            o.ShDegrees = input.ShDegrees; // a deformer moves gaussians; which colour bands each one has is unchanged
            d.Deform(input, time, o);
            o.Sanitize();
            return o;
        }

        sealed class Prepared
        {
            public IGaussianSource Source; public GaussianFrame Frame; public SplatPacking Packing; public double Ms;
            /// <summary>Version of the masks whose removed gaussians were dropped from this frame (0 = none dropped).</summary>
            public int MaskStamp;
            public float[] PositionBounds;
        }

        Prepared PrepareFirstFrame(IGaussianSource src)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool still = !src.Info.IsAnimated && !(src is IViewDependentSource);
            var direct = src as IDirectPackSource;
            SplatPacking p; GaussianFrame f;
            SplatMaskSet bake = still ? _loadMasks : null;
            if (direct != null && still && _deformer == null && bake == null)
            {
                // the source writes the packing itself: the frame of a large scene is never built (only its centres)
                p = UniversalGaussianRenderer.Pack(direct, src.Info.MaxCount, _maxTextureSize, _maxSh, _bandTolerance >= 0f ? _bandTolerance : -1f, _viewPassOk, out f);
            }
            else
            {
                f = Deformed(src.OpenFrame(0), 0);
                // masks baked in at load: what they remove never reaches the packing (the soft edge is still applied when drawing)
                if (bake != null) { int before = f.Count; f = bake.Filter(f, false); MaskedAtLoad = before - f.Count; }
                // A still scene is looked at once: find the gaussians whose higher SH bands are empty, so the renderer skips them.
                // (A moving source says so itself through GaussianFrame.ShDegrees; scanning every frame would cost more than it saves.)
                // The result goes to the packing only: the frame stays what the source delivered.
                byte[] detected = f.ShDegrees == null && still && _bandTolerance >= 0f ? f.DetectShDegrees(_bandTolerance) : null;
                // a still scene is packed in spatial order, so that whole groups of gaussians outside the view can be skipped
                p = UniversalGaussianRenderer.Pack(f, _maxTextureSize, _maxSh, null, true, detected, _viewPassOk, still);
            }
            // a still scene is uploaded once: the renderer need not keep a copy it could write again
            p.UploadOnce = still;
            return new Prepared { Source = src, Frame = f, Packing = p, Ms = sw.Elapsed.TotalMilliseconds };
        }

        int _maxTextureSize = 8192, _maxSh = 3;
        bool _viewPassOk;
        /// <summary>A still scene whose packing is larger than this (bytes) has its memory collected right after the upload.</summary>
        public static long LargeUploadBytes = 256L << 20;
        float _bandTolerance;

        void OpenFileAsync(string path, int gen)
        {
            RunWorker(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long t = SplatLoadProfile.Now;
                var storage = new FileSplatStorage(path);
                IGaussianSource src = SplatLoaderRegistry.Open(storage, new SplatLoadOptions { MaxShDegree = _maxSh });
                SplatLoadProfile.Mark(SplatLoadProfile.Stage.Open, t);
                try
                {
                    Prepared pr = PrepareFirstFrame(src);
                    pr.Ms = sw.Elapsed.TotalMilliseconds;
                    return pr;
                }
                catch (Exception) { src.Dispose(); throw; }
            }, gen);
            try { if (File.Exists(path)) Bytes = new FileInfo(path).Length; } catch (Exception) { }
        }

        void DecodeAsync(ISplatStorage storage, int gen)
        {
            RunWorker(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long t = SplatLoadProfile.Now;
                IGaussianSource src = SplatLoaderRegistry.Open(storage, new SplatLoadOptions { MaxShDegree = _maxSh });
                SplatLoadProfile.Mark(SplatLoadProfile.Stage.Open, t);
                try
                {
                    Prepared pr = PrepareFirstFrame(src);
                    pr.Ms = sw.Elapsed.TotalMilliseconds;
                    return pr;
                }
                catch (Exception) { src.Dispose(); throw; }
            }, gen);
        }

        Task<Prepared> _work; int _workGen;

        void RunWorker(Func<Prepared> body, int gen, bool waitInEditMode = true)
        {
            SplatLoadProfile.Reset();
            _maxTextureSize = SystemInfo.maxTextureSize;
            _maxSh = Renderer.maxShDegree;
            _viewPassOk = GpuDepthSorter.ViewPassSupported && GpuDepthSorter.Supported;
            _bandTolerance = shBandTolerance;
            if (_work != null)
            {
                // an earlier open is still running: nobody will collect its result, so it cleans up after itself
                _work.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result != null) { try { t.Result.Source.Dispose(); } catch (Exception) { } } });
                _work = null;
            }
            _workGen = gen;
#if UNITY_WEBGL && !UNITY_EDITOR
            // no threads on the web player: decode inline
            var tcs = new TaskCompletionSource<Prepared>();
            try { tcs.SetResult(body()); } catch (Exception e) { tcs.SetException(e); }
            _work = tcs.Task;
#else
            _work = Task.Run(body);
#endif
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                // edit mode has no steady Update: a local decode finishes here so the scene view shows the result at once;
                // a network open is collected by the editor pump instead, so the editor does not freeze while it loads
                if (waitInEditMode) { try { _work.Wait(); } catch (AggregateException) { } PollWork(); }
                else EnsureEditorPump();
            }
#endif
        }

        void PollWork()
        {
            if (_work == null || !_work.IsCompleted) return;
            Task<Prepared> w = _work; _work = null;
            if (_workGen != _generation)
            {
                if (w.Status == TaskStatus.RanToCompletion && w.Result != null) w.Result.Source.Dispose();
                return;
            }
            if (w.IsFaulted)
            {
                Exception e = w.Exception != null ? w.Exception.GetBaseException() : null;
                Fail(e is SplatFormatException ? e.Message : "Could not open '" + source + "': " + (e != null ? e.Message : "unknown error"));
                return;
            }
            Prepared pr = w.Result;
            long tu = SplatLoadProfile.Now;
            try
            {
                Renderer.SourceAntialiased = pr.Source.Info.Antialiased;
                Renderer.SetData(pr.Packing, pr.Frame);
                if (pr.Source is IPositionOnlySource && _deformer == null && !(pr.Source is IViewDependentSource))
                    Renderer.EnablePositionStream(pr.Frame);
                tu = SplatLoadProfile.Mark(SplatLoadProfile.Stage.Upload, tu);
            }
            catch (Exception e)
            {
                pr.Source.Dispose();
                Fail("Could not upload '" + source + "' to the GPU: " + e.Message);
                return;
            }
            _positionBounds = pr.Source is IPositionOnlySource
                ? new System.Runtime.CompilerServices.ConditionalWeakTable<float[], float[]>() : null;
            _source = pr.Source; _shownFrame = 0; LoadMilliseconds = pr.Ms; Error = "";
            if (_download != null) _download.ReleaseIfCopied();
            // the packing is kept only where a later one may reuse its arrays (streamed scenes); a still scene's goes now
            _viewShown = pr.Frame; _viewPackShown = pr.Source is IViewDependentSource ? pr.Packing : null; _viewPackSpare = null; _viewWork = null; _lowMemoryCut = 1;
            if (pr.Packing.UploadOnce && (long)pr.Packing.Count * (pr.Packing.ShDegree > 0 ? 112 : 16) > LargeUploadBytes)
            {
                // the packing of a large still scene is on the GPU now: give its memory back at once instead of whenever a later
                // allocation happens to collect it (gigabytes, which the managed heap otherwise keeps)
                pr.Packing = null; pr = null; w = null;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                SplatLoadProfile.Mark(SplatLoadProfile.Stage.Collect, tu);
            }
            StartLoadEffect();
#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.SceneView.RepaintAll();
#endif
            // outside Play mode an animated source stands on its first frame unless the preview is switched on
            SetStatus(_source.Info.IsAnimated && autoPlay && (Application.isPlaying || previewInEditor) ? SplatPlayerStatus.Playing : SplatPlayerStatus.Ready);
            if (onOpened != null) onOpened.Invoke();
        }

        // the downloaded bytes of the open source, read where the download put them (see DownloadSplatStorage)
        DownloadSplatStorage _download;

        void ReleaseDownload()
        {
            if (_download != null) { _download.Dispose(); _download = null; }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int MoholoFetchStart(string url);
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int MoholoFetchState(int id);
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern double MoholoFetchLength(int id);
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int MoholoFetchRead(int id, IntPtr dst);
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern void MoholoFetchFree(int id);

        /// <summary>Browser: the file straight into an array of its exact size (null = not possible, use the engine's download).</summary>
        IEnumerator FetchExact(string url, int gen, Action<byte[]> done)
        {
            int id = MoholoFetchStart(url);
            if (id <= 0) { done(null); yield break; }
            try
            {
                int st;
                while ((st = MoholoFetchState(id)) == 0) yield return null;
                double len = MoholoFetchLength(id);
                if (st != 1 || gen != _generation || !(len >= 0) || len > int.MaxValue - 64) { done(null); yield break; }
                var buf = new byte[(long)len];
                var pin = System.Runtime.InteropServices.GCHandle.Alloc(buf, System.Runtime.InteropServices.GCHandleType.Pinned);
                try
                {
                    MoholoFetchRead(id, pin.AddrOfPinnedObject());
                    while ((st = MoholoFetchState(id)) == 3) yield return null;
                }
                finally { pin.Free(); }
                done(st == 2 && gen == _generation ? buf : null);
            }
            finally { MoholoFetchFree(id); }
        }
#endif

        static bool IsPackedStreamedScene(string resolved)
        {
            if (!resolved.StartsWith("jar:", StringComparison.OrdinalIgnoreCase)) return false;
            string p = resolved; int q = p.IndexOf('?'); if (q >= 0) p = p.Substring(0, q);
            return p.EndsWith("/lod-meta.json", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A streamed SOG scene (lod-meta.json + chunk folders) bundled in the Android package cannot be read file by file from
        /// the package. Every file the index and its chunks name is copied once to persistentDataPath (kept while the sizes
        /// match), then the scene opens from there like any folder on disk: every level, as downloaded.
        /// </summary>
        IEnumerator UnpackStreamedScene(string url, int gen)
        {
            string baseUrl = url.Substring(0, url.LastIndexOf('/') + 1);
            string key = baseUrl.Substring(baseUrl.IndexOf("!/", StringComparison.Ordinal) >= 0 ? baseUrl.IndexOf("!/", StringComparison.Ordinal) + 2 : 0);
            var safe = new System.Text.StringBuilder();
            foreach (char c in key) safe.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : '_');
            string dir = Path.Combine(Application.persistentDataPath, "streamed_scenes", safe.ToString().Trim('_'));
            var files = new System.Collections.Generic.List<string> { "lod-meta.json" };
            byte[] index = null;
            for (int i = 0; i < files.Count; i++)
            {
                string rel = files[i];
                if (rel.Contains("..") || Path.IsPathRooted(rel)) { Fail("Streamed scene: unsafe path '" + rel + "' in the index."); yield break; }
                var req = UnityWebRequest.Get(baseUrl + rel);
                yield return req.SendWebRequest();
                if (gen != _generation) { req.Dispose(); yield break; }
                if (req.result != UnityWebRequest.Result.Success) { Fail("Could not read '" + rel + "' of the streamed scene: " + req.error); req.Dispose(); yield break; }
                byte[] data = req.downloadHandler.data; req.Dispose();
                string target = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(target) || new FileInfo(target).Length != data.Length)
                {
                    try { Directory.CreateDirectory(Path.GetDirectoryName(target)); File.WriteAllBytes(target, data); }
                    catch (IOException e) { Fail("Could not unpack the streamed scene: " + e.Message); yield break; }
                }
                Bytes += data.Length;
                if (rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    JsonValue j;
                    try { j = Json.Parse(data, 0, data.Length, rel); }
                    catch (SplatFormatException e) { Fail(e.Message); yield break; }
                    string folder = rel.LastIndexOf('/') >= 0 ? rel.Substring(0, rel.LastIndexOf('/') + 1) : "";
                    if (i == 0)
                    {
                        index = data;
                        if (j["filenames"].IsArray) for (int k = 0; k < j["filenames"].Count; k++) { string f = j["filenames"][k].AsString(); if (!string.IsNullOrEmpty(f) && !files.Contains(f)) files.Add(f); }
                    }
                    else if (j.IsObject)
                        foreach (var m in j.Members)
                            if (m.Value.IsObject && m.Value["files"].IsArray)
                                for (int k = 0; k < m.Value["files"].Count; k++) { string f = m.Value["files"][k].AsString(); if (!string.IsNullOrEmpty(f) && !files.Contains(folder + f)) files.Add(folder + f); }
                }
            }
            if (index == null) { Fail("Streamed scene: no index."); yield break; }
            OpenFileAsync(Path.Combine(dir, "lod-meta.json"), gen);
        }

        IEnumerator Download(string url, int gen)
        {
            string name = url;
            int q = name.IndexOfAny(new[] { '?', '#' }); if (q >= 0) name = name.Substring(0, q);
            int slash = name.LastIndexOf('/'); if (slash >= 0) name = name.Substring(slash + 1);
#if UNITY_WEBGL && !UNITY_EDITOR
            {
                byte[] exact = null;
                yield return FetchExact(url, gen, b => exact = b);
                if (gen != _generation) yield break;
                if (exact != null)
                {
                    ReleaseDownload();
                    Bytes = exact.Length;
                    DecodeAsync(new MemorySplatStorage(name, exact), gen);
                    yield break;
                }
            }
#endif
            var req = UnityWebRequest.Get(url);
            yield return req.SendWebRequest();
            if (gen != _generation) { req.Dispose(); yield break; }
            if (req.result != UnityWebRequest.Result.Success)
            {
                Fail("Could not download '" + url + "': " + req.error);
                req.Dispose();
                yield break;
            }
            // no managed copy of the file: formats that read in pieces (binary PLY, .splat) read the request's own buffer
            ReleaseDownload();
            _download = new DownloadSplatStorage(req, name);
            Bytes = _download.MainLength;
            DecodeAsync(_download, gen);
        }

#if UNITY_EDITOR
        // ---- edit mode: URL sources ---------------------------------------------------------------------------------
        // Edit mode has no steady Update and runs no coroutines. A URL opened there is loaded by this pump on the editor's
        // update: it steps the download routine, collects the open when it is done and shows the first frame in the scene
        // view. Playback itself stays in play mode.
        readonly System.Collections.Generic.Stack<IEnumerator> _editorRoutine = new System.Collections.Generic.Stack<IEnumerator>();
        bool _editorPumpHooked;

        void StartEditorRoutine(IEnumerator routine)
        {
            _editorRoutine.Clear();
            _editorRoutine.Push(routine);
            EnsureEditorPump();
        }

        void EnsureEditorPump()
        {
            if (_editorPumpHooked) return;
            UnityEditor.EditorApplication.update += EditorPump;
            _editorPumpHooked = true;
        }

        void StopEditorPump()
        {
            _editorRoutine.Clear();
            if (!_editorPumpHooked) return;
            UnityEditor.EditorApplication.update -= EditorPump;
            _editorPumpHooked = false;
        }

        void EditorPump()
        {
            if (this == null || Application.isPlaying) { StopEditorPump(); return; }
            // one step of the routine: wait while it waits on a request, enter a nested routine, leave a finished one
            while (_editorRoutine.Count > 0)
            {
                IEnumerator top = _editorRoutine.Peek();
                var op = top.Current as AsyncOperation;
                if (op != null && !op.isDone) break;
                if (!top.MoveNext()) { _editorRoutine.Pop(); continue; }
                var nested = top.Current as IEnumerator;
                if (nested != null) { _editorRoutine.Push(nested); continue; }
                break;
            }
            if (_work != null)
            {
                PollWork();
                if (_work == null) UnityEditor.SceneView.RepaintAll();
            }
            if (_editorRoutine.Count == 0 && _work == null) StopEditorPump();
        }
#endif

        void Update()
        {
            PollWork();
            TrackMasks();
            AnimateLoadEffect();
            if (_source is IViewDependentSource) UpdateViewDependent((IViewDependentSource)_source);
            if (_source == null || _status != SplatPlayerStatus.Playing) return;
            GaussianSourceInfo info = _source.Info;
            if (!info.IsAnimated) return;
            if (!Application.isPlaying && !previewInEditor) return; // edit mode: the first frame, standing still, unless the preview is switched on
            SplatClipFrameRate.Playing(info.FrameRate, needsDisplayRate);
            double rate = info.FrameRate, dt = UnityEngine.Time.deltaTime;
            _time += rate > 0 ? SplatClipFrameRate.Step(rate, dt) / rate : dt; // one frame per drawn frame when locked to the display
            double duration = info.Duration;
            if (duration > 0 && _time >= duration)
            {
                if (loop) _time %= duration;
                else
                {
                    // hold on the last frame, and make sure it is the one on screen
                    _time = Math.Max(0, duration - 0.5 / info.FrameRate);
                    SetStatus(SplatPlayerStatus.Paused);
                    ShowCurrentFrameNow();
                    return;
                }
            }
            ShowFrameAt(_time, info);
        }

        // ---- masks: early discard -----------------------------------------------------------------------------------

        // The masks decode workers drop gaussians for (a copy that no longer changes; null = none: no masks, masks that move, or
        // the option is off), the version of the renderer's masks last seen and when they last changed, and what is on screen.
        volatile SplatMaskSet _cpuMasks; SplatMaskSet _loadMasks;
        int _masksSeen = -1, _shownStamp; float _masksMovedAt; bool _staleFrames;
        /// <summary>Seconds the masks must stand still before decoded frames drop what they remove.</summary>
        public static float MaskStillSeconds = 0.3f;
        /// <summary>Gaussians left out by <see cref="bakeMasksAtLoad"/> when the scene on screen was loaded.</summary>
        public int MaskedAtLoad { get; private set; }
        /// <summary>True while decoded frames drop the gaussians the masks remove (see <see cref="maskDiscard"/>).</summary>
        public bool MaskDiscardActive { get { return _cpuMasks != null; } }
        int MaskStamp { get { SplatMaskSet c = _cpuMasks; return c != null ? c.Version : 0; } }

        void TrackMasks()
        {
            if (_renderer == null || _source == null) return;
            SplatMaskSet m = _renderer.Masks; float now = UnityEngine.Time.realtimeSinceStartup;
            if (m.Version != _masksSeen) { _masksSeen = m.Version; _masksMovedAt = now; }
            bool want = maskDiscard && m.Count > 0 && _source.Info.IsAnimated && now - _masksMovedAt >= MaskStillSeconds;
            SplatMaskSet cur = _cpuMasks;
            if (want ? cur != null && cur.Version == m.Version : cur == null) return;
            _cpuMasks = want ? m.Snapshot() : null;
            // frames decoded under the masks as they were are stale now
            if (cur != null)
            {
                _staleFrames = true;
                if (_status != SplatPlayerStatus.Playing && _shownStamp != 0) ShowCurrentFrameNow();
            }
        }

        /// <summary>The masks acting on the renderer now, as a copy (for a load that leaves out what they remove).</summary>
        SplatMaskSet MasksNow()
        {
            if (!SplatMask.Any) return null;
            var set = new SplatMaskSet(); UniversalGaussianRenderer r = Renderer;
            SplatMask.Collect(r, r.SplatToWorld, set);
            return set.Count > 0 ? set : null;
        }

        /// <summary>
        /// Writes the scene on screen as a PLY file without the gaussians the masks remove now, the soft edges worked into the
        /// opacities (the file needs no mask). For still scenes; returns the number of gaussians written.
        /// </summary>
        public int SaveMaskedCopy(string path)
        {
            if (_source == null) throw new InvalidOperationException("No scene is open.");
            if (_source.Info.IsAnimated) throw new InvalidOperationException("A clip cannot be saved as one PLY file.");
            GaussianFrame f = _source.OpenFrame(0); SplatMaskSet m = MasksNow();
            if (m != null) f = m.Filter(f, true);
            Formats.PlyWriter.Write(path, f);
            return f.Count;
        }

        // ---- load-in effect ---------------------------------------------------------------------------------------

        float _effectStart = -1f, _effectRadius; Vector3 _effectOrigin;

        /// <summary>Plays the load-in effect again from its start (it plays by itself whenever a source is opened).</summary>
        public void StartLoadEffect()
        {
            UniversalGaussianRenderer r = Renderer;
            _effectStart = -1f; r.RevealShape = Vector4.zero; r.RevealSphere = Vector4.zero;
            if (loadEffect == SplatLoadEffect.None || !Application.isPlaying || !r.HasData) return;
            // the sphere of the reveal: from the camera when there is one and that is asked for, otherwise from the middle of the subject
            Bounds core = r.CoreBounds;
            // a streamed scene has shown only its first piece by now: its extent is what the source says it is
            var streamed = _source as IViewDependentSource;
            float[] sb = streamed != null ? streamed.SceneBounds : null;
            if (sb != null && sb.Length >= 6) core = new Bounds(new Vector3((sb[0] + sb[3]) * 0.5f, (sb[1] + sb[4]) * 0.5f, (sb[2] + sb[5]) * 0.5f), new Vector3(sb[3] - sb[0], sb[4] - sb[1], sb[5] - sb[2]));
            _effectOrigin = core.center;
            if (loadEffect == SplatLoadEffect.RevealFromCamera)
            {
                Camera cam = viewCamera != null ? viewCamera : Camera.main;
                if (cam != null) _effectOrigin = r.SplatToWorld.inverse.MultiplyPoint3x4(cam.transform.position);
            }
            // far enough to pass every corner of the subject; what lies beyond (stray gaussians of a capture) appears when the effect ends
            Vector3 e = core.extents, d = _effectOrigin - core.center;
            _effectRadius = new Vector3(Mathf.Abs(d.x) + e.x, Mathf.Abs(d.y) + e.y, Mathf.Abs(d.z) + e.z).magnitude * 1.1f;
            _effectStart = UnityEngine.Time.time;
            AnimateLoadEffect();
        }

        void AnimateLoadEffect()
        {
            if (_effectStart < 0f) return;
            UniversalGaussianRenderer r = Renderer;
            float u = (UnityEngine.Time.time - _effectStart) / Mathf.Max(0.05f, loadEffectSeconds);
            if (u >= 1f || loadEffect == SplatLoadEffect.None) { _effectStart = -1f; r.RevealShape = Vector4.zero; r.RevealSphere = Vector4.zero; return; }
            u = Mathf.Clamp01(u);
            float smooth = u * u * (3f - 2f * u);
            switch (loadEffect)
            {
                case SplatLoadEffect.Fade:
                    r.RevealSphere = new Vector4(_effectOrigin.x, _effectOrigin.y, _effectOrigin.z, 1e30f); r.RevealShape = new Vector4(1f, 1f, smooth, 1f); break;
                case SplatLoadEffect.Grow:
                    r.RevealSphere = new Vector4(_effectOrigin.x, _effectOrigin.y, _effectOrigin.z, 1e30f); r.RevealShape = new Vector4(1f, 0.35f, smooth, 1f); break;
                default:
                {
                    // the edge starts slowly and speeds up, so that what is near the start is seen building
                    float radius = _effectRadius * u * u;
                    float band = Mathf.Clamp(0.12f * radius, _effectRadius * 0.004f, _effectRadius * 0.15f);
                    r.RevealSphere = new Vector4(_effectOrigin.x, _effectOrigin.y, _effectOrigin.z, radius + band); r.RevealShape = new Vector4(1f / band, 0.35f, 1f, 1f); break;
                }
            }
        }

        // ---- streamed scenes with levels of detail -------------------------------------------------------------

        GaussianFrame _viewShown; SplatPacking _viewPackShown, _viewPackSpare;
        Task<Prepared> _viewWork; int _viewWorkGen; int _lowMemoryCut = 1; bool _lowMemoryHooked; object _lodApplied;

        /// <summary>How much of what the current view wants is loaded, 0..1 (1 for sources that load whole).</summary>
        public float StreamProgress { get { var v = _source as IViewDependentSource; return v != null ? (float)v.Progress : (_source != null ? 1f : 0f); } }

        /// <summary>The budget of gaussians in force for streamed scenes: all of them unless <see cref="maxGaussians"/> is set. Never
        /// lowered automatically.</summary>
        public int EffectiveMaxGaussians { get { return maxGaussians > 0 ? maxGaussians : int.MaxValue; } }

        void OnLowMemory()
        {
            // reported only: the scene keeps every gaussian it holds (a lower frame rate is acceptable, fewer gaussians is not)
            if (!(_source is IViewDependentSource) || _lowMemoryCut >= 16) return;
            _lowMemoryCut *= 2;
            Debug.LogWarning("Moholo Universal Splatting: the device reports low memory; the scene keeps all its gaussians.", this);
        }

        void UpdateViewDependent(IViewDependentSource view)
        {
            if (!_lowMemoryHooked) { _lowMemoryHooked = true; Application.lowMemory += OnLowMemory; }
            Camera cam = viewCamera != null ? viewCamera : Camera.main;
            if (cam != null)
            {
                Vector3 eye = Renderer.SplatToWorld.inverse.MultiplyPoint3x4(cam.transform.position);
                view.SetView(eye.x, eye.y, eye.z);
            }
            int budget = EffectiveMaxGaussians;
            if (view.Budget != budget) view.Budget = budget;
            var sog = view as Moholo.UniversalGaussianSplatting.Formats.StreamedSogSource;
            if (sog != null && lodDistances != null && lodDistances.Length > 0 && !ReferenceEquals(_lodApplied, sog))
            {
                // the authored distances go in once per opened scene
                _lodApplied = sog;
                try { sog.LodDistances = Array.ConvertAll(lodDistances, d => (double)d); }
                catch (SplatFormatException e) { Debug.LogWarning("Moholo Universal Splatting: " + e.Message + " The scene keeps its own distances.", this); }
            }

            if (_viewWork != null)
            {
                if (!_viewWork.IsCompleted) return;
                Task<Prepared> w = _viewWork; _viewWork = null;
                if (_viewWorkGen != _generation) return;
                if (w.IsFaulted)
                {
                    Exception e = w.Exception != null ? w.Exception.GetBaseException() : null;
                    Fail("Could not prepare the streamed scene: " + (e != null ? e.Message : "unknown error"));
                    return;
                }
                try { Renderer.SetData(w.Result.Packing, w.Result.Frame); }
                catch (Exception e) { Fail("Could not upload the streamed scene to the GPU: " + e.Message); return; }
                // the upload copied the arrays: the frame and the packing shown before can be written again
                GaussianFrame before = _viewShown; _viewShown = w.Result.Frame;
                if (before != null && !ReferenceEquals(before, _viewShown)) view.ReleaseFrame(before);
                _viewPackSpare = _viewPackShown; _viewPackShown = w.Result.Packing;
            }
            GaussianFrame next = view.AcquireFrame();
            if (next == null) return;
            SplatPacking reuse = _viewPackSpare; _viewPackSpare = null;
            int maxTex = SystemInfo.maxTextureSize, maxSh = Renderer.maxShDegree;
            bool viewPassOk = GpuDepthSorter.ViewPassSupported && GpuDepthSorter.Supported;
            _viewWorkGen = _generation;
            Func<Prepared> pack = () => new Prepared { Frame = next, Packing = UniversalGaussianRenderer.Pack(next, maxTex, maxSh, reuse, true, null, viewPassOk) };
#if UNITY_WEBGL && !UNITY_EDITOR
            var tcs = new TaskCompletionSource<Prepared>();
            try { tcs.SetResult(pack()); } catch (Exception e) { tcs.SetException(e); }
            _viewWork = tcs.Task;
#else
            _viewWork = Task.Run(pack);
#endif
        }

        // read-ahead: frames being decoded and packed on workers, by frame index
        readonly System.Collections.Generic.Dictionary<int, Task<Prepared>> _ahead = new System.Collections.Generic.Dictionary<int, Task<Prepared>>();
        readonly System.Collections.Generic.List<int> _aheadDrop = new System.Collections.Generic.List<int>();
        int _aheadGen = -1;
        // packings whose arrays are free to be written again (their frame is no longer shown)
        readonly System.Collections.Concurrent.ConcurrentBag<SplatPacking> _packPool = new System.Collections.Concurrent.ConcurrentBag<SplatPacking>();
        SplatPacking _shownPacking;
        // Keys are weak so a streamed sequence never has to retain old poses.
        System.Runtime.CompilerServices.ConditionalWeakTable<float[], float[]> _positionBounds;

        [Tooltip("How many frames of an animated source are decoded ahead of the playhead in parallel (0 = automatic).")]
        [Range(0, 16)] public int readAhead = 0;

        /// <summary>Frames of the animation actually put on screen since the source was opened.</summary>
        public int FramesShown { get; private set; }
        /// <summary>Frames of the animation skipped because they were not decoded in time.</summary>
        public int FramesDropped { get; private set; }

        int ReadAheadCount(IGaussianSource src)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return 1;
#else
            if (!(src is IFrameAddressable)) return 1; // such a source hands out one frame at a time
            return readAhead > 0 ? readAhead : SplatDeviceInfo.Defaults.ReadAhead; // 0: the platform table
#endif
        }

        /// <summary>
        /// Shows the frame for a time. Decoding and packing run on workers, several frames ahead of the
        /// playhead; a source that cannot keep up drops frames instead of stalling the application.
        /// </summary>
        // Adaptive read-ahead: frames decoded ahead that finish only after the playhead passed them are wasted work, and on a
        // source that decodes one frame at a time they also delay the frame that is needed. While finished frames
        // are being discarded unseen, fewer frames are decoded ahead; after a run of frames shown on time, more again.
        int _aheadLimit = int.MaxValue, _onTime;
        int _statDecoded, _statDiscarded; long _statDecodeTicks;
        /// <summary>Frames decoded ahead of the playhead since the clip started (finished decodes).</summary>
        public int FramesDecoded { get { return _statDecoded; } }
        /// <summary>Decoded frames that were never shown: the playhead had passed them when they were ready.</summary>
        public int FramesDiscarded { get { return _statDiscarded; } }
        /// <summary>Mean wall time of one frame's decode and packing on its worker thread, in milliseconds.</summary>
        public double FrameDecodeMs { get { return _statDecoded > 0 ? _statDecodeTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _statDecoded : 0; } }
        /// <summary>How many frames are decoded at once right now (lowered when decoded frames arrive late).</summary>
        public int FramesInFlightLimit { get { return _aheadLimit == int.MaxValue ? -1 : _aheadLimit; } }

        void ShowFrameAt(double time, GaussianSourceInfo info)
        {
            if (_aheadGen != _generation) { _ahead.Clear(); _aheadGen = _generation; _shownPacking = null; _aheadLimit = int.MaxValue; _onTime = 0; SplatPacking drop; while (_packPool.TryTake(out drop)) { } }
            int frame = Math.Max(0, Math.Min(info.FrameCount - 1, (int)Math.Floor(time * info.FrameRate + 1e-6)));
            IGaussianSource src = _source;
            int window = ReadAheadCount(src);
            // frames whose masked gaussians were dropped under masks that have moved since are not shown: finished ones are
            // forgotten here (one still being decoded is forgotten once it is finished), and the frame on screen is decoded again
            int stamp = MaskStamp;
            if (_staleFrames)
            {
                _staleFrames = false; _aheadDrop.Clear();
                foreach (var kv in _ahead)
                {
                    if (kv.Value.Status == TaskStatus.RanToCompletion) { int ms = kv.Value.Result.MaskStamp; if (ms != 0 && ms != stamp) _aheadDrop.Add(kv.Key); }
                    else if (!kv.Value.IsCompleted) _staleFrames = true;
                }
                for (int i = 0; i < _aheadDrop.Count; i++) _ahead.Remove(_aheadDrop[i]);
                if (_shownStamp != 0 && _shownStamp != stamp) { _shownFrame = -1; _shownStamp = 0; }
            }

            // present: the newest finished frame that is not ahead of the playhead
            int best = -1;
            foreach (var kv in _ahead)
            {
                int toPlayhead = Distance(kv.Key, frame, info.FrameCount);
                // a finished frame at or shortly before the playhead; in a short loop "shortly before" must not wrap into "just ahead".
                // A frame further behind is still shown when it is newer than the one on screen: a source that decodes slower than
                // the clip plays (a network stream on a slow link, frames decoded one at a time in any order) then plays at the
                // speed it decodes instead of discarding every late frame and freezing.
                int half = (info.FrameCount + 1) / 2;
                if (_exactFrame >= 0 && kv.Key != _exactFrame) continue; // a frame asked for by number: nothing else will do
                if (!kv.Value.IsCompleted || toPlayhead >= half) continue;
                if (toPlayhead >= window + 2 && _shownFrame >= 0 && (kv.Key == _shownFrame || Distance(_shownFrame, kv.Key, info.FrameCount) >= half)) continue;
                if (best < 0 || Distance(best, frame, info.FrameCount) > toPlayhead) best = kv.Key;
            }
            if (best >= 0 && best != _shownFrame)
            {
                Task<Prepared> w = _ahead[best];
                if (w.IsFaulted)
                {
                    Exception e = w.Exception != null ? w.Exception.GetBaseException() : null;
                    _ahead.Clear();
                    Fail(e is SplatFormatException ? e.Message : "Could not decode frame " + best + ": " + (e != null ? e.Message : "unknown error"));
                    return;
                }
                if (_shownFrame >= 0)
                {
                    int skipped = Distance(_shownFrame, best, info.FrameCount) - 1;
                    if (skipped > 0 && skipped < info.FrameCount / 2) FramesDropped += skipped;
                }
                try
                {
                    Prepared ready = w.Result;
                    if (ready.PositionBounds == null || !Renderer.TryUploadPositions(ready.Frame, ready.PositionBounds))
                    {
                        // A mask or layout change can invalidate a queued position-only frame.
                        if (ready.Packing == null)
                            ready.Packing = UniversalGaussianRenderer.Pack(ready.Frame, _maxTextureSize, _maxSh, null, false, null, _viewPassOk);
                        Renderer.SetData(ready.Packing, ready.Frame);
                        if (src is IPositionOnlySource && _deformer == null && ready.MaskStamp == 0 && !(src is IViewDependentSource))
                            Renderer.EnablePositionStream(ready.Frame);
                    }
                }
                catch (Exception e) { _ahead.Clear(); Fail("Could not show frame " + best + ": " + e.Message); return; }
                // the upload copied the arrays: the packing shown before this one can be written again by a later frame
                // (unless that frame is still cached for a short loop: then it is recycled when the cache lets go of it)
                if (_shownPacking != null && _shownPacking != w.Result.Packing && !_ahead.ContainsKey(_shownFrame) && _packPool.Count < 16) _packPool.Add(_shownPacking);
                _shownPacking = w.Result.Packing;
                _shownFrame = best; FramesShown++; _shownStamp = w.Result.MaskStamp;
                if (Distance(best, frame, info.FrameCount) < 2 && ++_onTime >= 30) { _onTime = 0; if (_aheadLimit < window) _aheadLimit++; }
            }
            // forget every finished frame that is not coming up: passed by the playhead, or left behind by a seek
            _aheadDrop.Clear(); int upcoming = 0, running = 0;
            foreach (var kv in _ahead)
            {
                bool isUpcoming = Distance(frame, kv.Key, info.FrameCount) < Math.Min(window, info.FrameCount);
                if (!kv.Value.IsCompleted) running++;
                if (isUpcoming) upcoming++;
                else if (kv.Value.IsCompleted) _aheadDrop.Add(kv.Key);
            }
            for (int i = 0; i < _aheadDrop.Count; i++)
            {
                Task<Prepared> gone = _ahead[_aheadDrop[i]];
                if (_aheadDrop[i] != _shownFrame) _statDiscarded++;
                if (_aheadDrop[i] != _shownFrame) { _onTime = 0; _aheadLimit = Math.Max(1, Math.Min(_aheadLimit, window) - 1); }
                _ahead.Remove(_aheadDrop[i]);
                if (gone.Status == TaskStatus.RanToCompletion && gone.Result.Packing != null && gone.Result.Packing != _shownPacking && _packPool.Count < 16) _packPool.Add(gone.Result.Packing);
            }

            // schedule: the playhead frame and the ones after it
            bool playing = _status == SplatPlayerStatus.Playing;
            int maxTex = _maxTextureSize, maxSh = _maxSh; double rate = info.FrameRate; bool viewPassOk = _viewPassOk;
            var addressable = src as IFrameAddressable;
            var pool = _packPool;
            GaussianFrame attributes = src is IPositionOnlySource ? Renderer.StreamAttributes : null;
            var boundsCache = _positionBounds;
            int scheduleWindow = Math.Max(1, Math.Min(window, _aheadLimit));
            for (int k = 0; k < (playing ? scheduleWindow : 1); k++)
            {
                int f = frame + k;
                if (f >= info.FrameCount) { if (!loop) break; f -= info.FrameCount; }
                if (f == _shownFrame || _ahead.ContainsKey(f)) continue;
                // bounded work in flight: the window for sources that decode frames independently, one at a time for the others
                // (those hand out one shared frame object, which must be packed before the next decode may touch it)
                // (a frame asked for by number is decoded whatever the read-ahead is busy with)
                if (addressable == null ? running > 0 : running >= scheduleWindow + 1 && f != _exactFrame) break;
                running++;
                int index = f; double t = (index + 0.5) / rate;
                Func<Prepared> body = () =>
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    GaussianFrame g = addressable != null ? addressable.DecodeFrame(index) : src.OpenFrame(t);
                    g = Deformed(g, t);
                    // masks that stand still: what they remove is dropped here, before packing, upload and sorting
                    SplatMaskSet cm = _cpuMasks; GaussianFrame unmasked = g;
                    if (cm != null) g = cm.Filter(g, false);
                    bool dropped = !ReferenceEquals(g, unmasked);
                    SplatPacking packed = null;
                    float[] bounds = null;
                    if (attributes != null && !dropped && _deformer == null && g.SharesAttributes(attributes))
                    {
                        bounds = boundsCache.GetValue(g.Positions, _ =>
                        {
                            float[] b = new float[6];
                            g.ComputeBounds(out b[0], out b[1], out b[2], out b[3], out b[4], out b[5]);
                            return b;
                        });
                    }
                    else
                    {
                        SplatPacking spare; pool.TryTake(out spare);
                        packed = UniversalGaussianRenderer.Pack(g, maxTex, maxSh, spare, false, null, viewPassOk);
                    }
                    if (addressable == null && _deformer == null && !dropped)
                    {
                        // the source will reuse this frame object for its next frame, but the renderer keeps the centres for sorting: give it its own copy
                        var own = new GaussianFrame { Count = g.Count, ShDegree = 0, Positions = (float[])g.Positions.Clone() };
                        g = own;
                    }
                    System.Threading.Interlocked.Add(ref _statDecodeTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0); System.Threading.Interlocked.Increment(ref _statDecoded);
                    return new Prepared { Source = src, Frame = g, Packing = packed, PositionBounds = bounds, MaskStamp = dropped ? cm.Version : 0 };
                };
#if UNITY_WEBGL && !UNITY_EDITOR
                var tcs = new TaskCompletionSource<Prepared>();
                try { tcs.SetResult(body()); } catch (Exception e) { tcs.SetException(e); }
                _ahead[f] = tcs.Task;
#else
                _ahead[f] = Task.Run(body);
#endif
                if (addressable == null) break; // one at a time for sources that share a frame object
            }
        }

        /// <summary>Frames from a to b going forward, wrapping at the end of the clip.</summary>
        static int Distance(int a, int b, int count)
        {
            int d = b - a;
            return d < 0 ? d + count : d;
        }

        /// <summary>Shows the frame at the current time now, waiting for the decode. For scrubbing while paused and for tests.</summary>
        // the frame ShowCurrentFrameNow is waiting for (-1: none): the only one presented, and decoded even when read-ahead is busy
        int _exactFrame = -1;

        public void ShowCurrentFrameNow()
        {
            if (_source == null || !_source.Info.IsAnimated) return;
            GaussianSourceInfo info = _source.Info;
            int frame = Math.Max(0, Math.Min(info.FrameCount - 1, (int)Math.Floor(_time * info.FrameRate + 1e-6)));
            _exactFrame = frame;
            try
            {
                for (int guard = 0; guard < 16 && _shownFrame != frame; guard++)
                {
                    ShowFrameAt(_time, info);
                    if (_shownFrame == frame) break;
                    Task<Prepared> w;
                    if (_ahead.TryGetValue(frame, out w)) { try { w.Wait(); } catch (AggregateException) { } }
                    else
                    {
                        // not started (a source that decodes one frame at a time is still on another one): let what runs finish
                        _waitList.Clear();
                        foreach (var kv in _ahead) if (!kv.Value.IsCompleted) _waitList.Add(kv.Value);
                        foreach (Task<Prepared> t in _waitList) { try { t.Wait(); } catch (AggregateException) { } }
                    }
                }
                ShowFrameAt(_time, info);
            }
            finally { _exactFrame = -1; }
        }
        readonly System.Collections.Generic.List<Task<Prepared>> _waitList = new System.Collections.Generic.List<Task<Prepared>>();
    }
}
