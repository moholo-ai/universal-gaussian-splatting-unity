// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Moholo.UniversalGaussianSplatting.Editor
{
    /// <summary>
    /// The platform defaults table seen from the editor: what each Auto option resolves to for a build target (shown in the
    /// inspector, refreshed when the active build target changes), logged at every build, and baked into the build for what
    /// a device check cannot tell. The device the player runs on stays the source of truth.
    /// </summary>
    public static class SplatPlatformOptions
    {
        /// <summary>The device a build target is expected to run on. GPU vendor, cores and memory are unknown.</summary>
        public static SplatDevice Predict(BuildTarget target)
        {
            var d = new SplatDevice { Compute = true };
            switch (target)
            {
                case BuildTarget.StandaloneWindows: case BuildTarget.StandaloneWindows64: d.Platform = SplatPlatformClass.Windows; break;
                case BuildTarget.StandaloneOSX: d.Platform = SplatPlatformClass.MacOS; break;
                case BuildTarget.StandaloneLinux64: d.Platform = SplatPlatformClass.Linux; break;
                case BuildTarget.iOS: d.Platform = SplatPlatformClass.IOS; d.Mobile = true; break;
                case BuildTarget.Android: d.Platform = SplatPlatformClass.AndroidPhone; d.Mobile = true; break;
                case BuildTarget.VisionOS: d.Platform = SplatPlatformClass.VisionOS; d.Mobile = true; d.Headset = true; break;
                case BuildTarget.WebGL: d.Platform = SplatPlatformClass.Web; break;
                default: d.Platform = SplatPlatformClass.Unknown; break;
            }
            GraphicsDeviceType[] apis = null;
            try { apis = PlayerSettings.GetGraphicsAPIs(target); } catch (Exception) { }
            if (apis != null && apis.Length > 0)
            {
                d.Api = SplatDeviceInfo.ApiOf(apis[0]);
                if (target == BuildTarget.WebGL && d.Api == SplatGraphicsApi.OpenGLES3) d.Api = SplatGraphicsApi.WebGL2;
            }
            if (d.Api == SplatGraphicsApi.WebGL2) d.Compute = false;
            if (HasXrLoader(target))
            {
                d.Headset = true;
                if (d.Platform == SplatPlatformClass.AndroidPhone) d.Platform = SplatPlatformClass.AndroidXR;
            }
            return d;
        }

        /// <summary>True when XR Plug-in Management has a loader enabled for the target (looked up by reflection; the package is optional).</summary>
        public static bool HasXrLoader(BuildTarget target)
        {
            try
            {
                Type t = Type.GetType("UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget, Unity.XR.Management.Editor");
                MethodInfo m = t != null ? t.GetMethod("XRGeneralSettingsForBuildTarget", BindingFlags.Public | BindingFlags.Static) : null;
                object settings = m != null ? m.Invoke(null, new object[] { BuildPipeline.GetBuildTargetGroup(target) }) : null;
                if (settings == null) return false;
                object manager = settings.GetType().GetProperty("Manager") != null ? settings.GetType().GetProperty("Manager").GetValue(settings) : null;
                if (manager == null) return false;
                var loaders = manager.GetType().GetProperty("activeLoaders") != null ? manager.GetType().GetProperty("activeLoaders").GetValue(manager) as ICollection : null;
                return loaders != null && loaders.Count > 0;
            }
            catch (Exception) { return false; }
        }

        public static string TargetName(BuildTarget target, SplatDevice d)
        {
            string name;
            switch (d.Platform)
            {
                case SplatPlatformClass.Windows: name = "Windows"; break;
                case SplatPlatformClass.MacOS: name = "macOS"; break;
                case SplatPlatformClass.Linux: name = "Linux"; break;
                case SplatPlatformClass.IOS: name = "iOS"; break;
                case SplatPlatformClass.AndroidPhone: name = "Android"; break;
                case SplatPlatformClass.AndroidXR: name = "Android XR"; break;
                case SplatPlatformClass.VisionOS: name = "visionOS"; break;
                case SplatPlatformClass.Web: name = "Web"; break;
                default: name = target.ToString(); break;
            }
            return d.Api != SplatGraphicsApi.Unknown ? name + " / " + d.Api : name;
        }

        /// <summary>
        /// "Auto: ..." for a renderer or player property whose value is its automatic one, for the target; null when the
        /// property is not an automatic option or is set explicitly.
        /// </summary>
        public static string AutoLabel(SerializedProperty p, BuildTarget target)
        {
            if (p == null) return null;
            bool auto;
            switch (p.propertyType)
            {
                case SerializedPropertyType.Enum: auto = p.enumValueIndex == 0; break;
                case SerializedPropertyType.Integer: auto = p.name == "viewPassMinGaussians" || p.name == "clusterMinGaussians" ? p.intValue < 0 : p.intValue == 0; break;
                case SerializedPropertyType.Float: auto = p.floatValue <= 0f; break;
                default: auto = false; break;
            }
            return auto ? AutoLabel(p.name, target) : null;
        }

        /// <summary>What option <paramref name="option"/> (a field name) resolves to on Auto for the target; null when it is not an automatic option.</summary>
        public static string AutoLabel(string option, BuildTarget target)
        {
            SplatDevice d = Predict(target);
            string on = " on " + TargetName(target, d);
            SplatDevice other = d; other.Vendor = SplatGpuVendor.Other;
            SplatDevice nvidia = d; nvidia.Vendor = SplatGpuVendor.Nvidia;
            SplatDefaults r = SplatPlatformDefaults.Resolve(other), rn = SplatPlatformDefaults.Resolve(nvidia);
            var iv = CultureInfo.InvariantCulture;
            switch (option)
            {
                case "sortMode": return "Auto: " + (r.GpuSort ? "GPU radix, " + Passes(r) : "CPU counting sort on worker threads" + (r.GpuSortMinGaussians > 0 ? "; GPU radix from " + r.GpuSortMinGaussians.ToString("N0", iv) + " gaussians" : "")) + on;
                case "radixPasses": return "Auto: " + Passes(r) + on;
                case "radixBlockSize": return "Auto: from the scene size (128 / 256 / 1024)" + on;
                case "viewPassMinGaussians":
                    if (!r.ViewPassApi) return "Auto: no view pass" + on + " (the API cannot run it)";
                    return "Auto: " + r.ViewPassMinGaussians.ToString("N0", iv) + (rn.ViewPassMinGaussians != r.ViewPassMinGaussians ? " (" + rn.ViewPassMinGaussians.ToString("N0", iv) + " on NVIDIA GPUs)" : "") + on;
                case "target": return "Auto: " + (r.Offscreen ? "off-screen layer (single-view cameras, built-in pipeline)" : "direct") + on;
                case "indexedQuads": return "Auto: " + (r.IndexedQuads ? "on" : "off") + on;
                case "sortThreads": return "Auto: " + (d.Platform == SplatPlatformClass.Web ? "1 (no threads)" : "cores - 1, at most 12") + on;
                case "readAhead": return "Auto: " + (d.Platform == SplatPlatformClass.Web ? "1" : "cores - 2, between 2 and 8") + on;
                case "maxGaussians": return "No effect: every gaussian is drawn; streamed levels follow the authored distances.";
                case "slicedSortBudgetMs": return "Auto: " + r.SlicedSortBudgetMs.ToString("0.#", iv) + " ms" + on + (d.Platform == SplatPlatformClass.Web ? "" : " (used only without threads)");
                case "resortOnMove": return "Auto: " + (r.ResortOnMove ? "on" : "off") + on;
                case "webDirectUpload": return "Auto: " + (r.WebDirectUpload ? "on" : "off") + on + (d.Platform == SplatPlatformClass.Web ? "" : " (browsers only)");
                case "clusterCulling": return "Auto: " + (r.ClusterCulling ? "on from " + r.ClusterMinGaussians.ToString("N0", iv) + " gaussians" : "off") + on;
                case "clusterMinGaussians": return "Auto: " + r.ClusterMinGaussians.ToString("N0", iv) + on;
                case "triangleSplats": return "Auto: " + (r.TriangleSplats ? "on with cluster culling (quads when many splats are large)" : "off") + on;
                case "tileRankSplit": return "Auto: " + (r.TileRankSplit ? "on" : "off") + on;
                case "discardBelowCutoff": return "Auto: " + (r.DiscardBelowCutoff ? "on" : "off") + on;
                case "antialiasing": return "Auto: follows the source file";
                default: return null;
            }
        }

        static string Passes(SplatDefaults r)
        {
            if (!r.TiledRadix) return "per block";
            return r.TiledRadixMaxGaussians < int.MaxValue
                ? "tiled below " + r.TiledRadixMaxGaussians.ToString("N0", CultureInfo.InvariantCulture) + " gaussians, per block of " + r.LargeRadixBlock.ToString(CultureInfo.InvariantCulture) + " above"
                : "tiled";
        }

        /// <summary>Every automatic option for the target, one line: the build log and the platform-switch log.</summary>
        public static string Summary(BuildTarget target)
        {
            SplatDevice d = Predict(target);
            SplatDevice other = d; other.Vendor = SplatGpuVendor.Other;
            SplatDevice nvidia = d; nvidia.Vendor = SplatGpuVendor.Nvidia;
            SplatDefaults r = SplatPlatformDefaults.Resolve(other), rn = SplatPlatformDefaults.Resolve(nvidia);
            string s = "target=" + target + " device=[" + d + "] " + r;
            if (rn.ViewPassMinGaussians != r.ViewPassMinGaussians) s += " viewPassOnNvidia=from " + rn.ViewPassMinGaussians.ToString(CultureInfo.InvariantCulture);
            return s;
        }
    }

    /// <summary>Platform switch: the inspector's Auto values follow the new target; the defaults are logged.</summary>
    sealed class SplatPlatformSwitch : IActiveBuildTargetChanged
    {
        public int callbackOrder { get { return 0; } }

        public void OnActiveBuildTargetChanged(BuildTarget previousTarget, BuildTarget newTarget)
        {
            Debug.Log("SPLAT_DEFAULTS switch " + SplatPlatformOptions.Summary(newTarget));
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
    }

    /// <summary>
    /// Build: the defaults for the target are logged, every splat renderer in the built scenes is listed with its Auto
    /// options and their values, and the target's device class is baked (Resources/MoholoSplatBuildDefaults) so the player
    /// can fill what its own device check cannot tell. Options set explicitly are never changed.
    /// </summary>
    sealed class SplatBuildDefaults : IPreprocessBuildWithReport, IPostprocessBuildWithReport, IProcessSceneWithReport
    {
        public const string Folder = "Assets/MoholoSplatBuild";
        const string BuildReceipt = "Library/MoholoSplatBuildDefaults.txt";
        const string ResourcesFolder = Folder + "/Resources";
        static string BakedPath { get { return ResourcesFolder + "/" + SplatDeviceInfo.BakedResource + ".txt"; } }

        public int callbackOrder { get { return 0; } }

        public void OnPreprocessBuild(BuildReport report)
        {
            BuildTarget target = report.summary.platform;
            SplatDevice d = SplatPlatformOptions.Predict(target);
            Debug.Log("SPLAT_DEFAULTS build " + SplatPlatformOptions.Summary(target));
            RemoveBaked();
            if (File.Exists(BakedPath) || File.Exists(BakedPath + ".meta"))
                throw new BuildFailedException("A project asset already occupies " + BakedPath + ". Move it before building.");
            string text = "# Generated by Moholo Universal Splatting for this build.\n" + SplatDeviceInfo.Format(d);
            Directory.CreateDirectory(ResourcesFolder);
            using (var stream = new FileStream(BakedPath, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream)) writer.Write(text);
            File.WriteAllText(BuildReceipt, text);
            AssetDatabase.ImportAsset(BakedPath, ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("SPLAT_DEFAULTS baked " + BakedPath + " [" + d + "]");
        }

        public void OnPostprocessBuild(BuildReport report) { RemoveBaked(); }

        public static void RemoveBaked()
        {
            // A failed build may leave a generated file behind. Preserve any user edits and siblings.
            if (!File.Exists(BuildReceipt)) return;
            if (File.Exists(BakedPath) && new FileInfo(BakedPath).Length <= 4096 &&
                File.ReadAllText(BakedPath) == File.ReadAllText(BuildReceipt))
            {
                if (!AssetDatabase.DeleteAsset(BakedPath)) return;
            }
            File.Delete(BuildReceipt);
        }

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null) return; // entering play mode, not a build
            BuildTarget target = report.summary.platform;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (UniversalGaussianRenderer r in root.GetComponentsInChildren<UniversalGaussianRenderer>(true))
                {
                    var so = new SerializedObject(r);
                    var sb = new StringBuilder();
                    SerializedProperty it = so.GetIterator();
                    for (bool enter = true; it.NextVisible(enter); enter = false)
                    {
                        string label = SplatPlatformOptions.AutoLabel(it, target);
                        if (label != null) sb.Append(' ').Append(it.name).Append("=[").Append(label).Append(']');
                    }
                    Debug.Log("SPLAT_DEFAULTS scene=" + scene.name + " object=" + r.gameObject.name + (sb.Length > 0 ? sb.ToString() : " (no option on Auto)"));
                }
        }
    }

    /// <summary>A build that failed before its post-process step leaves the baked file behind: remove it on the next editor load.</summary>
    [InitializeOnLoad]
    static class SplatBuildDefaultsCleanup
    {
        static SplatBuildDefaultsCleanup()
        {
            EditorApplication.delayCall += () => { if (!BuildPipeline.isBuildingPlayer) SplatBuildDefaults.RemoveBaked(); };
        }
    }
}
