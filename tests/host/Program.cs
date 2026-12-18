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
