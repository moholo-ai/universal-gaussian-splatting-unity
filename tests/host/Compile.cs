// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
namespace Moholo.UniversalGaussianSplatting.HostTests
{
    /// <summary>A deformer used by the tests: shifts every gaussian along X over time.</summary>
    public sealed class ShiftDeformer : IGaussianDeformer
    {
        public void Deform(GaussianFrame input, double timeSeconds, GaussianFrame output)
        {
            for (int i = 0; i < input.Count; i++) output.Positions[i * 3] = input.Positions[i * 3] + (float)timeSeconds;
        }
        public void Dispose() { }
    }
}
