// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>Options every loader honours.</summary>
    public sealed class SplatLoadOptions
    {
        /// <summary>Highest SH degree to keep (0..3). Lower saves memory.</summary>
        public int MaxShDegree = 3;
        /// <summary>Refuse files that declare more gaussians than this (guards against corrupt headers).</summary>
        public int MaxSplats = 64 * 1000 * 1000;
        /// <summary>Frame rate used for a folder of numbered files, which carries no rate of its own.</summary>
        public double SequenceFrameRate = 30;
        /// <summary>Force a loader by name instead of auto-detection (null = auto).</summary>
        public string ForceLoader;
    }

    /// <summary>One file format. Adding a format is adding one class that implements this.</summary>
    public interface ISplatLoader
    {
        /// <summary>Display name, e.g. "3DGS PLY".</summary>
        string Name { get; }
        /// <summary>Lower-case extensions with the dot, e.g. ".ply".</summary>
        string[] Extensions { get; }
        /// <summary>
        /// How sure the loader is that it can open this data, 0 (no) .. 100 (magic bytes match).
        /// <paramref name="head"/> holds the first bytes of the main file (up to 4096).
        /// </summary>
        int Probe(byte[] head, int headLength, string fileName);
        /// <summary>Opens the data. Throws SplatFormatException on anything it cannot read.</summary>
        IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options);
    }

    /// <summary>
    /// Sources that are opened straight from a URL instead of being downloaded whole first
    /// (streamed formats provided by optional modules). The player asks here before it downloads.
    /// </summary>
    public static class SplatUrlOpeners
    {
        static readonly List<KeyValuePair<Func<string, bool>, Func<string, SplatLoadOptions, IGaussianSource>>> s_openers =
            new List<KeyValuePair<Func<string, bool>, Func<string, SplatLoadOptions, IGaussianSource>>>();

        /// <summary>Registers an opener: <paramref name="handles"/> decides by URL, <paramref name="open"/> runs on a worker thread.</summary>
        public static void Register(Func<string, bool> handles, Func<string, SplatLoadOptions, IGaussianSource> open)
        {
            if (handles == null || open == null) throw new ArgumentNullException();
            lock (s_openers)
            {
                // the same pair again (a module registers at start-up; with play mode entered without a domain reload that runs again): kept once
                for (int i = 0; i < s_openers.Count; i++) if (s_openers[i].Key.Equals(handles) && s_openers[i].Value.Equals(open)) return;
                s_openers.Add(new KeyValuePair<Func<string, bool>, Func<string, SplatLoadOptions, IGaussianSource>>(handles, open));
            }
        }

        /// <summary>The opener for a URL, or null when the URL should simply be downloaded.</summary>
        public static Func<string, SplatLoadOptions, IGaussianSource> Find(string url)
        {
            // Snapshot first. Third-party code must run outside the registry lock.
            var plugins = SplatPlugins.Installed;
            for (int i = plugins.Count - 1; i >= 0; --i)
            {
                if (!(plugins[i] is ISplatUrlPlugin plugin)) continue;
                try { if (plugin.HandlesUrl(url)) return plugin.OpenUrl; }
                catch (Exception) { continue; }
            }
            // a module that has not announced itself yet (the order in which code starts is not fixed) is found here
            for (int pass = 0; pass < 2; pass++)
            {
                lock (s_openers)
                    for (int i = s_openers.Count - 1; i >= 0; i--)
                    {
                        bool yes; try { yes = s_openers[i].Key(url); } catch (Exception) { yes = false; }
                        if (yes) return s_openers[i].Value;
                    }
                if (pass == 0 && !SplatLoaderRegistry.DiscoverModules()) break;
            }
#if !UNITY_WEBGL || UNITY_EDITOR
            // built in: a streamed scene is an index file plus many chunks next to it, fetched as the view needs them
            string path = url; int q = path.IndexOf('?'); if (q >= 0) path = path.Substring(0, q);
            if (path.EndsWith("/lod-meta.json", StringComparison.OrdinalIgnoreCase))
                return (u, options) => SplatLoaderRegistry.Open(new HttpSplatStorage(u), options);
#endif
            return null;
        }
    }

    /// <summary>
    /// Formats that are read by separately distributed modules. When such a file is opened and its
    /// module is not installed, the player says which format it is and where the module comes from,
    /// instead of calling the file unknown. Any vendor can add an entry (in code with Add); an entry is a signature or a file extension and a sentence, nothing else.
    /// </summary>
    public static class SplatExternalFormats
    {
        sealed class Entry { public byte[][] Magics; public string[] Extensions; public string Message; }
        static readonly List<Entry> s_entries = new List<Entry>();

        /// <summary>
        /// Adds a format. <paramref name="magics"/>: leading byte signatures (may be empty); <paramref name="extensions"/>: lower-case, with the dot
        /// (used only when no signature matches); <paramref name="message"/>: completes the sentence "'file' ...", naming the format and its module.
        /// </summary>
        public static void Add(byte[][] magics, string[] extensions, string message)
        {
            if (string.IsNullOrEmpty(message)) throw new ArgumentNullException(nameof(message));
            lock (s_entries)
            {
                // the same entry again (see SplatUrlOpeners.Register): kept once
                foreach (var e in s_entries) if (e.Message == message && Same(e.Extensions, extensions) && SameMagics(e.Magics, magics)) return;
                s_entries.Add(new Entry { Magics = magics ?? new byte[0][], Extensions = extensions ?? new string[0], Message = message });
            }
        }

        static bool Same(string[] a, string[] b)
        {
            a = a ?? new string[0]; b = b ?? new string[0]; if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
        static bool SameMagics(byte[][] a, byte[][] b)
        {
            a = a ?? new byte[0][]; b = b ?? new byte[0][]; if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == null || b[i] == null) { if (a[i] != b[i]) return false; continue; }
                if (a[i].Length != b[i].Length) return false;
                for (int j = 0; j < a[i].Length; j++) if (a[i][j] != b[i][j]) return false;
            }
            return true;
        }

        public static string Describe(byte[] head, string fileName)
        {
            string lower = (fileName ?? "").ToLowerInvariant();
            lock (s_entries)
            {
                foreach (Entry e in s_entries)
                    foreach (byte[] m in e.Magics)
                    {
                        if (head == null || m.Length == 0 || head.Length < m.Length) continue;
                        int k = 0; while (k < m.Length && head[k] == m[k]) k++;
                        if (k == m.Length) return e.Message;
                    }
                foreach (Entry e in s_entries)
                    foreach (string x in e.Extensions) if (x.Length > 0 && lower.EndsWith(x)) return e.Message;
            }
            return null;
        }
    }

    /// <summary>Format registry with auto-detection by magic bytes, then by extension.</summary>
    public static class SplatLoaderRegistry
    {
        static readonly List<ISplatLoader> s_loaders = new List<ISplatLoader>();
        static readonly object s_lock = new object();
        static bool s_builtInsAdded;

        /// <summary>Registers a loader. Later registrations win ties, so modules can override.</summary>
        public static void Register(ISplatLoader loader)
        {
            if (loader == null) throw new ArgumentNullException(nameof(loader));
            if (loader is ISplatPlugin plugin) { SplatPlugins.Register(plugin); return; }
            lock (s_lock)
            {
                for (int i = 0; i < s_loaders.Count; i++)
                {
                    if (s_loaders[i] is ISplatPlugin &&
                        string.Equals(s_loaders[i].Name, loader.Name, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("A plugin owns the format name " + loader.Name + ".");
                    if (s_loaders[i].Name == loader.Name) { s_loaders[i] = loader; return; }
                }
                s_loaders.Add(loader);
            }
        }

        internal static void RegisterPlugin(ISplatPlugin plugin)
        {
            EnsureBuiltIns();
            lock (s_lock)
            {
                int replace = -1;
                for (int i = 0; i < s_loaders.Count; ++i)
                {
                    var existing = s_loaders[i];
                    if (existing is ISplatPlugin other && string.Equals(other.Id, plugin.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        if (existing.GetType() != plugin.GetType())
                            throw new InvalidOperationException("Duplicate splat plugin ID " + plugin.Id + ".");
                        replace = i;
                    }
                    else if (string.Equals(existing.Name, plugin.Name, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Format name already registered: " + plugin.Name + ".");
                }
                if (replace >= 0) s_loaders[replace] = plugin;
                else s_loaders.Add(plugin);
            }
        }

        internal static bool RemovePlugin(string id)
        {
            lock (s_lock)
                return s_loaders.RemoveAll(l => l is ISplatPlugin p &&
                    string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) != 0;
        }

        public static IReadOnlyList<ISplatLoader> Loaders
        {
            get { EnsureBuiltIns(); lock (s_lock) return s_loaders.ToArray(); }
        }

        static void EnsureBuiltIns()
        {
            lock (s_lock)
            {
                if (s_builtInsAdded) return;
                s_builtInsAdded = true;
                var mine = new List<ISplatLoader>(s_loaders);
                s_loaders.Clear();
                BuiltInLoaders.AddTo(s_loaders);
                // loaders registered by modules before first use stay last = highest priority
                foreach (var l in mine) s_loaders.Add(l);
            }
        }

        /// <summary>Finds the loader for the data, or null.</summary>
        public static ISplatLoader Detect(byte[] main, string fileName)
        {
            EnsureBuiltIns();
            int headLength = Math.Min(main != null ? main.Length : 0, 4096);
            ISplatLoader best = DetectOnce(main, headLength, fileName);
            if (best == null && DiscoverModules()) return DetectOnce(main, headLength, fileName);
            return best;
        }

        static ISplatLoader DetectOnce(byte[] main, int headLength, string fileName)
        {
            ISplatLoader best = null; int bestScore = 0;
            ISplatLoader[] list;
            lock (s_lock) list = s_loaders.ToArray();
            foreach (var l in list)
            {
                int score;
                try { score = l.Probe(main, headLength, fileName ?? ""); }
                catch (Exception) { score = 0; }
                if (score <= 100 && score >= bestScore && score > 0) { best = l; bestScore = score; }
            }
            return best;
        }

        static readonly HashSet<string> s_discovered = new HashSet<string>();
        /// <summary>
        /// Looks through the loaded assemblies for loaders that are not registered yet and registers them: a loader class with
        /// a public static Register() method is asked to register itself (it may add URL openers too), any other is created
        /// and registered. A module normally registers itself when it starts; this covers the cases where something is opened
        /// before that (a scene restored at editor start, a script reload, an early script). Returns true when it added any.
        /// </summary>
        public static bool DiscoverModules()
        {
            bool added = false;
            System.Reflection.Assembly own = typeof(SplatLoaderRegistry).Assembly;
            foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name;
                try { if (a == own || a.IsDynamic) continue; name = a.FullName; } catch (Exception) { continue; }
                lock (s_discovered) { if (!s_discovered.Add(name)) continue; }
                if (name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("mscorlib", StringComparison.Ordinal) || name.StartsWith("netstandard", StringComparison.Ordinal) ||
                    name.StartsWith("Unity", StringComparison.Ordinal) || name.StartsWith("Mono.", StringComparison.Ordinal)) continue;
                // only assemblies that use this one can hold a loader
                bool uses = false;
                try { foreach (System.Reflection.AssemblyName r in a.GetReferencedAssemblies()) if (r.Name == own.GetName().Name) { uses = true; break; } } catch (Exception) { }
                if (!uses) continue;
                Type[] types;
                try { types = a.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types; } catch (Exception) { continue; }
                foreach (Type t in types)
                {
                    try
                    {
                        if (t == null || !t.IsClass || t.IsAbstract || !typeof(ISplatLoader).IsAssignableFrom(t)) continue;
                        // Versioned plugins register explicitly through Unity startup callbacks. Never
                        // instantiate one by reflection, including after the owner unregisters it.
                        if (typeof(ISplatPlugin).IsAssignableFrom(t)) continue;
                        bool have = false;
                        lock (s_lock) foreach (ISplatLoader l in s_loaders) if (l.GetType() == t) { have = true; break; }
                        if (have) continue;
                        System.Reflection.MethodInfo reg = t.GetMethod("Register", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
                        if (reg != null) reg.Invoke(null, null);
                        else if (t.GetConstructor(Type.EmptyTypes) != null) Register((ISplatLoader)Activator.CreateInstance(t));
                        else continue;
                        lock (s_lock) foreach (ISplatLoader l in s_loaders) if (l.GetType() == t) { added = true; break; }
                    }
                    catch (Exception) { }
                }
            }
            return added;
        }

        public static IGaussianSource Open(string path, SplatLoadOptions options = null)
        {
            return Open(new FileSplatStorage(path), options);
        }

        public static IGaussianSource Open(string fileName, byte[] data, SplatLoadOptions options = null)
        {
            return Open(new MemorySplatStorage(fileName, data), options);
        }

        /// <summary>Opens a source with auto-detection. The only exception that escapes is SplatFormatException.</summary>
        public static IGaussianSource Open(ISplatStorage storage, SplatLoadOptions options = null)
        {
            if (storage == null) throw new SplatFormatException("No data.");
            options = options ?? new SplatLoadOptions();
            EnsureBuiltIns();
            ISplatLoader loader = null;
            // a folder of numbered still files plays as a sequence
            var dir = storage as ISplatDirectory;
            if (dir != null && dir.OpenedAsFolder && string.IsNullOrEmpty(options.ForceLoader))
            {
                string mainName = storage.MainName.ToLowerInvariant();
                if (mainName != "meta.json" && !mainName.EndsWith(".gltf"))
                {
                    IGaussianSource seq;
                    try { seq = Formats.SequenceLoader.FromFolder(storage, dir.ListFiles(), options.SequenceFrameRate, options); }
                    catch (SplatFormatException) { throw; }
                    catch (Exception e) { throw new SplatFormatException("Splat sequence: the folder could not be read as a sequence (" + e.GetType().Name + ").", e); }
                    if (seq != null) return seq;
                }
            }
            // the loader reads the file itself: a storage that can be read in pieces gives only the head for detection
            // (a large file is then never read twice, and one over 2 GB can still be recognised)
            byte[] main = storage is ISplatStreamStorage ? ReadHead((ISplatStreamStorage)storage, 4096) : storage.ReadMain();
            if (main == null || main.Length == 0) throw new SplatFormatException("'" + storage.MainName + "' is empty.");
            if (!string.IsNullOrEmpty(options.ForceLoader))
            {
                ISplatLoader[] list;
                lock (s_lock) list = s_loaders.ToArray();
                foreach (var l in list) if (string.Equals(l.Name, options.ForceLoader, StringComparison.OrdinalIgnoreCase)) loader = l;
                if (loader == null) throw new SplatFormatException("No loader named '" + options.ForceLoader + "' is installed.");
            }
            else
            {
                loader = Detect(main, storage.MainName);
                if (loader == null)
                {
                    string hint = SplatExternalFormats.Describe(main, storage.MainName);
                    if (hint != null) throw new SplatFormatException("'" + storage.MainName + "' " + hint);
                }
                if (loader == null)
                    throw new SplatFormatException("'" + storage.MainName + "' is not a gaussian-splat format this player knows. " +
                        "Supported: " + SupportedSummary() + ".");
            }
            try
            {
                IGaussianSource src = loader.Load(storage, options);
                if (src == null) throw new SplatFormatException(loader.Name + ": the loader returned nothing.");
                return src;
            }
            catch (SplatFormatException) { throw; }
            catch (OutOfMemoryException e)
            {
                throw new SplatFormatException(loader.Name + ": not enough memory to open '" + storage.MainName + "'.", e);
            }
            catch (Exception e)
            {
                // A parser bug or a hostile file must never take the host application down.
                throw new SplatFormatException(loader.Name + ": '" + storage.MainName + "' is malformed (" + e.GetType().Name + ").", e);
            }
        }

        public static string SupportedSummary()
        {
            EnsureBuiltIns();
            var names = new List<string>();
            // most recently registered first: formats added by modules lead the list
            lock (s_lock) for (int i = s_loaders.Count - 1; i >= 0; i--) names.Add(s_loaders[i].Name);
            return string.Join(", ", names.ToArray());
        }

        /// <summary>The first <paramref name="max"/> bytes of a stream storage's main file (fewer when the file is shorter).</summary>
        public static byte[] ReadHead(ISplatStreamStorage storage, int max)
        {
            using (System.IO.Stream s = storage.OpenMain())
            {
                long length = storage.MainLength;
                var head = new byte[(int)Math.Max(0, Math.Min(length, max))];
                ReadFully(s, 0, head, 0, head.Length);
                return head;
            }
        }

        /// <summary>Reads exactly <paramref name="count"/> bytes at <paramref name="position"/>; a file that ends sooner is reported as truncated.</summary>
        public static void ReadFully(System.IO.Stream s, long position, byte[] buffer, int offset, int count)
        {
            try
            {
                if (s.Position != position) s.Position = position;
                while (count > 0)
                {
                    int got = s.Read(buffer, offset, count);
                    if (got <= 0) throw new SplatFormatException("The file ended while it was being read (truncated, or changed while open).");
                    offset += got; count -= got;
                }
            }
            catch (System.IO.IOException e) { throw new SplatFormatException("Cannot read the file: " + e.Message, e); }
        }

        /// <summary>Shared guard: a declared count must be sane and backed by enough bytes.</summary>
        public static void CheckCount(string format, long count, long bytesPerSplat, long bytesAvailable, SplatLoadOptions options)
        {
            if (count < 0 || count > (options != null ? options.MaxSplats : int.MaxValue))
                throw new SplatFormatException(format + ": the file declares " + count + " gaussians, more than the limit of " +
                    (options != null ? options.MaxSplats : int.MaxValue) + " (corrupt header, or raise SplatLoadOptions.MaxSplats).");
            if (bytesPerSplat > 0 && count * bytesPerSplat > bytesAvailable)
                throw new SplatFormatException(format + ": the file declares " + count + " gaussians but holds data for only " +
                    (bytesAvailable / bytesPerSplat) + " (file truncated).");
        }
    }
}
