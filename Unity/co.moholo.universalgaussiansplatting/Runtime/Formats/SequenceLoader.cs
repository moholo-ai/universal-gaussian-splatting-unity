// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using Moholo.UniversalGaussianSplatting.Codecs;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// A sequence of still splat files played as an animation ("PLY sequence"; any still format
    /// works, and formats may not be mixed within one sequence).
    ///
    /// Two ways in:
    ///  - a folder of numbered files (frame_0001.ply, frame_0002.ply, ...): open the folder;
    ///  - a small JSON manifest, for explicit control or for sources that cannot list a folder:
    ///      { "splatSequence": 1, "fps": 30, "files": ["a.ply", "b.ply"] }
    ///    or { "splatSequence": 1, "fps": 30, "pattern": "frame_{0:0000}.ply", "start": 1, "count": 120 }
    /// Frames are decoded on demand; the two most recent stay cached.
    /// </summary>
    public sealed class SequenceLoader : ISplatLoader
    {
        public string Name { get { return "Splat sequence"; } }
        public string[] Extensions { get { return new[] { ".json" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            string s = System.Text.Encoding.ASCII.GetString(head, 0, headLength);
            return s.Contains("\"splatSequence\"") ? 95 : 0;
        }

        /// <summary>The frame file names and frame rate of a sequence manifest (the JSON bytes); throws SplatFormatException when it is not one.</summary>
        public static List<string> ReadManifest(byte[] main, out double fps)
        {
            JsonValue j = Json.Parse(main, 0, main.Length, "Splat sequence");
            if (!j.IsObject || !j.Has("splatSequence")) throw new SplatFormatException("Splat sequence: not a sequence manifest.");
            fps = j["fps"].AsDouble(30);
            if (!(fps > 0) || fps > 1000) throw new SplatFormatException("Splat sequence: 'fps' must be between 0 and 1000.");
            var files = new List<string>();
            if (j["files"].IsArray)
            {
                for (int i = 0; i < j["files"].Count; i++)
                {
                    string f = j["files"][i].AsString();
                    if (string.IsNullOrEmpty(f)) throw new SplatFormatException("Splat sequence: entry " + i + " of 'files' is not a file name.");
                    files.Add(f);
                }
            }
            else if (j["pattern"].IsString)
            {
                int start = j["start"].AsInt(0), count = j["count"].AsInt(-1);
                if (count < 1 || count > 1000000) throw new SplatFormatException("Splat sequence: 'count' must be between 1 and 1000000.");
                string pattern = j["pattern"].AsString();
                for (int i = 0; i < count; i++)
                {
                    try { files.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, start + i)); }
                    catch (FormatException) { throw new SplatFormatException("Splat sequence: 'pattern' is not a valid pattern (use {0} or {0:0000} for the frame number)."); }
                }
            }
            else throw new SplatFormatException("Splat sequence: the manifest needs 'files' or 'pattern'.");
            if (files.Count == 0) throw new SplatFormatException("Splat sequence: no frames listed.");
            return files;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            byte[] main = storage.ReadMain();
            double fps;
            List<string> files = ReadManifest(main, out fps);
            return new SequenceSource(storage, files, fps, options);
        }

        /// <summary>Builds a sequence from the numbered files of a folder, or returns null when the folder holds none.</summary>
        public static IGaussianSource FromFolder(ISplatStorage storage, IList<string> names, double fps, SplatLoadOptions options)
        {
            var frames = new List<KeyValuePair<long, string>>(); string ext = null;
            foreach (string n in names)
            {
                string lower = n.ToLowerInvariant();
                string e = lower.EndsWith(".compressed.ply") ? ".compressed.ply" : lower.LastIndexOf('.') >= 0 ? lower.Substring(lower.LastIndexOf('.')) : "";
                if (e != ".ply" && e != ".compressed.ply" && e != ".spz" && e != ".splat" && e != ".sog" && e != ".ksplat") continue;
                // the frame number is the last run of digits before the extension
                int end = n.Length - e.Length, p = end;
                while (p > 0 && n[p - 1] >= '0' && n[p - 1] <= '9') p--; // ASCII digits only
                if (p == end || end - p > 12) continue;
                if (ext == null) ext = e; else if (ext != e) continue;
                frames.Add(new KeyValuePair<long, string>(long.Parse(n.Substring(p, end - p), System.Globalization.CultureInfo.InvariantCulture), n));
            }
            if (frames.Count < 2) return null;
            frames.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : string.CompareOrdinal(a.Value, b.Value));
            var files = new List<string>();
            foreach (var f in frames) files.Add(f.Value);
            return new SequenceSource(storage, files, fps, options ?? new SplatLoadOptions());
        }
    }

    sealed class SequenceSource : IGaussianSource, IFrameAddressable
    {
        public GaussianFrame DecodeFrame(int index)
        {
            if (index < 0) index = 0; if (index >= _files.Count) index = _files.Count - 1;
            return Decode(index, out string format);
        }

        readonly ISplatStorage _storage; readonly List<string> _files; readonly SplatLoadOptions _options;
        readonly object _lock = new object();
        int _cachedA = -1, _cachedB = -1; GaussianFrame _frameA, _frameB;
        public GaussianSourceInfo Info { get; private set; }

        public SequenceSource(ISplatStorage storage, List<string> files, double fps, SplatLoadOptions options)
        {
            _storage = storage; _files = files; _options = options;
            // the first frame is decoded now so a broken sequence fails at open, with a clear message
            GaussianFrame first = Decode(0, out string format);
            _cachedA = 0; _frameA = first;
            Info = new GaussianSourceInfo
            {
                Format = "Splat sequence (" + format + ")", FrameCount = files.Count, FrameRate = fps, MaxCount = first.Count,
                ShDegree = first.ShDegree, Notes = files.Count + " frames",
            };
        }

        GaussianFrame Decode(int index, out string format)
        {
            string name = _files[index];
            if (!_storage.Exists(name)) throw new SplatFormatException("Splat sequence: frame " + index + " ('" + name + "') is missing.");
            byte[] bytes = _storage.Read(name);
            // a frame must be a still file: a manifest that lists a manifest (or itself) would never end
            if (SplatLoaderRegistry.Detect(bytes, name) is SequenceLoader)
                throw new SplatFormatException("Splat sequence: frame " + index + " ('" + name + "') is itself a sequence manifest.");
            var one = new MemorySplatStorage(name, bytes);
            try
            {
                using (IGaussianSource src = SplatLoaderRegistry.Open(one, _options))
                {
                    if (src is SequenceSource) throw new SplatFormatException("Splat sequence: a sequence cannot contain another sequence.");
                    format = src.Info.Format;
                    return src.OpenFrame(0);
                }
            }
            catch (SplatFormatException e) { throw new SplatFormatException("Splat sequence: frame " + index + " ('" + name + "'): " + e.Message, e); }
        }

        public GaussianFrame OpenFrame(double timeSeconds)
        {
            int index = (int)Math.Floor(timeSeconds * Info.FrameRate + 1e-6);
            if (index < 0) index = 0; if (index >= _files.Count) index = _files.Count - 1;
            lock (_lock)
            {
                if (index == _cachedA) return _frameA;
                if (index == _cachedB) { Swap(); return _frameA; }
                GaussianFrame f = Decode(index, out string format);
                _cachedB = _cachedA; _frameB = _frameA; _cachedA = index; _frameA = f;
                if (f.Count > Info.MaxCount) Info.MaxCount = f.Count;
                return f;
            }
        }

        void Swap()
        {
            int i = _cachedA; _cachedA = _cachedB; _cachedB = i;
            GaussianFrame f = _frameA; _frameA = _frameB; _frameB = f;
        }

        public void Dispose() { lock (_lock) { _frameA = _frameB = null; } }
    }
}
