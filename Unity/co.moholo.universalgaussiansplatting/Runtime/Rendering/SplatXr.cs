// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// The XR settings the renderer reads, without a package dependency: UnityEngine.XR.XRSettings is in the VR module up to
    /// Unity 6000.3 and in the XR module from Unity 6000.6 (which no longer has a VR module). The assembly defines
    /// MOHOLO_VR_MODULE / MOHOLO_XR_MODULE when those modules are in the project (versionDefines); without them there is no
    /// XR and these report "no headset" and the camera's own size.
    /// </summary>
    static class SplatXr
    {
#if MOHOLO_VR_MODULE || (MOHOLO_XR_MODULE && UNITY_6000_6_OR_NEWER)
        public static bool Enabled { get { return UnityEngine.XR.XRSettings.enabled; } }
        public static int EyeWidth(Camera camera) { return UnityEngine.XR.XRSettings.eyeTextureWidth; }
        public static int EyeHeight(Camera camera) { return UnityEngine.XR.XRSettings.eyeTextureHeight; }
        /// <summary>The headset's refresh rate, 0 without a headset.</summary>
        public static float RefreshRate
        {
            get
            {
                if (!UnityEngine.XR.XRSettings.enabled) return 0f;
                // the display subsystem's own rate; the older device property only where a provider does not report one
                SubsystemManager.GetSubsystems(s_displays);
                for (int i = 0; i < s_displays.Count; i++) { float r; if (s_displays[i].running && s_displays[i].TryGetDisplayRefreshRate(out r) && r > 0f) return r; }
#if MOHOLO_VR_MODULE
#pragma warning disable 0618
                return UnityEngine.XR.XRDevice.refreshRate;
#pragma warning restore 0618
#else
                return 0f;
#endif
            }
        }
        static readonly System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem> s_displays = new System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem>();
        /// <summary>Share of the eye buffers that is drawn and shown (1 = all); changing it reallocates nothing.</summary>
        public static float ViewportScale { get { return UnityEngine.XR.XRSettings.renderViewportScale; } set { if (UnityEngine.XR.XRSettings.enabled) UnityEngine.XR.XRSettings.renderViewportScale = Mathf.Clamp(value, 0.1f, 1f); } }
#else
        public static bool Enabled { get { return false; } }
        public static int EyeWidth(Camera camera) { return camera.pixelWidth; }
        public static int EyeHeight(Camera camera) { return camera.pixelHeight; }
        public static float RefreshRate { get { return 0f; } }
        public static float ViewportScale { get { return 1f; } set { } }
#endif
    }
}
