// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.IO;
using Moholo.UniversalGaussianSplatting;
using Moholo.UniversalGaussianSplatting.HostTests;

SortTests.Run();
PlatformDefaultsTests.Run();
string root = Directory.GetCurrentDirectory();
var sandbox = Directory.CreateTempSubdirectory("unity-splat-tests-");
try
{
    Directory.SetCurrentDirectory(sandbox.FullName);
    FormatTests.Run(400);
}
finally
{
    Directory.SetCurrentDirectory(root);
    sandbox.Delete(true);
}
ExampleModuleTest.Run(400);
PluginTests.Run();
T.Run("Position streaming shares attributes and preserves the original frame", () =>
{
    var basis = new GaussianFrame(2, 1);
    float[] xyz = { 1, 2, 3, 4, 5, 6 };
    var pose = basis.WithPositions(xyz);
    T.True(ReferenceEquals(pose.Positions, xyz) && basis.Positions[0] == 0, "positions");
    T.True(pose.SharesAttributes(basis), "shared attributes");
    T.True(ReferenceEquals(pose.ShRest, basis.ShRest), "higher bands");
    try { basis.WithPositions(new float[5]); throw new Exception("short pose accepted"); }
    catch (ArgumentException) { }
});
T.Run("Layout and appearance changes require full uploads", () =>
{
    var basis = new GaussianFrame(2, 1);
    void Check(Action<GaussianFrame> edit)
    {
        var pose = basis.WithPositions(new float[6]);
        edit(pose);
        T.True(!pose.SharesAttributes(basis), "mismatched attributes");
    }
    Check(f => f.Count--);
    Check(f => f.ShDegree--);
    Check(f => f.ShDegrees = new byte[2]);
    Check(f => f.Scales = new float[6]);
    Check(f => f.Opacities = new float[2]);
    Check(f => f.Rotations = new float[8]);
    Check(f => f.ShDc = new float[6]);
    Check(f => f.ShRest = new float[18]);
    Check(f => f.Positions = null);
});
T.Run("Quick Start sample opens from disk and from imported bytes", () =>
{
    const string path = "Unity/co.moholo.universalgaussiansplatting/Samples~/QuickStart/knot.splat";
    using var disk = SplatLoaderRegistry.Open(path);
    using var asset = SplatLoaderRegistry.Open("knot.splat", File.ReadAllBytes(path));
    T.Eq(disk.OpenFrame(0).Count, 60000, "sample size");
    T.Eq(asset.OpenFrame(0).Count, 60000, "import size");
    T.True(!asset.Info.IsAnimated, "still image");
});
Console.WriteLine($"{T.Passed} passed, {T.Failed} failed, {T.Skipped} skipped");
return T.Failed + T.Skipped == 0 ? 0 : 1;
