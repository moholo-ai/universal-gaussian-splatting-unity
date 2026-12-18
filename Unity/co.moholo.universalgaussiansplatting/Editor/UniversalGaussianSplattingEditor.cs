// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using G = Moholo.UniversalGaussianSplatting.Editor.MoholoInspectorGUI;

namespace Moholo.UniversalGaussianSplatting.Editor
{
    [CustomEditor(typeof(UniversalGaussianSplatting))]
    public sealed class UniversalGaussianSplattingEditor : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint()
        {
            var p = (UniversalGaussianSplatting)target;
            return p.Status == SplatPlayerStatus.Loading || p.Status == SplatPlayerStatus.Playing || (p.Source is IViewDependentSource && p.StreamProgress < 1f);
        }

        SerializedObject _rendererObject;

        public override void OnInspectorGUI()
        {
            var player = (UniversalGaussianSplatting)target;
            serializedObject.Update();
            UniversalGaussianRenderer renderer = player.Renderer;
            if (_rendererObject == null || _rendererObject.targetObject != renderer) _rendererObject = renderer != null ? new SerializedObject(renderer) : null;
            if (_rendererObject != null) _rendererObject.Update();
            BuildTarget bt = EditorUserBuildSettings.activeBuildTarget;

            G.Header("Moholo Universal Splatting");
            StatusLine(player, renderer);

            // ---- Source: an imported asset, or one path / URL (with a file picker)
            bool sourceChanged = false;
            bool open = G.BeginGroup("Player.Source", "Source", "What to show: an imported splat asset, or a file path or URL.", true);
            if (open)
            {
                EditorGUI.BeginChangeCheck();
                G.Field(serializedObject, "asset", bt);
                SourceRow(player);
                sourceChanged = EditorGUI.EndChangeCheck();
                if (player.asset != null) G.NoteLine("The asset is used; File or URL is kept for when the asset is cleared.");
                else if (IsLocalPath(player.source))
                    EditorGUILayout.HelpBox("This path depends on files on this machine. To include the data in a build, assign an imported asset or put the files in Assets/StreamingAssets and choose the file again.", MessageType.Warning);
                G.Field(serializedObject, "openOnEnable", bt);
            }
            G.EndGroup(open);

            // ---- Playback: animated sources only (a loaded still scene has nothing to play; before a source is loaded the
            // group shows when the source looks animated, e.g. a frame sequence)
            GaussianSourceInfo playInfo = player.Info;
            bool animated = playInfo != null ? playInfo.IsAnimated : LooksAnimated(player);
            open = animated && G.BeginGroup("Player.Playback", "Playback", "Animated sources: start, loop, position and frames decoded ahead.", true);
            if (open)
            {
                G.Field(serializedObject, "autoPlay", bt);
                G.Field(serializedObject, "loop", bt);
                G.Field(serializedObject, "previewInEditor", bt);
                if (playInfo != null && playInfo.IsAnimated && playInfo.FrameRate > 0f)
                {
                    float length = (float)(playInfo.FrameCount / playInfo.FrameRate);
                    EditorGUI.BeginChangeCheck();
                    float t = EditorGUILayout.Slider(new GUIContent("Time (s)", "Position in the animation. Moving it shows that frame."), (float)player.Time, 0f, length);
                    if (EditorGUI.EndChangeCheck()) player.Seek(t);
                }
                G.Field(serializedObject, "readAhead", bt);
            }
            if (animated) G.EndGroup(open);

            if (_rendererObject != null)
            {
                // ---- Appearance
                open = G.BeginGroup("Player.Appearance", "Appearance", "Size, opacity, colour detail and the settings that change the image.", true);
                if (open) RendererSections.Appearance(_rendererObject, serializedObject, bt);
                G.EndGroup(open);

                // ---- Performance: Sorting, View Pass & Culling, Drawing, Web Builds
                RendererSections.PerformanceGroups(_rendererObject, "Player", bt);
            }

            // ---- Masks
            open = G.BeginGroup("Player.Masks", "Masks", "Shapes that keep or remove part of the scene or clip (Splat Mask components).", false);
            if (open)
            {
                UniversalGaussianRenderer mr = player.Renderer;
                int acting = mr != null ? mr.Masks.Count : 0;
                EditorGUILayout.LabelField("Masks acting on this object", acting == 0 ? "none" : acting + (acting >= SplatMaskSet.MaxMasks ? " (the most a renderer takes)" : ""));
                if (animated) G.Field(serializedObject, "maskDiscard", bt); else G.Field(serializedObject, "bakeMasksAtLoad", bt);
                if (player.MaskDiscardActive) EditorGUILayout.LabelField(" ", "decoded frames drop the masked gaussians");
                if (player.MaskedAtLoad > 0) EditorGUILayout.LabelField(" ", player.MaskedAtLoad.ToString("N0") + " gaussians left out at load");
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("Add Mask", "Adds a Splat Mask as a child of this object, placed around its gaussians.")))
                        EditorApplication.ExecuteMenuItem("GameObject/Moholo/Splat Mask");
                    using (new EditorGUI.DisabledScope(player.Source == null || animated || acting == 0))
                        if (GUILayout.Button(new GUIContent("Save Masked Copy...", "Still scenes: writes a PLY file without the gaussians the masks remove (soft edges worked into the opacities).")))
                            SplatMaskEditor.SaveMaskedCopy(player);
                }
            }
            G.EndGroup(open);

            // ---- Loading & Streaming
            open = G.BeginGroup("Player.Loading", "Loading & Streaming", "How a scene appears, and how much of a streamed scene is kept.", false);
            if (open)
            {
                G.Field(serializedObject, "loadEffect", bt);
                using (new EditorGUI.DisabledScope(player.loadEffect == SplatLoadEffect.None))
                    G.Field(serializedObject, "loadEffectSeconds", bt);
                G.Field(serializedObject, "viewCamera", bt);
                if (player.Source is IViewDependentSource)
                {
                    Rect bar = EditorGUI.IndentedRect(GUILayoutUtility.GetRect(1f, 18f, GUILayout.ExpandWidth(true)));
                    EditorGUI.ProgressBar(bar, Mathf.Clamp01(player.StreamProgress), "Streamed " + (player.StreamProgress * 100f).ToString("F0") + " %");
                }
            }
            G.EndGroup(open);

            // ---- XR
            open = G.BeginGroup("Player.Xr", "XR", "Headsets.", false);
            if (open) RendererSections.Xr(renderer, bt);
            G.EndGroup(open);

            // ---- Events
            open = G.BeginGroup("Player.Events", "Events", "Called when a source opens, fails, or the state changes.", false);
            if (open)
            {
                G.Field(serializedObject, "onOpened", bt);
                G.Field(serializedObject, "onError", bt);
                G.Field(serializedObject, "onStatusChanged", bt);
            }
            G.EndGroup(open);

            // ---- Diagnostics
            open = G.BeginGroup("Player.Diagnostics", "Diagnostics", "Settings for measurements and the counters of the open source.", false);
            if (open)
            {
                if (_rendererObject != null) RendererSections.Diagnostics(_rendererObject, renderer, bt);
                G.InfoRow("Plugin API", SplatPlugins.ApiVersion.ToString());
                foreach (var plugin in SplatPlugins.Installed)
                    G.InfoRow(plugin.Name, plugin.Id + "  " + plugin.Version, string.Join(", ", plugin.Extensions));
                if (player.Bytes > 0) G.InfoRow("Read", EditorUtility.FormatBytes(player.Bytes) + " in " + player.LoadMilliseconds.ToString("F0") + " ms");
                GaussianSourceInfo info = player.Info;
                if (info != null && info.IsAnimated) G.InfoRow("Frames Shown / Dropped", player.FramesShown.ToString("N0") + " / " + player.FramesDropped.ToString("N0"));
                if (info != null && !string.IsNullOrEmpty(info.Notes)) G.InfoRow("Notes", info.Notes);
            }
            G.EndGroup(open);

            serializedObject.ApplyModifiedProperties();
            if (_rendererObject != null) _rendererObject.ApplyModifiedProperties();
            if (sourceChanged)
            {
                if (player.asset == null && string.IsNullOrEmpty(player.source)) player.Close();
                else if (player.isActiveAndEnabled) player.Reopen();
            }
        }

        static bool IsLocalPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            return System.IO.Path.IsPathRooted(path) ||
                   path.StartsWith("file:", System.StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase) ||
                   (path.Length > 2 && char.IsLetter(path[0]) && path[1] == ':');
        }

        /// <summary>Before a source is loaded: whether it is an animated kind (a splatv file or frame sequence).</summary>
        static bool LooksAnimated(UniversalGaussianSplatting player)
        {
            if (player.asset != null) return player.asset.FrameCount > 1;
            string s = player.source ?? "";
            if (s.Length == 0) return false;
            string path = s.Split('?', '#')[0].TrimEnd('/', '\\');
            return path.EndsWith(".splatv", System.StringComparison.OrdinalIgnoreCase) || (!path.Contains("://") && System.IO.Directory.Exists(path));
        }

        static void StatusLine(UniversalGaussianSplatting player, UniversalGaussianRenderer r)
        {
            var parts = new List<string>();
            G.Tone tone;
            GUIContent reload = G.IconButton("Refresh", "R", "Reload from the source");
            System.Action onReload = () => player.Reopen();
            bool canReload = player.asset != null || !string.IsNullOrEmpty(player.source);
            switch (player.Status)
            {
                case SplatPlayerStatus.Idle:
                    G.Status(G.Tone.Neutral, new[] { "Nothing open. Set an asset, or a file or URL." }, canReload ? reload : null, onReload);
                    return;
                case SplatPlayerStatus.Loading:
                    G.Status(G.Tone.Busy, new[] { "Loading" + (player.Bytes > 0 ? "  " + EditorUtility.FormatBytes(player.Bytes) : "") }, null, null);
                    return;
                case SplatPlayerStatus.Error:
                    G.Status(G.Tone.Bad, new[] { "Error" }, canReload ? reload : null, onReload);
                    EditorGUILayout.HelpBox(player.Error, MessageType.Error);
                    return;
                default:
                    tone = G.Tone.Good;
                    break;
            }
            GaussianSourceInfo info = player.Info;
            parts.Add(player.Status.ToString());
            if (info != null && !string.IsNullOrEmpty(info.Format)) parts.Add(info.Format);
            if (r != null)
            {
                parts.Add(r.Count.ToString("N0") + " gaussians");
                parts.Add(info != null && info.ShDegree != r.ShDegree ? "SH " + r.ShDegree + " of " + info.ShDegree : "SH " + r.ShDegree);
            }
            if (info != null && info.IsAnimated) parts.Add("frame " + player.Frame + " / " + info.FrameCount + " at " + info.FrameRate.ToString("F0") + " fps");
            if (player.LoadMilliseconds > 0) parts.Add("loaded in " + player.LoadMilliseconds.ToString("F0") + " ms");
            if (r != null && r.SortCount > 0) parts.Add(RendererSections.ActivePath(r));
            G.Status(tone, parts, reload, onReload);
            if (info != null && info.RepairedCount > 0)
                EditorGUILayout.HelpBox(info.RepairedCount.ToString("N0") + " gaussians had invalid values and were made harmless.", MessageType.Warning);
        }

        /// <summary>The path or URL field with a file picker at its end (the picked file fills the field).</summary>
        void SourceRow(UniversalGaussianSplatting player)
        {
            SerializedProperty p = serializedObject.FindProperty("source");
            using (new EditorGUI.DisabledScope(player.asset != null))
            using (new EditorGUILayout.HorizontalScope())
            {
                var label = G.LabelOf(p);
                label.tooltip = "File path, path relative to StreamingAssets, or http(s) URL (in edit mode a URL shows its first frame; it plays in play mode). Formats: " + SplatLoaderRegistry.SupportedSummary();
                EditorGUILayout.DelayedTextField(p, label); // applied on Enter / focus loss, not per keystroke
                if (GUILayout.Button(new GUIContent("...", "Choose a splat file on disk (any supported format)."), EditorStyles.miniButton, GUILayout.Width(26f)))
                {
                    string path = EditorUtility.OpenFilePanelWithFilters("Choose a gaussian splat file", "", new[] { "Gaussian splats", string.Join(",", SplatPlugins.FileExtensions()), "All files", "*" });
                    if (!string.IsNullOrEmpty(path))
                    {
                        p.stringValue = ToProjectFriendly(path);
                        serializedObject.ApplyModifiedProperties(); // before ExitGUI, which ends this inspector pass
                        if (player.isActiveAndEnabled) player.Reopen();
                    }
                    GUIUtility.ExitGUI(); // a modal dialog ran inside a layout group
                }
            }
        }

        /// <summary>Paths inside StreamingAssets are stored relative so the scene works in builds.</summary>
        static string ToProjectFriendly(string path)
        {
            string sa = Application.streamingAssetsPath.Replace('\\', '/');
            string p = path.Replace('\\', '/');
            var comparison = Application.platform == RuntimePlatform.WindowsEditor
                ? System.StringComparison.OrdinalIgnoreCase : System.StringComparison.Ordinal;
            if (p.StartsWith(sa + "/", comparison)) return p.Substring(sa.Length + 1);
            return p;
        }
    }

    /// <summary>Menu entries and drag-and-drop of splat assets into the scene and hierarchy.</summary>
    [InitializeOnLoad]
    public static class GaussianSplatMenu
    {
        static GaussianSplatMenu()
        {
            // Scene view drops go through the scene GUI callback, which is the same in every editor version.
            SceneView.duringSceneGui += OnSceneGui;
#if UNITY_6000_3_OR_NEWER
            DragAndDrop.AddDropHandlerV2(OnHierarchyDropV2);
#else
            DragAndDrop.AddDropHandler(OnHierarchyDrop);
#endif
        }

        static void OnSceneGui(SceneView view)
        {
            Event e = Event.current;
            if (e.type != EventType.DragUpdated && e.type != EventType.DragPerform) return;
            GaussianSplatAsset a = Dragged();
            if (a == null) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                Selection.activeGameObject = Create(a, null);
            }
            e.Use();
        }

        [MenuItem("GameObject/Moholo/Universal Gaussian Splatting", false, 10)]
        static void CreateEmpty(MenuCommand command)
        {
            GameObject go = Create(null, command.context as GameObject);
            Selection.activeGameObject = go;
        }

        /// <summary>GUID of the package prefab Prefabs/Universal Gaussian Splatting.prefab.</summary>
        public const string PrefabGuid = "06b9b320766124684608921b7c716b32";

        /// <summary>The package prefab: one GameObject with the player component and nothing else (no camera).</summary>
        public static GameObject Prefab()
        {
            string path = AssetDatabase.GUIDToAssetPath(PrefabGuid);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        /// <summary>
        /// Puts an instance of the Universal Gaussian Splatting prefab into the open scene (a plain GameObject with the same
        /// components when the prefab is missing). With an asset, the instance shows that asset.
        /// </summary>
        public static GameObject Create(GaussianSplatAsset asset, GameObject parent)
        {
            GameObject prefab = Prefab();
            GameObject go = prefab != null ? (GameObject)PrefabUtility.InstantiatePrefab(prefab) : new GameObject("Universal Gaussian Splatting");
            if (asset != null) go.name = asset.name;
            Undo.RegisterCreatedObjectUndo(go, "Create Universal Gaussian Splatting");
            if (parent != null) GameObjectUtility.SetParentAndAlign(go, parent);
            if (go.GetComponent<UniversalGaussianRenderer>() == null) go.AddComponent<UniversalGaussianRenderer>();
            var player = go.GetComponent<UniversalGaussianSplatting>();
            if (player == null) player = go.AddComponent<UniversalGaussianSplatting>();
            if (asset != null)
            {
                player.asset = asset;
                if (prefab != null) PrefabUtility.RecordPrefabInstancePropertyModifications(player);
                player.Open(asset);
            }
            return go;
        }

        static GaussianSplatAsset Dragged()
        {
            foreach (Object o in DragAndDrop.objectReferences) { var a = o as GaussianSplatAsset; if (a != null) return a; }
            return null;
        }

#if UNITY_6000_3_OR_NEWER
        static DragAndDropVisualMode OnHierarchyDropV2(EntityId dropTargetEntityId, HierarchyDropFlags dropMode, Transform parentForDraggedObjects, bool perform)
        {
            GaussianSplatAsset a = Dragged();
            if (a == null) return DragAndDropVisualMode.None;
            if (perform)
            {
                var target = EditorUtility.EntityIdToObject(dropTargetEntityId) as GameObject;
                Selection.activeGameObject = Create(a, (dropMode & HierarchyDropFlags.DropUpon) != 0 ? target : null);
            }
            return DragAndDropVisualMode.Copy;
        }
#else
        static DragAndDropVisualMode OnHierarchyDrop(int dropTargetInstanceID, HierarchyDropFlags dropMode, Transform parentForDraggedObjects, bool perform)
        {
            GaussianSplatAsset a = Dragged();
            if (a == null) return DragAndDropVisualMode.None;
            if (perform)
            {
                var target = EditorUtility.InstanceIDToObject(dropTargetInstanceID) as GameObject;
                Selection.activeGameObject = Create(a, (dropMode & HierarchyDropFlags.DropUpon) != 0 ? target : null);
            }
            return DragAndDropVisualMode.Copy;
        }
#endif
    }
}
