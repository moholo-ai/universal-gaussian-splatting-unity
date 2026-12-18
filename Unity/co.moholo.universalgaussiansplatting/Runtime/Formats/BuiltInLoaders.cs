// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System.Collections.Generic;
using Moholo.UniversalGaussianSplatting.Formats;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>The open formats that ship in the base package. Order is ascending priority.</summary>
    static class BuiltInLoaders
    {
        public static void AddTo(List<ISplatLoader> list)
        {
            list.Add(new SplatLoader());
            list.Add(new KsplatLoader());
            list.Add(new GltfLoader());
            list.Add(new SogLoader());
            list.Add(new StreamedSogLoader());
            list.Add(new SpzLoader());
            list.Add(new SequenceLoader());
            list.Add(new SplatvLoader());
            list.Add(new UsdLoader());
            list.Add(new PlyLoader());
        }
    }
}
