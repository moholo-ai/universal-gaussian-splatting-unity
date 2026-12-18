// Copyright (c) 2026 Moholo Inc. SPDX-License-Identifier: MIT
using System;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>When the application's frame rate follows the clip that plays (see <see cref="SplatClipFrameRate"/>).</summary>
    public enum SplatClipFrameRateMode
    {
        /// <summary>On phones and tablets (not in a headset, not in a browser); nowhere else.</summary>
        Handheld,
        /// <summary>On every device.</summary>
        Always,
        /// <summary>Never: the application's own frame rate stays.</summary>
        Off,
    }

    /// <summary>
    /// A phone that draws a 25 or 30 fps clip at the display's 60 or 120 frames a second draws every clip frame two to four times
    /// and heats up for it. While a moving clip plays, the application's frame rate (<c>Application.targetFrameRate</c>) is
    /// therefore set to the clip's own rate, never below <see cref="MinimumRate"/>; a 60 fps clip is drawn at 60. With several
    /// clips the fastest one counts. An application that asked for a lower rate itself keeps it, a clip that needs the display
    /// rate (<see cref="UniversalGaussianSplatting.needsDisplayRate"/>) switches the cap off while it plays, and the
    /// application's own setting comes back when no clip plays any more.
    /// <para>
    /// Displays rarely run at exactly their nominal rate: a "120 Hz" phone panel measured at 118.3 Hz draws a 30 Hz cap at 29.6
    /// frames a second, so a clip on its own clock would skip about one frame in 70. While the cap is in force and the frames
    /// the display really delivers come within <see cref="LockTolerance"/> of the clip's rate, <see cref="Step"/> therefore
    /// advances a clip by exactly one frame per drawn frame (<see cref="LockToDisplay"/>): every clip frame is shown once, at an
    /// even cadence, and the clip plays that much slower or faster than its nominal rate (1.4 % on that panel). A long frame (a
    /// hitch) still advances one clip frame, so the clip falls behind the wall clock rather than skipping. A clip whose clock
    /// must follow something else (an audio track, a network clock) must not rely on <see cref="Step"/>: the application turns
    /// <see cref="LockToDisplay"/> off, or puts the clip at its own time every frame (for the player component,
    /// <see cref="UniversalGaussianSplatting.Seek"/>).
    /// </para>
    /// </summary>
    public static class SplatClipFrameRate
    {
        /// <summary>Where the cap applies. Default: phones and tablets.</summary>
        public static SplatClipFrameRateMode Mode = SplatClipFrameRateMode.Handheld;
        /// <summary>The lowest rate the cap asks for (frames a second).</summary>
        public static int MinimumRate = 30;

        /// <summary>Step clips one frame per drawn frame while the cap holds the display near the clip's rate (see above). Default: on.</summary>
        public static bool LockToDisplay = true;
        /// <summary>How far (a fraction of the clip's rate) the delivered frame rate may be from the clip's rate for <see cref="Step"/> to lock.</summary>
        public static double LockTolerance = 0.02;

        /// <summary>The frame rate the display has delivered under the cap (median of the recent frames), 0 before enough frames.</summary>
        public static double DeliveredRate { get { return s_clock.MedianRate; } }

        /// <summary>
        /// The clip frames a clip that plays should advance in this frame: exactly 1 while the cap is in force at this clip's rate,
        /// <see cref="LockToDisplay"/> is on, the time scale is 1 and the delivered rate is within <see cref="LockTolerance"/> of
        /// <paramref name="clipRate"/> (in the first frames under a new cap, before the delivered rate is known, the cap's own rate
        /// counts); otherwise <paramref name="deltaTime"/> x <paramref name="clipRate"/>. Call it once per frame from the clip's
        /// Update, after <see cref="Playing"/>, and only while the clip plays (not while it is held, waits or has finished).
        /// </summary>
        public static double Step(double clipRate, double deltaTime)
        {
            return s_clock.Step(clipRate, deltaTime, s_applied && Application.isPlaying ? s_set : 0, LockToDisplay, Time.timeScale, LockTolerance);
        }

        /// <summary>The rate asked for now, 0 when the cap is not in force.</summary>
        public static int CurrentRate { get { return s_applied ? s_set : 0; } }

        /// <summary>True on a device the cap applies to under <see cref="Mode"/>.</summary>
        public static bool AppliesHere
        {
            get
            {
                if (Mode == SplatClipFrameRateMode.Off) return false;
                if (Mode == SplatClipFrameRateMode.Always) return true;
                return Application.isMobilePlatform && Application.platform != RuntimePlatform.WebGLPlayer && !SplatXr.Enabled;
            }
        }

        static bool s_applied; static int s_saved, s_set, s_noteFrame = -1, s_prevFrame = -1; static double s_rate, s_prevRate; static bool s_free, s_prevFree;
        static Runner s_runner;
        static readonly ClipStepClock s_clock = new ClipStepClock();

        /// <summary>
        /// A clip that plays says so once a frame, from its Update (the player component does it for the clips it plays itself;
        /// code that plays a clip on a clock of its own calls this). <paramref name="clipRate"/> is the clip's frame rate;
        /// <paramref name="needsDisplayRate"/> is true when the clip is drawn between its frames and needs the display's rate.
        /// </summary>
        public static void Playing(double clipRate, bool needsDisplayRate)
        {
            if (!Application.isPlaying) return;
            int frame = Time.frameCount;
            if (frame != s_noteFrame) { s_prevFrame = s_noteFrame; s_prevRate = s_rate; s_prevFree = s_free; s_noteFrame = frame; s_rate = 0; s_free = false; }
            if (needsDisplayRate) s_free = true;
            else if (clipRate > s_rate) s_rate = clipRate;
            if (s_runner == null)
            {
                var go = new GameObject("Splat Clip Frame Rate") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(go);
                s_runner = go.AddComponent<Runner>();
            }
        }

        static void Apply()
        {
            // clips say that they play from Update or from LateUpdate, before or after this runs: what was said in this frame
            // so far and in the frame before both count
            int frame = Time.frameCount; double rate = 0; bool free = false, noted = false;
            if (s_noteFrame == frame || s_noteFrame == frame - 1) { noted = true; rate = s_rate; free = s_free; }
            if (s_noteFrame == frame && s_prevFrame == frame - 1) { rate = Math.Max(rate, s_prevRate); free |= s_prevFree; }
            int want = noted && !free && rate > 0 && AppliesHere ? Math.Max(Math.Max(1, MinimumRate), (int)Math.Ceiling(rate - 0.01)) : 0;
            int now = Application.targetFrameRate;
            if (want > 0)
            {
                // the application's own setting: what was there before the cap, or what the application set while the cap was on
                if (!s_applied || now != s_set) s_saved = now;
                int target = s_saved > 0 && s_saved < want ? s_saved : want;
                if (now != target) Application.targetFrameRate = target;
                // the delivered rate is measured from the frames drawn under one and the same cap
                if (!s_applied || target != s_set) s_clock.Reset(); else s_clock.Feed(Time.unscaledDeltaTime);
                s_applied = true; s_set = target;
            }
            else if (s_applied)
            {
                if (now == s_set) Application.targetFrameRate = s_saved;
                s_applied = false; s_clock.Reset();
            }
        }

        [AddComponentMenu("")]
        sealed class Runner : MonoBehaviour
        {
            void LateUpdate() { Apply(); }
            void OnDestroy() { if (s_applied && Application.targetFrameRate == s_set) Application.targetFrameRate = s_saved; s_applied = false; s_clock.Reset(); s_runner = null; }
        }
    }

    /// <summary>The frame intervals drawn under the cap and the lock decision of <see cref="SplatClipFrameRate.Step"/> (no Unity state; tested on its own).</summary>
    internal sealed class ClipStepClock
    {
        internal const int Window = 32, Needed = 16;
        readonly double[] _ring = new double[Window], _sorted = new double[Window];
        int _count, _head;

        public void Reset() { _count = 0; _head = 0; }

        /// <summary>One drawn frame's interval in seconds; hitches (over 0.25 s) and empty frames are left out.</summary>
        public void Feed(double interval)
        {
            if (!(interval > 0) || interval > 0.25) return;
            _ring[_head] = interval; _head = (_head + 1) % Window; if (_count < Window) _count++;
        }

        /// <summary>Frames a second from the median interval, 0 until <see cref="Needed"/> frames were fed.</summary>
        public double MedianRate
        {
            get
            {
                if (_count < Needed) return 0;
                Array.Copy(_ring, _sorted, _count); Array.Sort(_sorted, 0, _count);
                double m = _count % 2 == 1 ? _sorted[_count / 2] : 0.5 * (_sorted[_count / 2 - 1] + _sorted[_count / 2]);
                return m > 0 ? 1.0 / m : 0;
            }
        }

        /// <summary><paramref name="capRate"/>: the rate the cap asks for now, 0 when it is not in force.</summary>
        public double Step(double clipRate, double deltaTime, double capRate, bool lockOn, float timeScale, double tolerance)
        {
            if (!(deltaTime > 0) || !(clipRate > 0)) return 0;
            if (capRate > 0 && lockOn && timeScale == 1f && Math.Abs(capRate - clipRate) <= tolerance * clipRate)
            {
                // the cap holds the display at this clip's rate: locked, unless the display measurably delivers another rate
                double r = MedianRate;
                if (r == 0 || Math.Abs(r - clipRate) <= tolerance * clipRate) return 1.0;
            }
            return deltaTime * clipRate;
        }
    }
}
