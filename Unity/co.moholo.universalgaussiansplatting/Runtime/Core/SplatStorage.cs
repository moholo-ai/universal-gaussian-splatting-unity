// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.IO;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Where a loader gets its bytes. Most formats are one file; some (SOG folders, LCC, glTF with
    /// external buffers) reference siblings by relative name. Nothing is ever written.
    /// </summary>
    public interface ISplatStorage
    {
        /// <summary>Name of the file the user opened (with extension, no directory).</summary>
        string MainName { get; }
        /// <summary>Bytes of the main file.</summary>
        byte[] ReadMain();
        /// <summary>True when a sibling exists. Names are relative, forward slashes.</summary>
        bool Exists(string relativeName);
        /// <summary>Bytes of a sibling; throws SplatFormatException when it is missing.</summary>
        byte[] Read(string relativeName);
    }

    /// <summary>Optional capability of a storage: listing the sibling files (used to find numbered sequences).</summary>
    public interface ISplatDirectory
    {
        /// <summary>Names of the files next to the main file, no directories, unsorted.</summary>
        IList<string> ListFiles();
        /// <summary>True when the user opened a folder rather than a file inside it.</summary>
        bool OpenedAsFolder { get; }
    }

    /// <summary>Optional capability of a storage: the main file exists on disk, so a loader that streams can open it by path instead of reading it whole.</summary>
    public interface ISplatFile
    {
        string FullPath { get; }
    }

    /// <summary>
    /// Optional capability of a storage: the main file can be read in pieces. A byte array holds at most 2 GB, so a loader
    /// that parses its format in parts uses this for large files (and to avoid holding a whole file in memory at all).
    /// </summary>
    public interface ISplatStreamStorage
    {
        /// <summary>Size of the main file in bytes.</summary>
        long MainLength { get; }
        /// <summary>
        /// Opens the main file for reading. Every call returns a new, independent, seekable stream that the caller disposes;
        /// several may be open at the same time (one per worker thread). Throws SplatFormatException when it cannot be opened.
        /// </summary>
        Stream OpenMain();
    }

    /// <summary>Storage over a file on disk and the directory it sits in.</summary>
    public sealed class FileSplatStorage : ISplatStorage, ISplatDirectory, ISplatFile, ISplatStreamStorage
    {
        public string FullPath { get { return Path.GetFullPath(_path); } }

        readonly string _path, _dir;
        readonly bool _folder;

        public bool OpenedAsFolder { get { return _folder; } }

        public IList<string> ListFiles()
        {
            var names = new List<string>();
            try { foreach (string f in Directory.GetFiles(_dir)) names.Add(Path.GetFileName(f)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return names;
        }

        public FileSplatStorage(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new SplatFormatException("No file path given.");
            if (Directory.Exists(path))
            {
                // A folder was opened: look for the manifest file of a folder-based format.
                _dir = path;
                string found = null;
                foreach (string candidate in new[] { "lod-meta.json", "meta.json", "scene.gltf" })
                    if (File.Exists(Path.Combine(path, candidate))) { found = candidate; break; }
                if (found == null)
                {
                    foreach (string f in Directory.GetFiles(path, "*.lcc")) { found = Path.GetFileName(f); break; }
                }
                _folder = true;
                if (found == null)
                {
                    // no manifest: a folder of numbered frames is opened through its first file
                    string first = null;
                    foreach (string f in Directory.GetFiles(path))
                    {
                        string lower = f.ToLowerInvariant();
                        if (!(lower.EndsWith(".ply") || lower.EndsWith(".spz") || lower.EndsWith(".splat") || lower.EndsWith(".sog") || lower.EndsWith(".ksplat"))) continue;
                        if (first == null || string.CompareOrdinal(f, first) < 0) first = f;
                    }
                    if (first == null) throw new SplatFormatException("The folder '" + path + "' holds no splat file, meta.json or scene.gltf to open.");
                    found = Path.GetFileName(first);
                }
                _path = Path.Combine(path, found);
            }
            else
            {
                if (!File.Exists(path)) throw new SplatFormatException("File not found: " + path);
                _path = path;
                _dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
            }
        }

        public string MainName { get { return Path.GetFileName(_path); } }

        public byte[] ReadMain() { return ReadFile(_path); }

        public long MainLength
        {
            get
            {
                try { return new FileInfo(_path).Length; }
                catch (IOException e) { throw new SplatFormatException("Cannot read '" + _path + "': " + e.Message, e); }
                catch (UnauthorizedAccessException e) { throw new SplatFormatException("Cannot read '" + _path + "': " + e.Message, e); }
            }
        }

        public Stream OpenMain()
        {
            try { return new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan); }
            catch (IOException e) { throw new SplatFormatException("Cannot read '" + _path + "': " + e.Message, e); }
            catch (UnauthorizedAccessException e) { throw new SplatFormatException("Cannot read '" + _path + "': " + e.Message, e); }
        }

        string Resolve(string relativeName)
        {
            if (string.IsNullOrEmpty(relativeName)) return null;
            string rel = relativeName.Replace('\\', '/');
            // Siblings only: never follow a reference out of the folder the file sits in.
            if (rel.StartsWith("/") || rel.Contains("..") || rel.Contains(":")) return null;
            return Path.Combine(_dir, rel);
        }

        public bool Exists(string relativeName)
        {
            string p = Resolve(relativeName);
            return p != null && File.Exists(p);
        }

        public byte[] Read(string relativeName)
        {
            string p = Resolve(relativeName);
            if (p == null || !File.Exists(p))
                throw new SplatFormatException("The file references '" + relativeName + "', which is not next to it.");
            return ReadFile(p);
        }

        static byte[] ReadFile(string p)
        {
            try
            {
                var info = new FileInfo(p);
                if (info.Length > int.MaxValue - 64)
                    throw new SplatFormatException("'" + Path.GetFileName(p) + "' is larger than 2 GB. Only formats that are read in pieces open files of that size (binary PLY does); this one is read whole.");
                return File.ReadAllBytes(p);
            }
            catch (IOException e) { throw new SplatFormatException("Cannot read '" + p + "': " + e.Message, e); }
            catch (UnauthorizedAccessException e) { throw new SplatFormatException("Cannot read '" + p + "': " + e.Message, e); }
        }
    }

    /// <summary>
    /// Storage over bytes already in memory (downloads, tests, embedded assets). The main file can be read in pieces too, so a
    /// loader that streams (binary PLY) packs straight from the bytes instead of building a whole frame next to them (a
    /// browser player downloads into memory: a 6.1M PLY with SH3 is 1.4 GB as a frame).
    /// </summary>
    public sealed class MemorySplatStorage : ISplatStorage, ISplatStreamStorage
    {
        readonly string _mainName;
        readonly Dictionary<string, byte[]> _files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        public MemorySplatStorage(string mainName, byte[] main)
        {
            _mainName = mainName ?? "";
            _files[_mainName] = main ?? throw new SplatFormatException("No data.");
        }

        public MemorySplatStorage Add(string relativeName, byte[] data)
        {
            _files[relativeName.Replace('\\', '/')] = data;
            return this;
        }

        public string MainName { get { return _mainName; } }
        public byte[] ReadMain() { return _files[_mainName]; }
        public long MainLength { get { return _files[_mainName].Length; } }
        /// <summary>A read-only stream over the bytes (no copy); any number may be open.</summary>
        public Stream OpenMain() { return new MemoryStream(_files[_mainName], false); }
        public bool Exists(string relativeName) { return relativeName != null && _files.ContainsKey(relativeName.Replace('\\', '/')); }

        public byte[] Read(string relativeName)
        {
            byte[] d;
            if (relativeName == null || !_files.TryGetValue(relativeName.Replace('\\', '/'), out d))
                throw new SplatFormatException("The file references '" + relativeName + "', which was not provided.");
            return d;
        }
    }
}
