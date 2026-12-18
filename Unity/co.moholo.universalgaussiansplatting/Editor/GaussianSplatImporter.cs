// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting.Editor
{
    /// <summary>
    /// Imports splat files as GaussianSplatAsset. Single-file formats with their own extension are
    /// claimed outright; .glb / .gltf and the USD family stay with their usual importer unless this one is chosen in
    /// the importer drop-down of the file (they are only splats when they carry the splat extension).
    /// </summary>
#if MOHOLO_OPTIONAL_IMPORTERS
    // Let projects with another importer choose a handler per asset.
    [ScriptedImporter(3, new string[] { }, new[] { "ply", "splat", "ksplat", "spz", "sog", "splatv", "glb", "gltf", "usd", "usda", "usdc", "usdz" })]
#else
    [ScriptedImporter(3, new[] { "ply", "splat", "ksplat", "spz", "sog", "splatv" }, new[] { "glb", "gltf", "usd", "usda", "usdc", "usdz" })]
#endif
    public sealed class GaussianSplatImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext ctx) => Import(ctx);

        /// <summary>Shared import path for self-contained files claimed by a plugin's ScriptedImporter.</summary>
        public static void Import(AssetImportContext ctx)
        {
            var asset = ScriptableObject.CreateInstance<GaussianSplatAsset>();
            string name = Path.GetFileName(ctx.assetPath);
            try
            {
                if (new FileInfo(ctx.assetPath).Length > int.MaxValue)
                    throw new SplatFormatException("This file is too large to embed in an asset. For large PLY files, open the file from disk with the component’s Source field.");
                asset.SetFile(name, File.ReadAllBytes(ctx.assetPath));
            }
            catch (SplatFormatException e)
            {
                ctx.LogImportError("Moholo Universal Splatting: " + e.Message, asset);
            }
            catch (Exception e)
            {
                ctx.LogImportError("Moholo Universal Splatting: could not import '" + name + "': " + e.Message, asset);
            }
            asset.name = Path.GetFileNameWithoutExtension(name);
            ctx.AddObjectToAsset("splat", asset);
            ctx.SetMainObject(asset);
        }
    }

    /// <summary>Inspector of an imported splat file: the header, a status line and the asset's details. Nothing to apply.</summary>
    [CustomEditor(typeof(GaussianSplatImporter))]
    public sealed class GaussianSplatImporterEditor : ScriptedImporterEditor
    {
        protected override bool needsApplyRevert { get { return false; } }
        public override bool showImportedObject { get { return false; } }

        public override void OnInspectorGUI()
        {
            GaussianSplatAssetEditor.Draw(assetTarget as GaussianSplatAsset, "Gaussian Splat Asset");
        }
    }

    [CustomEditor(typeof(GaussianSplatAsset))]
    public sealed class GaussianSplatAssetEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI() { Draw((GaussianSplatAsset)target, "Gaussian Splat Asset"); }

        /// <summary>Header, status (format, gaussians, SH degree, size) and a Details group.</summary>
        public static void Draw(GaussianSplatAsset a, string title)
        {
            MoholoInspectorGUI.Header(title);
            if (a == null || (a.Count == 0 && a.ByteSize == 0))
            {
                MoholoInspectorGUI.Status(MoholoInspectorGUI.Tone.Bad, new[] { "Not imported" }, null, null);
                EditorGUILayout.HelpBox("This file could not be imported as a gaussian splat. See the Console for the reason.", MessageType.Error);
                return;
            }
            var parts = new System.Collections.Generic.List<string> { a.Format, a.Count.ToString("N0") + " gaussians", "SH " + a.ShDegree };
            if (a.FrameCount > 1) parts.Add(a.FrameCount.ToString("N0") + " frames");
            parts.Add(EditorUtility.FormatBytes(a.ByteSize));
            MoholoInspectorGUI.Status(MoholoInspectorGUI.Tone.Good, parts, null, null);
            bool open = MoholoInspectorGUI.BeginGroup("Asset.Details", "Details", "What the file holds, read at import.", true);
            if (open)
            {
                MoholoInspectorGUI.InfoRow("Format", a.Format);
                MoholoInspectorGUI.InfoRow("Gaussians", a.Count.ToString("N0"));
                MoholoInspectorGUI.InfoRow("SH Degree", a.ShDegree.ToString(), "Highest spherical-harmonics degree stored (0 = flat colour).");
                if (a.FrameCount > 1) MoholoInspectorGUI.InfoRow("Frames", a.FrameCount.ToString("N0"));
                MoholoInspectorGUI.InfoRow("File Size", EditorUtility.FormatBytes(a.ByteSize));
                MoholoInspectorGUI.InfoRow("Bounds", a.Bounds.size.ToString("F2"), "Size of the box around every gaussian centre.");
                MoholoInspectorGUI.InfoRow("Core Bounds", a.CoreBounds.size.ToString("F2"), "Size of the box that holds most of the scene (outliers left out).");
                MoholoInspectorGUI.InfoRow("Anti-aliasing", a.Antialiased ? "Trained with anti-aliasing" : "No", "Whether the file says it was trained with anti-aliasing (the renderer's Auto setting follows it).");
                if (!string.IsNullOrEmpty(a.Notes)) MoholoInspectorGUI.InfoRow("Notes", a.Notes);
            }
            MoholoInspectorGUI.EndGroup(open);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("Add to Active Scene"))
                {
                    Selection.activeGameObject = GaussianSplatMenu.Create(a, null);
                    GUIUtility.ExitGUI();
                }
            }
        }
    }
}
