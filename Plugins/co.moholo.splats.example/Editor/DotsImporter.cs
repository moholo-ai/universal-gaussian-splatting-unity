// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using Moholo.UniversalGaussianSplatting.Editor;
using UnityEditor.AssetImporters;

namespace Moholo.ExampleDots.Editor
{
    [ScriptedImporter(1, "orbitdots")]
    public sealed class DotsImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext context)
        {
            DotsPlugin.Install(); // Import workers may start before the editor's load callbacks.
            GaussianSplatImporter.Import(context);
        }
    }
}
