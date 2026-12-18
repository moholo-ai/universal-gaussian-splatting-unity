// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>A format supplied by another assembly. Use a stable package ID and a literal API major.</summary>
    public interface ISplatPlugin : ISplatLoader
    {
        string Id { get; }
        string Version { get; }
        int ApiVersion { get; }
    }

    /// <summary>Optional direct URL access. Match on the main thread, open on the load worker.</summary>
    public interface ISplatUrlPlugin : ISplatPlugin
    {
        bool HandlesUrl(string url);
        IGaussianSource OpenUrl(string url, SplatLoadOptions options);
    }

    /// <summary>Installed, trusted packages register once at editor load and at player startup.</summary>
    public static class SplatPlugins
    {
        public const int ApiVersion = 1;

        public static void Register(ISplatPlugin plugin)
        {
            if (plugin == null) throw new ArgumentNullException(nameof(plugin));
            if (string.IsNullOrWhiteSpace(plugin.Id) || string.IsNullOrWhiteSpace(plugin.Version) ||
                string.IsNullOrWhiteSpace(plugin.Name))
                throw new ArgumentException("Provide a plugin ID, package version and format name.");
            if (plugin.ApiVersion != ApiVersion)
                throw new NotSupportedException(plugin.Id + " requires splat plugin API " + plugin.ApiVersion +
                    ". This package provides API " + ApiVersion + ".");
            if (plugin.Extensions == null) throw new ArgumentException("Provide an extension array.");
            foreach (var ext in plugin.Extensions)
                if (!ValidExtension(ext)) throw new ArgumentException("Invalid extension in " + plugin.Id + ". Use a dot followed by letters or digits.");
            SplatLoaderRegistry.RegisterPlugin(plugin);
        }

        internal static bool ValidExtension(string ext)
        {
            if (string.IsNullOrEmpty(ext) || ext.Length < 2 || ext[0] != '.') return false;
            for (int i = 1; i < ext.Length; ++i) if (!char.IsLetterOrDigit(ext[i])) return false;
            return true;
        }

        /// <summary>Removes future routing only. Already opened sources retain their own lifetime.</summary>
        public static bool Unregister(string id) => SplatLoaderRegistry.RemovePlugin(id);

        public static IReadOnlyList<ISplatPlugin> Installed
        {
            get
            {
                var result = new List<ISplatPlugin>();
                foreach (var loader in SplatLoaderRegistry.Loaders)
                    if (loader is ISplatPlugin plugin) result.Add(plugin);
                return result.ToArray();
            }
        }

        /// <summary>Distinct extensions without dots for Unity's file picker, including legacy loaders.</summary>
        public static string[] FileExtensions()
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var loader in SplatLoaderRegistry.Loaders)
            {
                string[] extensions;
                try { extensions = loader.Extensions; } catch (Exception) { continue; }
                if (extensions == null) continue;
                foreach (var ext in extensions)
                    if (ValidExtension(ext)) names.Add(ext.Substring(1).ToLowerInvariant());
            }
            var list = new string[names.Count];
            names.CopyTo(list);
            return list;
        }
    }
}
