// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.IO;

namespace Moholo.UniversalGaussianSplatting.HostTests
{
    /// <summary>The sample format module must keep working: it is the template other vendors start from.</summary>
    public static class ExampleModuleTest
    {
        static byte[] Make(int frames, int count)
        {
            var ms = new MemoryStream();
            ms.Write(new byte[] { (byte)'E', (byte)'X', (byte)'G', (byte)'1' }, 0, 4);
            Writers.U32(ms, (uint)frames); Writers.U32(ms, (uint)count); Writers.F32(ms, 25f);
            for (int f = 0; f < frames; f++)
                for (int i = 0; i < count; i++)
                    foreach (float v in new[] { i + f * 0.5f, 1f, 2f, 0.1f, 1f, 0.5f, 0f, 0.8f }) Writers.F32(ms, v);
            return ms.ToArray();
        }

        public static void Run(int fuzzIters)
        {
            T.Run("extension sample: a third-party format registers, opens, animates and survives fuzzing", () =>
            {
                global::Moholo.UniversalGaussianSplatting.Samples.CustomFormat.ExampleLoader.Register();
                using (var src = SplatLoaderRegistry.Open("clip.exg", Make(3, 10)))
                {
                    T.True(src.Info.Format == "Example EXG1" && src.Info.FrameCount == 3 && src.Info.IsAnimated, "opened as the example format");
                    T.True(src is IFrameAddressable, "supports decode-ahead");
                    var f = src.OpenFrame(2.5 / 25.0);
                    T.Near(f.Positions[3], 1 + 2 * 0.5, 1e-6, "frame 2, gaussian 1");
                    T.Near(0.5 + GaussianFrame.ShC0 * f.ShDc[0], 1.0, 1e-6, "colour");
                    Fuzz.Check(f);
                }
                T.True(SplatLoaderRegistry.SupportedSummary().StartsWith("Example EXG1"), "a module's format leads the list");
                Fuzz.Run("f.exg", Make(2, 50), fuzzIters, 91);
            });
            T.Run("external formats: a file of a module that is not installed is named, not called unknown", () =>
            {
                SplatExternalFormats.Add(new[] { new byte[] { 9, 8, 7, 6 } }, new[] { ".vend" }, "is a Vendor capture. Install the Vendor module from vendor.example.");
                try { SplatLoaderRegistry.Open("a.vend", new byte[] { 1, 2, 3, 4, 5 }); throw new Exception("no error"); }
                catch (SplatFormatException e) { T.True(e.Message.Contains("Vendor module"), e.Message); }
            });
        }
    }
}
