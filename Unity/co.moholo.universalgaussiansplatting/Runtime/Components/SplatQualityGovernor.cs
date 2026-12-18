// Copyright (c) 2026 Moholo Inc. SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// One thing the governor can give up to keep the frame rate, in levels: level 0 is full quality, <see cref="Levels"/> the
    /// lowest. <see cref="Apply"/> is called on the main thread whenever the level changes (and with 0 when the governor stops).
    /// A step lowers how gaussians are shaded or shown, never how many are drawn (see <see cref="SplatQualityGovernor"/>).
    /// </summary>
    public interface ISplatQualityStep
    {
        string Name { get; }
        int Levels { get; }
        void Apply(int level);
    }

    /// <summary>
    /// The decision part of the governor, without any engine call (so it can be tested with made-up frame times). Frames are fed
    /// one by one; over windows of <see cref="WindowSeconds"/> the frame rate is compared with the target. A window below
    /// target - <see cref="Tolerance"/> moves one position down the ladder at once. After <see cref="UpAfterSeconds"/> of held
    /// windows the ladder tries one position up; when that try fails within <see cref="ProbeSeconds"/> it goes back down and
    /// waits twice as long before the next try (up to <see cref="UpAfterMaxSeconds"/>), so a position that cannot be held is
    /// not tried over and over.
    /// </summary>
    public sealed class SplatQualityLadder
    {
        public float WindowSeconds = 1f, Tolerance = 0.03f, UpAfterSeconds = 8f, UpAfterMaxSeconds = 120f, ProbeSeconds = 5f;
        /// <summary>
        /// Climbing by trying (true), or only on measured headroom (false). Trying costs about a second below the rate whenever
        /// the higher position cannot be held; a headset must not pay that, so there the ladder climbs only when the measured
        /// work of a frame (see <see cref="Feed(float, float, float)"/>) is under <see cref="ClimbBelow"/> of the frame's time.
        /// With measured work the same rule also gates the tries when this is true.
        /// </summary>
        public bool Probe = true;
        /// <summary>Share of the frame's time that the measured work may take for a step up.</summary>
        public float ClimbBelow = 0.7f;
        /// <summary>Windows ignored after a change of position (the change itself costs frames).</summary>
        public int SettleWindows = 1;
        /// <summary>
        /// Share of the target rate that one position is taken to be worth when the rate is far below the target: with a value
        /// above 0 a window that misses by more than one such share goes down several positions at once (a miss of 30 % at
        /// 0.1 = three positions) instead of one position a window. 0 = always one position.
        /// </summary>
        public float JumpDownShare = 0f;

        public int Position { get; private set; }
        public int Positions { get; private set; }
        /// <summary>Frame rate of the last full window, 0 before the first.</summary>
        public float LastRate { get; private set; }
        public int StepsDown { get; private set; }
        public int StepsUp { get; private set; }
        /// <summary>Measured work of a frame as a share of the frame's time in the last window (0 = not measured).</summary>
        public float LastWorkShare { get; private set; }

        float _acc, _held, _upAfter, _sinceUp = -1f, _work; int _frames, _settle, _workFrames;

        public SplatQualityLadder(int positions) { Positions = Math.Max(0, positions); _upAfter = -1f; }

        public void Reset(int positions) { Positions = Math.Max(0, positions); Position = Math.Min(Position, Positions); _acc = 0; _frames = 0; _held = 0; _sinceUp = -1f; _settle = SettleWindows; }

        /// <summary>One drawn frame of <paramref name="seconds"/> at a target of <paramref name="targetRate"/> frames a second. True when the position changed.</summary>
        public bool Feed(float seconds, float targetRate) { return Feed(seconds, targetRate, 0f); }

        /// <summary>As <see cref="Feed(float, float)"/>, with the measured work of the frame in seconds (processor and GPU, whichever is longer; 0 = not known).</summary>
        public bool Feed(float seconds, float targetRate, float workSeconds)
        {
            if (!(seconds > 0f) || !(targetRate > 0f)) return false;
            if (workSeconds > 0f) { _work += workSeconds; _workFrames++; }
            if (_upAfter < 0f) _upAfter = UpAfterSeconds;
            _acc += seconds; _frames++;
            if (_acc < WindowSeconds) return false;
            float rate = _frames / _acc, window = _acc; _acc = 0; _frames = 0; LastRate = rate;
            float work = _workFrames > 0 ? _work / _workFrames : 0f; _work = 0; _workFrames = 0; LastWorkShare = work * targetRate;
            if (_settle > 0) { _settle--; return false; }
            bool held = rate >= targetRate * (1f - Tolerance);
            if (_sinceUp >= 0f) _sinceUp += window;
            if (!held)
            {
                _held = 0;
                // a try upwards that did not hold: back, and wait longer before the next one
                if (_sinceUp >= 0f && _sinceUp <= ProbeSeconds) _upAfter = Math.Min(UpAfterMaxSeconds, _upAfter * 2f);
                _sinceUp = -1f;
                if (Position < Positions)
                {
                    int n = 1;
                    if (JumpDownShare > 0f) n = Math.Max(1, (int)((1f - rate / targetRate) / JumpDownShare));
                    n = Math.Min(n, Positions - Position);
                    Position += n; StepsDown += n; _settle = SettleWindows; return true;
                }
                return false;
            }
            // headroom: with measured work a window counts towards a step up only when the work leaves room; without it, only
            // when trying is allowed
            bool room = work > 0f ? work * targetRate <= ClimbBelow : Probe;
            if (room) _held += window; else _held = 0;
            if (_sinceUp > ProbeSeconds) { _sinceUp = -1f; _upAfter = UpAfterSeconds; } // the try held: the next one comes at the normal pace
            if (Position > 0 && _held >= _upAfter)
            {
                Position--; StepsUp++; _held = 0; _sinceUp = 0f; _settle = SettleWindows; return true;
            }
            return false;
        }
    }

    /// <summary>
    /// OPTIONAL, OFF BY DEFAULT. Nothing in the package adds this component; it runs only in a scene where it has been added
    /// and enabled. Without it the plugin draws at full quality whatever the frame rate.
    /// <para>
    /// Keeps the frame rate by giving up quality: when the application falls below its target frame rate the governor takes
    /// one step down a ladder of quality steps, and it climbs back one step at a time while the rate holds. Its own steps
    /// lower only two things, in this order: view-dependent colour (spherical-harmonic bands off, base colour kept) and render
    /// resolution (the eye buffers' viewport in XR, the engine's dynamic resolution elsewhere). Steps that other code adds with
    /// <see cref="AddStep(ISplatQualityStep, int)"/> come after those.
    /// </para>
    /// <para>
    /// The governor NEVER CUTS GAUSSIANS: no step removes, culls, caps or coarsens a gaussian, and every gaussian the source
    /// holds is drawn at every step (the gaussian count, the level-of-detail budget and the sort are never touched). The same
    /// rule binds every step added with <see cref="AddStep(ISplatQualityStep, int)"/>.
    /// </para>
    /// The target is the headset's refresh rate in XR, the application's own target frame rate when it has one (the clip rate
    /// on phones, see <see cref="SplatClipFrameRate"/>), else the display's rate.
    /// </summary>
    [AddComponentMenu("Moholo/Splat Quality Governor (optional)")]
    public sealed class SplatQualityGovernor : MonoBehaviour
    {
        [Tooltip("Frames per second to hold. 0: the headset's refresh rate in XR, else the application's target frame rate, else the display's refresh rate.")]
        public float targetRate;
        [Tooltip("Give up view-dependent colour (base colour only) as the first step.")]
        public bool colourStep = true;
        [Tooltip("Lower the render resolution in these steps (factors of the full resolution), after colour. Empty: no resolution step.")]
        public float[] renderScales = { 0.9f, 0.8f, 0.7f, 0.6f, 0.5f };
        [Tooltip("Outside XR: climb back by trying a step up when the frame's work cannot be measured (each failed try costs about a second below the rate). In XR the governor climbs only on measured headroom.")]
        public bool climbByTrying = true;
        [Tooltip("Go down several steps at once when the rate is far below the target: one step for every such share of the target that is missing (0.1 = a miss of 30 % goes down three steps). 0: one step at a time.")]
        [Range(0f, 0.5f)] public float jumpDownShare;
        [Tooltip("Log every change of step.")]
        public bool logChanges = true;

        public SplatQualityLadder Ladder { get; private set; }
        /// <summary>What is given up now, for example "colour 1/1, resolution 2/5"; empty at full quality.</summary>
        public string State { get; private set; }
        /// <summary>The target in force (frames a second).</summary>
        public float TargetNow { get; private set; }

        static readonly List<KeyValuePair<int, ISplatQualityStep>> s_extra = new List<KeyValuePair<int, ISplatQualityStep>>();
        static int s_extraVersion;
        /// <summary>
        /// Adds a step for every governor. <paramref name="order"/> places it: colour is 100, render resolution 200; a step that
        /// shows a clip's own frames without the motion between them belongs at 300.
        /// Contract: a step may lower how gaussians are shaded or shown, never how many are drawn. A step must not remove,
        /// cull, cap or coarsen gaussians, and must not change a gaussian budget or level-of-detail setting.
        /// </summary>
        public static void AddStep(ISplatQualityStep step, int order) { if (step == null) return; RemoveStep(step); s_extra.Add(new KeyValuePair<int, ISplatQualityStep>(order, step)); s_extraVersion++; }
        /// <summary>
        /// As <see cref="AddStep(ISplatQualityStep, int)"/>, from a name, a number of levels and a function: for code that must
        /// also work with a player package that has no governor and therefore cannot implement the interface. Adding a step
        /// under a name that exists replaces it.
        /// </summary>
        public static void AddStep(string name, int levels, Action<int> apply, int order)
        {
            if (string.IsNullOrEmpty(name) || apply == null) return;
            s_extra.RemoveAll(kv => kv.Value is NamedStep && kv.Value.Name == name);
            s_extra.Add(new KeyValuePair<int, ISplatQualityStep>(order, new NamedStep { N = name, L = Math.Max(0, levels), F = apply })); s_extraVersion++;
        }
        sealed class NamedStep : ISplatQualityStep { public string N; public int L; public Action<int> F; public string Name { get { return N; } } public int Levels { get { return L; } } public void Apply(int level) { F(level); } }
        public static void RemoveStep(ISplatQualityStep step) { if (s_extra.RemoveAll(kv => ReferenceEquals(kv.Value, step)) > 0) s_extraVersion++; }

        readonly List<ISplatQualityStep> _steps = new List<ISplatQualityStep>(); readonly List<int> _levels = new List<int>();
        int _version = -1; ColourStep _colour; ScaleStep _scale; readonly FrameTiming[] _timing = new FrameTiming[1]; bool _timed, _warned; int _firstFrame;

        void OnEnable() { Ladder = new SplatQualityLadder(0); _version = -1; State = ""; _timed = false; _warned = false; _firstFrame = Time.frameCount; }
        void OnDisable() { for (int i = 0; i < _steps.Count; i++) { try { _steps[i].Apply(0); } catch (Exception) { } } _steps.Clear(); _levels.Clear(); _version = -1; State = ""; }

        void Build()
        {
            var all = new List<KeyValuePair<int, ISplatQualityStep>>(s_extra);
            if (colourStep) all.Add(new KeyValuePair<int, ISplatQualityStep>(100, _colour ?? (_colour = new ColourStep())));
            if (renderScales != null && renderScales.Length > 0) { if (_scale == null) _scale = new ScaleStep(); _scale.Scales = renderScales; if (_scale.Levels > 0) all.Add(new KeyValuePair<int, ISplatQualityStep>(200, _scale)); }
            all.Sort((a, b) => a.Key.CompareTo(b.Key));
            _steps.Clear(); _levels.Clear(); int positions = 0;
            foreach (var kv in all) { _steps.Add(kv.Value); _levels.Add(0); positions += Math.Max(0, kv.Value.Levels); }
            Ladder.Reset(positions); _version = s_extraVersion;
            ApplyPosition(false);
        }

        void ApplyPosition(bool log)
        {
            int p = Ladder.Position; var s = new System.Text.StringBuilder();
            for (int i = 0; i < _steps.Count; i++)
            {
                int n = Math.Max(0, _steps[i].Levels), level = Math.Min(n, p); p -= level;
                if (level != _levels[i]) { try { _steps[i].Apply(level); } catch (Exception e) { Debug.LogException(e); } _levels[i] = level; }
                if (level > 0) { if (s.Length > 0) s.Append(", "); s.Append(_steps[i].Name).Append(' ').Append(level).Append('/').Append(n); }
            }
            State = s.ToString();
            if (log && logChanges) Debug.Log("Moholo Universal Splatting: quality governor at " + (State.Length > 0 ? State : "full quality") + " (" + Ladder.LastRate.ToString("F1") + " of " + TargetNow.ToString("F0") + " frames a second)");
        }

        float Target()
        {
            if (targetRate > 0f) return targetRate;
            float xr = SplatXr.RefreshRate; if (xr > 1f) return xr;
            if (Application.targetFrameRate > 0) return Application.targetFrameRate;
            double hz = Screen.currentResolution.refreshRateRatio.value;
            return hz > 1.0 ? (float)hz : 60f;
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (_version != s_extraVersion || _steps.Count == 0 && (colourStep || (renderScales != null && renderScales.Length > 0))) Build();
            TargetNow = Target();
            Ladder.Probe = climbByTrying && !SplatXr.Enabled;
            Ladder.JumpDownShare = jumpDownShare;
            float work = 0f;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, _timing) > 0) work = (float)(Math.Max(_timing[0].cpuFrameTime, _timing[0].gpuFrameTime) / 1000.0);
            // without measured work the headset rule can only give quality up, never take it back: say so once
            if (work > 0f) _timed = true;
            else if (!_timed && !_warned && SplatXr.Enabled && Time.frameCount > _firstFrame + 600)
            {
                _warned = true;
                Debug.LogWarning("Moholo Universal Splatting: the quality governor gets no frame timings on this device or build, so in XR it will give quality up but never take it back. Turn on Player Settings > Other Settings > Frame Timing Stats.");
            }
            if (Ladder.Feed(Time.unscaledDeltaTime, TargetNow, work)) ApplyPosition(true);
        }

        // view-dependent colour off: every renderer's highest colour degree is held at 0 (an external view pass reads the same value)
        sealed class ColourStep : ISplatQualityStep
        {
            readonly Dictionary<UniversalGaussianRenderer, int> _was = new Dictionary<UniversalGaussianRenderer, int>();
            public string Name { get { return "colour"; } }
            public int Levels { get { return 1; } }
            public void Apply(int level)
            {
                if (level > 0)
                {
                    foreach (var r in UnityEngine.Object.FindObjectsByType<UniversalGaussianRenderer>(FindObjectsSortMode.None))
                        if (!_was.ContainsKey(r)) { _was[r] = r.maxShDegree; r.maxShDegree = 0; }
                }
                else { foreach (var kv in _was) if (kv.Key != null && kv.Key.maxShDegree == 0) kv.Key.maxShDegree = kv.Value; _was.Clear(); }
            }
        }

        // render resolution: the eye buffers' viewport in XR (no buffer is reallocated), the engine's dynamic resolution elsewhere
        // (cameras with "Allow Dynamic Resolution", on graphics APIs that have it)
        sealed class ScaleStep : ISplatQualityStep
        {
            public float[] Scales;
            public string Name { get { return "resolution"; } }
            public int Levels { get { return Scales != null && (SplatXr.Enabled || DynamicResolution) ? Scales.Length : 0; } }
            // Unity added this query during the life of 6000.0 (6000.0.49f1 does not have it, 6000.0.85f2 and 6000.3 do): without it the step
            // is left out outside XR. The define comes from the assembly definition (a patch version has no define of its own).
            static bool DynamicResolution
            {
                get
                {
#if UNITY_6000_3_OR_NEWER || MOHOLO_DYNAMIC_RESOLUTION_QUERY
                    return SystemInfo.supportsDynamicResolution;
#else
                    return false;
#endif
                }
            }
            public void Apply(int level)
            {
                float s = level > 0 && Scales != null ? Mathf.Clamp(Scales[Math.Min(level, Scales.Length) - 1], 0.25f, 1f) : 1f;
                if (SplatXr.Enabled) SplatXr.ViewportScale = s;
                else ScalableBufferManager.ResizeBuffers(s, s);
            }
        }
    }
}
