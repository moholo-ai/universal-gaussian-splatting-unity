// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.IO;
using System.Linq;
using System.Text;
using Moholo.ExampleDots;

namespace Moholo.UniversalGaussianSplatting.HostTests
{
    static class PluginTests
    {
        sealed class StreamPlugin : ISplatUrlPlugin
        {
            public string Id { get; set; } = "test.stream";
            public string Name { get; set; } = "Test stream";
            public int ApiVersion { get; set; } = 1;
            public string Version => "1.0.0";
            public string[] Extensions { get; set; } = new[] { ".teststream" };
            public int Probe(byte[] head, int n, string name) => 0;
            public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options) => throw new NotSupportedException();
            public bool HandlesUrl(string url) => new Uri(url).AbsolutePath.EndsWith(".teststream");
            public IGaussianSource OpenUrl(string url, SplatLoadOptions options) =>
                new StaticGaussianSource(new GaussianFrame(1, 0), Name);
        }

        static void Reject<TError>(Action action) where TError : Exception
        {
            try { action(); }
            catch (TError) { return; }
            throw new Exception("Expected rejection with " + typeof(TError).Name);
        }

        public static void Run()
        {
            byte[] bytes = Encoding.ASCII.GetBytes("ORBIT 512\n");
            var dots = new DotsPlugin();
            T.Run("plugin installation is repeatable and populates the picker", () =>
            {
                DotsPlugin.Install();
                DotsPlugin.Install();
                T.Eq(SplatPlugins.Installed.Count(x => x.Id == dots.Id), 1, "one plugin");
                T.Eq(SplatPlugins.FileExtensions().Count(x => x == "orbitdots"), 1, "one extension");
                T.True(SplatLoaderRegistry.SupportedSummary().Contains(dots.Name), "visible in supported formats");
            });
            T.Run("plugin probes bytes, animates and honors loader limits", () =>
            {
                using var s = SplatLoaderRegistry.Open("unknown.bin", bytes);
                T.True(s.Info.IsAnimated && s is IFrameAddressable, "animated source");
                T.Eq(s.Info.FrameCount, 120, "duration");
                var first = s.OpenFrame(0);
                T.Eq(first.Count, 512, "points");
                T.True(first.Positions[0] != s.OpenFrame(1).Positions[0], "animation");
                T.Throws(() => SplatLoaderRegistry.Open("a.orbitdots", bytes, new SplatLoadOptions { MaxSplats = 8 }), "limit");
                T.Throws(() => SplatLoaderRegistry.Open("a.orbitdots", Encoding.ASCII.GetBytes("ORBIT -1")), "negative");
            });
            T.Run("plugin opens on disk by name and survives a duplicate ID", () =>
            {
                string path = Path.GetTempFileName();
                try
                {
                    File.WriteAllBytes(path, bytes);
                    Reject<InvalidOperationException>(() => SplatPlugins.Register(new StreamPlugin { Id = dots.Id }));
                    using var s = SplatLoaderRegistry.Open(path, new SplatLoadOptions { ForceLoader = dots.Name });
                    T.Eq(s.OpenFrame(0).Count, 512, "disk");
                }
                finally { File.Delete(path); }
            });
            T.Run("incompatible plugins cannot bypass registration checks", () =>
            {
                Reject<NotSupportedException>(() => SplatLoaderRegistry.Register(new StreamPlugin { ApiVersion = 2 }));
                Reject<ArgumentException>(() => SplatPlugins.Register(new StreamPlugin { Extensions = new[] { ".*" } }));
                Reject<InvalidOperationException>(() => SplatPlugins.Register(new StreamPlugin { Name = ".splat" }));
            });
            T.Run("direct URL matching preserves query and unregistration restores fallback", () =>
            {
                const string url = "https://example.invalid/data.teststream?x=1";
                var plugin = new StreamPlugin();
                SplatPlugins.Register(plugin);
                var open = SplatUrlOpeners.Find(url);
                using var source = open(url, new SplatLoadOptions());
                T.True(source.Info.Format == plugin.Name, "URL route");
                T.True(SplatPlugins.Unregister(plugin.Id) && SplatUrlOpeners.Find(url) == null, "URL removed");
            });
            T.Run("uninstalled plugins stay removed after discovery", () =>
            {
                T.True(SplatPlugins.Unregister(dots.Id), "removed");
                SplatLoaderRegistry.DiscoverModules();
                T.True(!SplatPlugins.FileExtensions().Contains("orbitdots"), "picker updated");
                T.Throws(() => SplatLoaderRegistry.Open("a.orbitdots", bytes), "uninstalled");
            });
        }
    }
}
