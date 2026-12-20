// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Text;
using Moholo.UniversalGaussianSplatting;
using SplatPlugin.ComExampleBeads;

DotsPlugin.Install();
DotsPlugin.Install();
var bytes = File.ReadAllBytes("heart.beadpts");
using (var source = SplatLoaderRegistry.Open("renamed.bin", bytes))
{
    var frame = source.OpenFrame(0);
    if (source.Info.IsAnimated || frame.Count != 14 ||
        Math.Abs(frame.Positions[0] + .6f) > .0001f ||
        Math.Abs(frame.Scales[0] - .1f) > .0001f ||
        Math.Abs(frame.ShDc[0] * GaussianFrame.ShC0 - .5f) > .0001f ||
        frame.Rotations[3] != 1 || frame.Opacities[0] != 1)
        throw new Exception("Unexpected tutorial data");
}
if (CaptureInfo.Describe("heart.beadpts") != "BEADPTS Splats | 14 points | frames=1")
    throw new Exception("Unexpected description");

void Reject(byte[] invalid, int limit)
{
    try
    {
        using var s = SplatLoaderRegistry.Open("test.beadpts", invalid,
            new SplatLoadOptions { MaxSplats = limit, ForceLoader = "BEADPTS Splats" });
    }
    catch (SplatFormatException) { return; }
    throw new Exception("Expected to reject invalid input");
}
Reject(bytes, 10);
foreach (var invalid in new[] { "BEADPTS 10", "BEADPTS 1", "BEADPTS 1\n1 2",
    "BEADPTS 1\n1 2 3 0 0 0 0", "BEADPTS 1\n0 0 0 1 0 0 256" })
    Reject(Encoding.ASCII.GetBytes(invalid), 1024);
Console.WriteLine("Beads tutorial passed.");

byte[] Record(float x)
{
    var bytes = new byte[32];
    BitConverter.GetBytes(x).CopyTo(bytes, 0);
    foreach (var offset in new[] { 12, 16, 20 })
        BitConverter.GetBytes(.1f).CopyTo(bytes, offset);
    bytes[24] = bytes[27] = bytes[28] = 255;
    bytes[29] = bytes[30] = bytes[31] = 128;
    return bytes;
}
for (int i = 1; i <= 3; i++)
    File.WriteAllBytes($"frame_{i:0000}.splat", Record(i));

void CheckClip(IGaussianSource clip, params int[] expected)
{
    using (clip)
    {
        if (clip.Info.FrameCount != expected.Length || clip.Info.FrameRate != 2)
            throw new Exception("Unexpected sequence metadata");
        for (int i = 0; i < expected.Length; i++)
            if (clip.OpenFrame(.25 + i * .5).Positions[0] != expected[i])
                throw new Exception("Unexpected pose order");
    }
}
CheckClip(SplatLoaderRegistry.Open(Path.GetFullPath("pattern.json")), 1, 2, 3);
CheckClip(SplatLoaderRegistry.Open(Path.GetFullPath("list.json")), 3, 2, 1);
CheckClip(TwoPoses.Create(Record(4), Record(5)), 4, 5);
Console.WriteLine("Both manifest examples and the in-memory sequence passed.");
