// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// The device the player runs on, as <see cref="SplatPlatformDefaults"/> sees it, and the defaults it resolves to.
    /// Read from the real device at run time (the source of truth); what the device check cannot tell is filled from the
    /// defaults baked for the build target (Resources/MoholoSplatBuildDefaults, written by the editor during a build).
    /// </summary>
    public static class SplatDeviceInfo
    {
        /// <summary>Name of the text resource the build bakes.</summary>
        public const string BakedResource = "MoholoSplatBuildDefaults";

        static bool s_read;
        static SplatDevice s_device;
        static SplatDevice? s_baked;
        static readonly SplatDefaults[] s_defaults = new SplatDefaults[2];

        /// <summary>The device, with the headset state as it is now (XR can start after the first frame).</summary>
        public static SplatDevice Current
        {
            get
            {
                Read();
                SplatDevice d = s_device;
                if (SplatXr.Enabled) d.Headset = true;
                if (d.Platform == SplatPlatformClass.AndroidPhone && d.Headset) d.Platform = SplatPlatformClass.AndroidXR;
                return d;
            }
        }

        /// <summary>The defaults baked into this build for its target, or null (editor, or a build made without the package's build step).</summary>
        public static SplatDevice? Baked { get { Read(); return s_baked; } }

        /// <summary>What every automatic option resolves to on this device now.</summary>
        public static SplatDefaults Defaults
        {
            get
            {
                SplatDevice d = Current;
                int i = d.Headset ? 1 : 0;
                return s_defaults[i] ?? (s_defaults[i] = SplatPlatformDefaults.Resolve(d));
            }
        }

        static void Read()
        {
            if (s_read) return;
            s_read = true;
            var d = new SplatDevice
            {
                Platform = PlatformOf(Application.platform),
                Api = ApiOf(SystemInfo.graphicsDeviceType),
                Vendor = SystemInfo.graphicsDeviceVendorID == 0x10DE ? SplatGpuVendor.Nvidia : SystemInfo.graphicsDeviceVendorID != 0 ? SplatGpuVendor.Other : SplatGpuVendor.Unknown,
                Mobile = Application.isMobilePlatform,
                Compute = GpuDepthSorter.Supported,
                Cores = SystemInfo.processorCount,
                MemoryMB = SystemInfo.systemMemorySize,
            };
#if !UNITY_EDITOR
            TextAsset t = Resources.Load<TextAsset>(BakedResource);
            if (t != null)
            {
                SplatDevice b;
                if (TryParse(t.text, out b)) { s_baked = b; d = d.FilledFrom(b); }
                Resources.UnloadAsset(t);
            }
#endif
            s_device = d;
        }

        /// <summary>Forgets the cached device (tests).</summary>
        public static void Reset() { s_read = false; s_baked = null; s_defaults[0] = s_defaults[1] = null; }

        public static SplatPlatformClass PlatformOf(RuntimePlatform p)
        {
            switch (p)
            {
                case RuntimePlatform.WindowsPlayer: case RuntimePlatform.WindowsEditor: return SplatPlatformClass.Windows;
                case RuntimePlatform.OSXPlayer: case RuntimePlatform.OSXEditor: return SplatPlatformClass.MacOS;
                case RuntimePlatform.LinuxPlayer: case RuntimePlatform.LinuxEditor: return SplatPlatformClass.Linux;
                case RuntimePlatform.IPhonePlayer: return SplatPlatformClass.IOS;
                case RuntimePlatform.Android: return SplatPlatformClass.AndroidPhone;
                case RuntimePlatform.VisionOS: return SplatPlatformClass.VisionOS;
                case RuntimePlatform.WebGLPlayer: return SplatPlatformClass.Web;
                default: return SplatPlatformClass.Unknown;
            }
        }

        public static SplatGraphicsApi ApiOf(GraphicsDeviceType t)
        {
            switch (t)
            {
                case GraphicsDeviceType.Direct3D11: return SplatGraphicsApi.Direct3D11;
                case GraphicsDeviceType.Direct3D12: return SplatGraphicsApi.Direct3D12;
                case GraphicsDeviceType.Vulkan: return SplatGraphicsApi.Vulkan;
                case GraphicsDeviceType.Metal: return SplatGraphicsApi.Metal;
                case GraphicsDeviceType.OpenGLCore: return SplatGraphicsApi.OpenGLCore;
                case GraphicsDeviceType.OpenGLES3: return Application.platform == RuntimePlatform.WebGLPlayer ? SplatGraphicsApi.WebGL2 : SplatGraphicsApi.OpenGLES3;
                case GraphicsDeviceType.WebGPU: return SplatGraphicsApi.WebGPU;
                case GraphicsDeviceType.Null: return SplatGraphicsApi.Unknown;
                default: return SplatGraphicsApi.Other;
            }
        }

        /// <summary>The baked text: one key=value per line.</summary>
        public static string Format(SplatDevice d)
        {
            var iv = CultureInfo.InvariantCulture;
            return "platform=" + d.Platform + "\napi=" + d.Api + "\nvendor=" + d.Vendor + "\nmobile=" + (d.Mobile ? 1 : 0) + "\nheadset=" + (d.Headset ? 1 : 0) +
                   "\ncores=" + d.Cores.ToString(iv) + "\nmemoryMB=" + d.MemoryMB.ToString(iv) + "\n";
        }

        public static bool TryParse(string text, out SplatDevice d)
        {
            d = default(SplatDevice);
            if (string.IsNullOrEmpty(text)) return false;
            bool any = false;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim(); int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                int n; int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                switch (k)
                {
                    case "platform": SplatPlatformClass p; if (Enum.TryParse(v, out p)) { d.Platform = p; any = true; } break;
                    case "api": SplatGraphicsApi a; if (Enum.TryParse(v, out a)) d.Api = a; break;
                    case "vendor": SplatGpuVendor g; if (Enum.TryParse(v, out g)) d.Vendor = g; break;
                    case "mobile": d.Mobile = n != 0; break;
                    case "headset": d.Headset = n != 0; break;
                    case "cores": d.Cores = n; break;
                    case "memoryMB": d.MemoryMB = n; break;
                }
            }
            return any;
        }
    }
}
