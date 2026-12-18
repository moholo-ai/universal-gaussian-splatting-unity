// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using Moholo.UniversalGaussianSplatting.Codecs;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// OpenUSD gaussian splats: the ParticleField3DGaussianSplat prim, in text (.usda), binary
    /// (.usdc), either of them behind the generic .usd extension, or packaged (.usdz).
    /// Positions, orientations, scales (linear), opacities (linear) and SH coefficients (degree 0
    /// first) are read from the float attributes or their half-precision twins. The prim's
    /// transform stack, the stage up axis and metres-per-unit are applied.
    /// Assumptions where the schema text leaves room: SH coefficients follow the usual 3DGS order
    /// and the degree-0 entry is the raw coefficient (colour = 0.5 + 0.2820948 * value).
    /// Composition arcs (references, payloads, variants) are not followed.
    /// </summary>
    public sealed class UsdLoader : ISplatLoader
    {
        public string Name { get { return "OpenUSD gaussian splat"; } }
        public string[] Extensions { get { return new[] { ".usd", ".usda", ".usdc", ".usdz" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            if (UsdcReader.LooksLikeUsdc(head, headLength) || UsdaReader.LooksLikeUsda(head, headLength)) return 100;
            if (fileName.EndsWith(".usdz", StringComparison.OrdinalIgnoreCase) && ZipArchive.LooksLikeZip(head, headLength)) return 96;
            return 0;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            byte[] d = storage.ReadMain(); string container = "";
            if (ZipArchive.LooksLikeZip(d, d.Length))
            {
                var zip = new ZipArchive(d);
                // the root layer is the first entry; fall back to the first USD layer found
                string root = null;
                foreach (var e in zip.Entries)
                {
                    string l = e.Name.ToLowerInvariant();
                    if (l.EndsWith(".usdc") || l.EndsWith(".usda") || l.EndsWith(".usd")) { root = e.Name; break; }
                }
                if (root == null) throw new SplatFormatException("USD: the .usdz package holds no USD layer.");
                d = zip.Read(root, (long)options.MaxSplats * 256 + (64 << 20));
                container = "usdz, ";
            }
            UsdScene scene;
            if (UsdcReader.LooksLikeUsdc(d, d.Length)) { scene = UsdcReader.Parse(d, options); container += "binary"; }
            else if (UsdaReader.LooksLikeUsda(d, d.Length)) { scene = UsdaReader.Parse(d, options); container += "text"; }
            else throw new SplatFormatException("USD: the file is neither a text (#usda) nor a binary (PXR-USDC) layer.");
            GaussianFrame f = UsdSplats.Build(scene, options, out string notes);
            int repaired = f.Sanitize();
            var src = new StaticGaussianSource(f, Name, container + "; " + notes);
            src.Info.RepairedCount = repaired;
            return src;
        }
    }
}
