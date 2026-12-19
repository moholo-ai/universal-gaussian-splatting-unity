// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using G = Moholo.UniversalGaussianSplatting.Editor.MoholoInspectorGUI;

namespace Moholo.UniversalGaussianSplatting.Editor
{
    /// <summary>
    /// The Universal Gaussian Renderer's settings in groups. Drawn by the renderer's own inspector (a renderer used on its
    /// own) and inside the Universal Gaussian Splatting inspector, which shows the settings of the renderer it drives.
    /// </summary>
    public static class RendererSections
    {
        /// <summary>The renderer's path for the last frame: sort, view pass, off-screen layer, packed data, SH colour pass.</summary>
        public static string ActivePath(UniversalGaussianRenderer r)
        {
            if (r == null) return "";
            string s = SortName(r.ActiveSortMode);
            if (r.ActiveSortMode == SplatSortMode.CpuCounting && !string.IsNullOrEmpty(r.CpuSortPath)) s += " (" + r.CpuSortPath + ")";
            if (r.ViewPassActive) s += " + view pass";
            if (r.OffscreenActive) s += " + layer";
            if (r.PackedActive) s += " + packed";
            if (r.ShColorActive) s += " + SH colour pass";
            return s;
        }

        static string SortName(SplatSortMode m)
        {
            switch (m)
            {
                case SplatSortMode.CpuCounting: return "CPU sort";
                case SplatSortMode.GpuRadix: return "GPU radix sort";
                case SplatSortMode.GpuCounting: return "GPU counting sort";
                case SplatSortMode.GpuBitonic: return "GPU bitonic sort";
                default: return m.ToString();
            }
        }

        /// <summary>Size, colour and the two settings that trade picture for speed. <paramref name="player"/> may be null.</summary>
        public static void Appearance(SerializedObject r, SerializedObject player, BuildTarget bt)
        {
            G.Field(r, "splatScale", bt);
            G.Field(r, "opacityScale", bt);
            G.Field(r, "maxShDegree", bt);
            if (player != null) G.Field(player, "shBandTolerance", bt);
            G.Field(r, "antialiasing", bt);
            G.Field(r, "flipY", bt);

            G.SubHeading("Changes the image", "Draws fewer pixels of each splat (never fewer splats): faster, but the picture is no longer exact. 0 = off (exact).");
            G.Field(r, "maxExtentSigma", bt);
            SerializedProperty ext = r.FindProperty("maxExtentSigma");
            bool changed = (ext != null && ext.floatValue > 0f) ||
                           (player != null && player.FindProperty("shBandTolerance") != null && player.FindProperty("shBandTolerance").floatValue > 0f);
            if (changed) G.WarnLine("On: the picture differs from the exact image (faster). Set to 0 for the exact image.");
            else G.NoteLine("Off: the image is exact.");
        }

        /// <summary>The performance settings as four groups of their own: Sorting, Culling, Drawing and Web Builds. Every Auto
        /// option shows its value for the active build target; none of them changes the image.</summary>
        public static void PerformanceGroups(SerializedObject r, string keyPrefix, BuildTarget bt)
        {
            string auto = "Auto takes the best known value for " + SplatPlatformOptions.TargetName(bt, SplatPlatformOptions.Predict(bt)) +
                          "; the device decides at run time. These settings change speed only, never the image.";

            bool open = G.BeginGroup(keyPrefix + ".Sorting", "Sorting", "How the gaussians are ordered back to front. " + auto, false);
            if (open)
            {
                G.Field(r, "sortMode", bt);
                G.Field(r, "resortOnMove", bt);
                G.SubHeading("CPU sort");
                G.Field(r, "threadedSort", bt);
                G.Field(r, "sortThreads", bt);
                G.Field(r, "sortBits", bt);
                G.Field(r, "slicedSortBudgetMs", bt);
                G.SubHeading("GPU sort");
                G.Field(r, "radixPasses", bt);
                G.Field(r, "radixBlockSize", bt);
                G.Field(r, "tileRankSplit", bt);
            }
            G.EndGroup(open);

            open = G.BeginGroup(keyPrefix + ".Culling", "View Pass & Culling",
                "Compute pass that projects, culls and colours each gaussian once per frame (devices with compute shaders). " + auto, false);
            if (open)
            {
                G.Field(r, "viewPass", bt);
                using (new EditorGUI.DisabledScope(r.FindProperty("viewPass") != null && !r.FindProperty("viewPass").boolValue))
                {
                    G.Field(r, "viewPassMinGaussians", bt);
                    G.Field(r, "clusterCulling", bt);
                    G.Field(r, "clusterMinGaussians", bt);
                }
            }
            G.EndGroup(open);

            open = G.BeginGroup(keyPrefix + ".Drawing", "Drawing", "How the splats are submitted and where they are blended. " + auto, false);
            if (open)
            {
                G.Field(r, "target", bt);
                G.Field(r, "renderQueueOffset", bt);
                G.Field(r, "transparencySurfaces", bt);
                G.Field(r, "indexedQuads", bt);
                G.Field(r, "triangleSplats", bt);
                G.Field(r, "discardBelowCutoff", bt);
            }
            G.EndGroup(open);

            open = G.BeginGroup(keyPrefix + ".Web", "Web Builds", "WebGL2 and WebGPU builds. " + auto, false);
            if (open) G.Field(r, "webDirectUpload", bt);
            G.EndGroup(open);
        }

        /// <summary>What a headset build does with the renderer: settings are shared with every other camera.</summary>
        public static void Xr(UniversalGaussianRenderer renderer, BuildTarget bt)
        {
            bool loader = SplatPlatformOptions.HasXrLoader(bt);
            G.InfoRow("XR Loader", loader ? "Active for " + bt : "None for " + bt,
                "XR Plug-in Management: whether a loader is enabled for the active build target.");
            G.NoteLine("Headset cameras project both eyes in one view pass. The off-screen layer and cluster culling are used by " +
                       "single-view cameras only. There are no XR-only settings: Auto values follow the headset's device class " +
                       "(for example the sort and the off-screen layer).");
        }

        /// <summary>Settings for measurements and the counters of the last frames.</summary>
        public static void Diagnostics(SerializedObject r, UniversalGaussianRenderer renderer, BuildTarget bt)
        {
            G.Field(r, "freezeSort", bt);
            G.Field(r, "debugMode", bt);
            if (renderer == null || renderer.Count == 0) return;
            G.InfoRow("Path", ActivePath(renderer), "Sort and draw path of the last frame.");
            G.InfoRow("Last Sort", renderer.LastSortMilliseconds.ToString("F1") + " ms", "Time of the last sort.");
            G.InfoRow("Sorts / Submits", renderer.SortCount.ToString("N0") + " / " + renderer.SubmitCount.ToString("N0"));
            Bounds b = renderer.LocalBounds;
            G.InfoRow("Bounds", b.size.ToString("F2"), "Size of every gaussian's centre box, in the data's units.");
            G.InfoRow("Core Bounds", renderer.CoreBounds.size.ToString("F2"), "Size of the box that holds most of the scene (outliers left out).");
        }

        /// <summary>The renderer's own status line: count, SH degree and path.</summary>
        public static void Status(UniversalGaussianRenderer r)
        {
            var parts = new List<string>();
            if (r.Count == 0) { parts.Add("No data"); G.Status(G.Tone.Neutral, parts, null, null); return; }
            parts.Add(r.Count.ToString("N0") + " gaussians");
            parts.Add("SH " + r.ShDegree);
            if (r.SortCount > 0) parts.Add(ActivePath(r));
            G.Status(G.Tone.Good, parts, null, null);
        }
    }

    /// <summary>Inspector of a Universal Gaussian Renderer used on its own (with the player it is drawn inside the player's inspector).</summary>
    [CustomEditor(typeof(UniversalGaussianRenderer))]
    public sealed class UniversalGaussianRendererEditor : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint() { return Application.isPlaying; }

        public override void OnInspectorGUI()
        {
            var r = (UniversalGaussianRenderer)target;
            serializedObject.Update();
            BuildTarget bt = EditorUserBuildSettings.activeBuildTarget;
            G.Header("Universal Gaussian Renderer");
            RendererSections.Status(r);
            if (r.GetComponent<UniversalGaussianSplatting>() != null)
                G.NoteLine("Driven by the Universal Gaussian Splatting component on this GameObject, whose inspector also shows these settings.");

            bool open = G.BeginGroup("Renderer.Appearance", "Appearance", "Size, opacity, colour detail and the settings that change the image.", true);
            if (open) RendererSections.Appearance(serializedObject, null, bt);
            G.EndGroup(open);
            RendererSections.PerformanceGroups(serializedObject, "Renderer", bt);
            open = G.BeginGroup("Renderer.Xr", "XR", "Headsets.", false);
            if (open) RendererSections.Xr(r, bt);
            G.EndGroup(open);
            open = G.BeginGroup("Renderer.Diagnostics", "Diagnostics", "Settings for measurements and the counters of the last frames.", false);
            if (open) RendererSections.Diagnostics(serializedObject, r, bt);
            G.EndGroup(open);
            serializedObject.ApplyModifiedProperties();
        }
    }
}
