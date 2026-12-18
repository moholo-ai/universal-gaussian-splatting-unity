// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting.Editor
{
    /// <summary>
    /// A mask in the Scene view: the shape as a wire figure (and its soft edge as a second, inner one), a handle on every
    /// face of a box, ellipsoid or cylinder (drag = move that side only; the object's own move / rotate / scale tools work
    /// as on any object), and for a convex mask its keys as points to drag, with a dot on every edge that adds a key there.
    /// </summary>
    [CustomEditor(typeof(SplatMask))]
    [CanEditMultipleObjects]
    public sealed class SplatMaskEditor : UnityEditor.Editor
    {
        static readonly Color Line = new Color(1f, 0.62f, 0.1f, 1f), Inner = new Color(1f, 0.62f, 0.1f, 0.35f), KeyColour = new Color(1f, 0.85f, 0.2f, 1f), AddColour = new Color(0.4f, 0.9f, 1f, 0.9f);
        static readonly Vector3[] Axes = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };

        [MenuItem("GameObject/Moholo/Splat Mask", false, 11)]
        static void Create(MenuCommand command)
        {
            var parent = command.context as GameObject;
            if (parent == null) parent = Selection.activeGameObject; // from the player's inspector
            var go = new GameObject("Splat Mask");
            GameObjectUtility.SetParentAndAlign(go, parent);
            var mask = go.AddComponent<SplatMask>();
            mask.keys = new List<Vector3>(SplatMask.BoxCorners);
            var r = parent != null ? parent.GetComponentInParent<UniversalGaussianRenderer>() : null;
            if (r != null) Fit(mask, r);
            Undo.RegisterCreatedObjectUndo(go, "Create Splat Mask");
            Selection.activeGameObject = go;
        }

        /// <summary>Places the mask around the gaussians of <paramref name="r"/> (the box that holds almost all of them).</summary>
        public static void Fit(SplatMask mask, UniversalGaussianRenderer r)
        {
            Bounds b = r.CoreBounds.size.sqrMagnitude > 0f ? r.CoreBounds : r.LocalBounds;
            if (b.size.sqrMagnitude <= 0f) return;
            Matrix4x4 m = r.SplatToWorld * Matrix4x4.TRS(b.center, Quaternion.identity, Vector3.Max(b.size, Vector3.one * 1e-4f));
            Transform t = mask.transform;
            Undo.RecordObject(t, "Fit Splat Mask");
            t.position = m.MultiplyPoint3x4(Vector3.zero); t.rotation = m.rotation;
            Vector3 world = m.lossyScale, parent = t.parent != null ? t.parent.lossyScale : Vector3.one;
            t.localScale = new Vector3(world.x / Mathf.Max(1e-9f, Mathf.Abs(parent.x)), world.y / Mathf.Max(1e-9f, Mathf.Abs(parent.y)), world.z / Mathf.Max(1e-9f, Mathf.Abs(parent.z)));
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            SerializedProperty shape = serializedObject.FindProperty("shape");
            EditorGUILayout.PropertyField(shape);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("mode"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("feather"));
            if (!shape.hasMultipleDifferentValues && shape.enumValueIndex == (int)SplatMaskShape.Convex)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("keys"), true);
                EditorGUILayout.HelpBox("Scene view: drag a key to move it; click a blue dot on an edge to add a key there; Ctrl-click a key to delete it. " +
                                        "The shape is the convex body around the keys (a key inside the body changes nothing). At most " + SplatMask.MaxKeys + " keys.", MessageType.None);
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty("targets"), true);
            serializedObject.ApplyModifiedProperties();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Fit To Gaussians", "Place the mask around the gaussians of the renderer it acts on.")))
                    foreach (Object o in targets)
                    {
                        var m = (SplatMask)o; UniversalGaussianRenderer r = RendererOf(m);
                        if (r != null) Fit(m, r);
                    }
                if (GUILayout.Button(new GUIContent("Keys = Box", "Set the keys of a convex mask back to the corners of the unit box.")))
                    foreach (Object o in targets)
                    {
                        var m = (SplatMask)o; Undo.RecordObject(m, "Reset Mask Keys");
                        m.keys = new List<Vector3>(SplatMask.BoxCorners); EditorUtility.SetDirty(m);
                    }
            }
            if (targets.Length == 1)
            {
                var m = (SplatMask)target; UniversalGaussianRenderer r = RendererOf(m);
                if (r == null) EditorGUILayout.HelpBox("No renderer in the scene for this mask to act on yet.", MessageType.Info);
                else if (r.Masks.Count >= SplatMaskSet.MaxMasks) EditorGUILayout.HelpBox("A renderer takes at most " + SplatMaskSet.MaxMasks + " masks; more are ignored.", MessageType.Warning);
            }
        }

        /// <summary>Asks for a file and writes the player's still scene there without what the masks remove.</summary>
        public static void SaveMaskedCopy(UniversalGaussianSplatting player)
        {
            string dir = Application.temporaryCachePath, name = System.IO.Path.GetFileNameWithoutExtension(player.source ?? "scene") + "_masked";
            string path = EditorUtility.SaveFilePanel("Save Masked Copy", dir, name, "ply");
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                int n = player.SaveMaskedCopy(path);
                Debug.Log("Masked copy written: " + n.ToString("N0") + " gaussians, " + path, player);
                if (EditorUtility.DisplayDialog("Masked copy written", n.ToString("N0") + " gaussians in\n" + path + "\n\nUse this file as the source of this object? Its masks are then switched off (the file already has them worked in).", "Use It", "Keep The Original"))
                {
                    Undo.RecordObject(player, "Use Masked Copy");
                    foreach (SplatMask m in AllOf<SplatMask>())
                        if (m.ActsOn(player.Renderer)) { Undo.RecordObject(m, "Use Masked Copy"); m.enabled = false; EditorUtility.SetDirty(m); }
                    player.Open(path); EditorUtility.SetDirty(player);
                }
            }
            catch (System.Exception e) { EditorUtility.DisplayDialog("Masked copy", e.Message, "OK"); }
        }

        // every loaded object of a type (the call without a sort mode exists from Unity 6000.6 on; the older one is obsolete there)
        static T[] AllOf<T>() where T : Object
        {
#if UNITY_6000_6_OR_NEWER
            return Object.FindObjectsByType<T>();
#else
            return Object.FindObjectsByType<T>(FindObjectsSortMode.None);
#endif
        }

        static UniversalGaussianRenderer RendererOf(SplatMask m)
        {
            if (m.targets != null) foreach (UniversalGaussianRenderer t in m.targets) if (t != null) return t;
            var r = m.GetComponentInParent<UniversalGaussianRenderer>();
            if (r != null) return r;
            foreach (UniversalGaussianRenderer a in AllOf<UniversalGaussianRenderer>()) if (m.ActsOn(a)) return a;
            return null;
        }

        void OnSceneGUI()
        {
            var mask = (SplatMask)target; Transform t = mask.transform;
            using (new Handles.DrawingScope(Line, t.localToWorldMatrix))
            {
                if (mask.shape == SplatMaskShape.Convex) { ConvexGui(mask); return; }
                DrawUnit(mask.shape, 1f);
                if (mask.feather > 0f && mask.feather < 1f) { Handles.color = Inner; DrawUnit(mask.shape, 1f - mask.feather); Handles.color = Line; }
            }
            // one handle per face: the side follows the handle, the opposite side stays
            for (int i = 0; i < 6; i++)
            {
                Vector3 axis = Axes[i], at = t.TransformPoint(axis * 0.5f), dir = t.TransformDirection(axis);
                float size = HandleUtility.GetHandleSize(at) * 0.06f;
                Handles.color = Line;
                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.Slider(at, dir, size, Handles.DotHandleCap, 0f);
                if (!EditorGUI.EndChangeCheck()) continue;
                float d = Vector3.Dot(moved - at, dir); // world units along the face's normal
                int c = i / 2; Vector3 ls = t.localScale; float world = Mathf.Abs(t.lossyScale[c]);
                if (world < 1e-9f) continue;
                float grown = Mathf.Max(1e-4f, world + d);
                Undo.RecordObject(t, "Resize Splat Mask");
                ls[c] = ls[c] * grown / world; t.localScale = ls;
                t.position += dir * ((grown - world) * 0.5f);
            }
        }

        static void DrawUnit(SplatMaskShape shape, float s)
        {
            if (shape == SplatMaskShape.Box) { Handles.DrawWireCube(Vector3.zero, Vector3.one * s); return; }
            float r = 0.5f * s;
            if (shape == SplatMaskShape.Ellipsoid)
            {
                Handles.DrawWireDisc(Vector3.zero, Vector3.up, r); Handles.DrawWireDisc(Vector3.zero, Vector3.right, r); Handles.DrawWireDisc(Vector3.zero, Vector3.forward, r);
                return;
            }
            Vector3 top = Vector3.up * r, bottom = Vector3.down * r;
            Handles.DrawWireDisc(top, Vector3.up, r); Handles.DrawWireDisc(bottom, Vector3.up, r);
            foreach (Vector3 side in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back }) Handles.DrawLine(top + side * r, bottom + side * r);
        }

        void ConvexGui(SplatMask mask)
        {
            List<Vector3> keys = mask.keys;
            if (keys == null || keys.Count == 0) return;
            int planeCount; Vector4[] planes = mask.ConvexPlanes(out planeCount);
            float size = 0f; for (int i = 1; i < keys.Count; i++) size = Mathf.Max(size, (keys[i] - keys[0]).magnitude);
            float eps = Mathf.Max(1e-7f, size * 2e-4f);

            // edges of the body: two keys that share two faces; a dot in the middle of each adds a key there
            Vector3 add = Vector3.zero; bool adding = false;
            for (int i = 0; i < keys.Count; i++)
                for (int j = i + 1; j < keys.Count; j++)
                {
                    int shared = 0;
                    for (int p = 0; p < planeCount; p++)
                    {
                        Vector4 pl = planes[p];
                        if (Mathf.Abs(pl.x * keys[i].x + pl.y * keys[i].y + pl.z * keys[i].z + pl.w) < eps && Mathf.Abs(pl.x * keys[j].x + pl.y * keys[j].y + pl.z * keys[j].z + pl.w) < eps) shared++;
                    }
                    if (shared < 2) continue;
                    Handles.color = Line; Handles.DrawLine(keys[i], keys[j]);
                    if (keys.Count >= SplatMask.MaxKeys) continue;
                    Vector3 mid = (keys[i] + keys[j]) * 0.5f; bool taken = false;
                    for (int k = 0; k < keys.Count && !taken; k++) taken = (keys[k] - mid).magnitude < eps * 50f;
                    if (taken) continue;
                    Handles.color = AddColour; float hs = HandleUtility.GetHandleSize(mid) * 0.04f;
                    if (Handles.Button(mid, Quaternion.identity, hs, hs * 1.5f, Handles.DotHandleCap)) { add = mid; adding = true; }
                }
            if (adding) { Undo.RecordObject(mask, "Add Mask Key"); keys.Add(add); EditorUtility.SetDirty(mask); return; }

            Event e = Event.current; bool delete = e.control || e.command;
            for (int i = 0; i < keys.Count; i++)
            {
                float hs = HandleUtility.GetHandleSize(keys[i]) * 0.07f;
                Handles.color = delete ? Color.red : KeyColour;
                if (delete)
                {
                    if (keys.Count > 4 && Handles.Button(keys[i], Quaternion.identity, hs, hs * 1.5f, Handles.DotHandleCap))
                    {
                        Undo.RecordObject(mask, "Delete Mask Key"); keys.RemoveAt(i); EditorUtility.SetDirty(mask); return;
                    }
                    continue;
                }
                EditorGUI.BeginChangeCheck();
                Vector3 p = Handles.FreeMoveHandle(keys[i], hs, Vector3.zero, Handles.DotHandleCap);
                if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(mask, "Move Mask Key"); keys[i] = p; EditorUtility.SetDirty(mask); }
            }
        }
    }
}
