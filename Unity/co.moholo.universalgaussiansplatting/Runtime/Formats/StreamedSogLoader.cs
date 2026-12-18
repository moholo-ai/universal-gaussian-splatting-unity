// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Moholo.UniversalGaussianSplatting.Codecs;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// Streamed SOG (PlayCanvas): an index file, <c>lod-meta.json</c>, with a tree of bounding boxes whose leaves point at
    /// runs of gaussians inside per-level chunk files (each chunk an unbundled SOG). Only the chunks the current view
    /// needs are read. The level of each leaf follows ONLY the distance from the viewer to the leaf's box, against fixed,
    /// authored distances. No
    /// budget, memory event or frame-rate signal changes the level or leaves a leaf out: every leaf is always drawn.
    /// Authored distances: <c>"lodDistances": [d1, d2, ...]</c> in lod-meta.json (data units, ascending; a leaf nearer than
    /// d1 is level 0, nearer than d2 level 1, ...), or <see cref="StreamedSogSource.LodDistances"/> set by the player before
    /// the first frame. Without either, a fixed default: level k up to <c>side/20 * 2^k</c>.
    /// </summary>
    public sealed class StreamedSogLoader : ISplatLoader
    {
        public string Name { get { return "Streamed SOG"; } }
        public string[] Extensions { get { return new[] { ".json" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            string lower = fileName.ToLowerInvariant();
            if (!lower.EndsWith(".json")) return 0;
            string s = System.Text.Encoding.ASCII.GetString(head, 0, headLength);
            bool index = s.Contains("\"lodLevels\"") || s.Contains("\"filenames\"");
            if (lower.EndsWith("lod-meta.json")) return index || headLength >= 4096 ? 96 : 60;
            return index && s.Contains("\"tree\"") ? 92 : 0;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            return new StreamedSogSource(storage, options ?? new SplatLoadOptions());
        }
    }

    /// <summary>A storage that reads everything relative to a sub-folder of another storage.</summary>
    sealed class SubSplatStorage : ISplatStorage
    {
        readonly ISplatStorage _parent; readonly string _prefix, _main;
        public SubSplatStorage(ISplatStorage parent, string mainPath)
        {
            _parent = parent;
            string p = mainPath.Replace('\\', '/');
            int slash = p.LastIndexOf('/');
            _prefix = slash >= 0 ? p.Substring(0, slash + 1) : "";
            _main = slash >= 0 ? p.Substring(slash + 1) : p;
        }
        public string MainName { get { return _main; } }
        public byte[] ReadMain() { return _parent.Read(_prefix + _main); }
        public bool Exists(string relativeName) { return relativeName != null && _parent.Exists(_prefix + relativeName); }
        public byte[] Read(string relativeName) { return _parent.Read(_prefix + relativeName); }
    }

    public sealed class StreamedSogSource : IGaussianSource, IViewDependentSource
    {
        sealed class Run { public int File = -1, Offset, Count; }
        sealed class Leaf
        {
            public float[] Min = new float[3], Max = new float[3];
            public Run[] Levels;
            public double Distance;   // to the viewer, this plan
            public int Want;          // level the plan chose (-1 = none)
            public int Shown = -2;    // level in the last assembled frame (-1 = nothing, -2 = never assembled)
        }
        sealed class Chunk { public GaussianFrame Frame; public long LastUse; public volatile bool Failed; }

        readonly ISplatStorage _storage;
        readonly SplatLoadOptions _options;
        readonly string[] _files;
        readonly Leaf[] _leaves;
        readonly int _levels;
        readonly Dictionary<int, Chunk> _chunks = new Dictionary<int, Chunk>();
        readonly object _lock = new object();
        readonly SogLoader _sog = new SogLoader();
        readonly CancellationTokenSource _stop = new CancellationTokenSource();
        Task _worker;

        // view (written by the caller, read by the worker)
        double _ex, _ey, _ez; bool _haveView; int _viewSerial;
        int _budget = int.MaxValue;   // kept for the interface; never changes what is drawn
        double _lodDistance = 0;
        double[] _lodDistances;        // authored thresholds (data units, ascending), null = the fixed default rule

        // frames handed to the caller
        GaussianFrame _ready; int _readyVersion, _version;
        readonly List<GaussianFrame> _free = new List<GaussianFrame>();
        int _outstanding, _allocated;
        long _clock;
        int _shDegree;
        volatile string _error;
        double _progress;
        long _bytesRead;

        public GaussianSourceInfo Info { get; private set; }
        /// <summary>Bounds of the whole scene in data space (min x, y, z, max x, y, z).</summary>
        public float[] SceneBounds { get; private set; }
        /// <summary>Gaussians per level, finest first.</summary>
        public long[] LevelCounts { get; private set; }
        public int LevelCount { get { return _levels; } }
        public int LeafCount { get { return _leaves.Length; } }
        public int ChunkCount { get { return _files.Length; } }
        public long BytesRead { get { return Interlocked.Read(ref _bytesRead); } }
        public string Error { get { return _error; } }

        /// <summary>Kept for <see cref="IViewDependentSource"/>. It is IGNORED for drawing: only the authored
        /// distances choose levels and every leaf is drawn.</summary>
        public int Budget
        {
            get { return _budget; }
            set { lock (_lock) { _budget = Math.Max(1000, value); } }
        }

        /// <summary>Authored LOD distances (data units, ascending): a leaf nearer than [0] is level 0, nearer than [1] level 1, ...
        /// and the coarsest level beyond the last. A fixed author setting: set it once, never from frame rate or memory.</summary>
        public double[] LodDistances
        {
            get { return _lodDistances == null ? null : (double[])_lodDistances.Clone(); }
            set { lock (_lock) { _lodDistances = ValidDistances(value); _viewSerial++; } }
        }

        static double[] ValidDistances(double[] d)
        {
            if (d == null || d.Length == 0) return null;
            var r = new double[d.Length];
            for (int i = 0; i < d.Length; i++)
            {
                if (double.IsNaN(d[i]) || double.IsInfinity(d[i]) || d[i] <= 0 || (i > 0 && d[i] < r[i - 1]))
                    throw new SplatFormatException("Streamed SOG: 'lodDistances' must be positive, finite and ascending.");
                r[i] = d[i];
            }
            return r;
        }

        /// <summary>The authored distance thresholds in force (after the default rule), one per level boundary.</summary>
        public double[] EffectiveLodDistances
        {
            get
            {
                var r = new double[Math.Max(0, _levels - 1)];
                double near = NearDefault();
                // authored: a leaf beyond the last authored distance is the coarsest level (extra boundaries = infinity)
                for (int k = 0; k < r.Length; k++) r[k] = _lodDistances != null ? (k < _lodDistances.Length ? _lodDistances[k] : double.PositiveInfinity) : near * Math.Pow(2, k);
                return r;
            }
        }

        double NearDefault()
        {
            double side = Math.Max(SceneBounds[3] - SceneBounds[0], Math.Max(SceneBounds[4] - SceneBounds[1], SceneBounds[5] - SceneBounds[2]));
            return _lodDistance > 0 ? _lodDistance : Math.Max(1e-6, side / 20.0);
        }

        /// <summary>
        /// Distance (data units) inside which a leaf is shown at full detail; each doubling of the distance steps one level
        /// coarser. 0 = automatic: a twentieth of the scene's largest side.
        /// </summary>
        public double LodDistance
        {
            get { return _lodDistance; }
            set { lock (_lock) { _lodDistance = Math.Max(0, value); _viewSerial++; } }
        }

        public double Progress { get { return _progress; } }
        /// <summary>Gaussians in the last assembled frame per level, finest first (diagnostics).</summary>
        public long[] ShownPerLevel { get { lock (_lock) { var r = new long[_levels]; foreach (Leaf l in _leaves) if (l.Shown >= 0) r[l.Shown] += l.Levels[l.Shown].Count; return r; } } }
        /// <summary>Leaves the last assembled frame did not draw (0 once the view is loaded).</summary>
        public int LeavesMissing { get { lock (_lock) { int n = 0; foreach (Leaf l in _leaves) if (l.Shown < 0) n++; return n; } } }
        /// <summary>True when the last assembled frame shows exactly the planned level of every leaf.</summary>
        public bool ShownComplete { get { lock (_lock) { foreach (Leaf l in _leaves) if (l.Shown != l.Want) return false; return _ready == null; } } }
        public int FrameVersion { get { return _readyVersion; } }

        public StreamedSogSource(ISplatStorage storage, SplatLoadOptions options)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            throw new SplatFormatException("Streamed SOG reads its chunks on a worker thread, which a browser build does not have yet. Open a single .sog file instead.");
#else
            _storage = storage; _options = options;
            byte[] main = storage.ReadMain();
            JsonValue meta = Json.Parse(main, 0, main.Length, "lod-meta.json");
            if (!meta.IsObject || !meta["tree"].IsObject || !meta["filenames"].IsArray)
                throw new SplatFormatException("Streamed SOG: lod-meta.json needs 'filenames' and 'tree'.");
            int version = meta.Has("version") ? meta["version"].AsInt(-1) : 1;
            if (version != 1) throw new SplatFormatException("Streamed SOG: version " + meta["version"].AsDouble() + " is not supported (this loader knows 1). Update the package.");
            _levels = meta["lodLevels"].AsInt(0);
            if (_levels < 1 || _levels > 32) throw new SplatFormatException("Streamed SOG: 'lodLevels' must be between 1 and 32.");
            int nf = meta["filenames"].Count;
            if (nf < 1 || nf > 1000000) throw new SplatFormatException("Streamed SOG: 'filenames' is empty or too long.");
            _files = new string[nf];
            for (int i = 0; i < nf; i++)
            {
                string name = meta["filenames"][i].AsString();
                if (string.IsNullOrEmpty(name)) throw new SplatFormatException("Streamed SOG: entry " + i + " of 'filenames' is not a path.");
                _files[i] = name;
            }
            if (meta["lodDistances"].IsArray)
            {
                var ld = new double[meta["lodDistances"].Count];
                for (int i = 0; i < ld.Length; i++) ld[i] = meta["lodDistances"][i].AsDouble();
                _lodDistances = ValidDistances(ld);
            }

            var leaves = new List<Leaf>();
            // the tree is walked without recursion: a damaged file must not be able to overflow the stack
            var stack = new Stack<KeyValuePair<JsonValue, int>>();
            stack.Push(new KeyValuePair<JsonValue, int>(meta["tree"], 0));
            int visited = 0;
            while (stack.Count > 0)
            {
                var top = stack.Pop(); JsonValue node = top.Key;
                if (++visited > 8000000 || top.Value > 4096) throw new SplatFormatException("Streamed SOG: the tree is too large or too deep.");
                if (!node.IsObject) throw new SplatFormatException("Streamed SOG: a tree node is not an object.");
                if (node["children"].IsArray)
                {
                    for (int i = node["children"].Count - 1; i >= 0; i--) stack.Push(new KeyValuePair<JsonValue, int>(node["children"][i], top.Value + 1));
                    continue;
                }
                if (!node["lods"].IsObject) continue; // an empty node
                float[] mn = node["bound"]["min"].AsFloatArray(), mx = node["bound"]["max"].AsFloatArray();
                if (mn == null || mx == null || mn.Length < 3 || mx.Length < 3) throw new SplatFormatException("Streamed SOG: a leaf has no bounding box.");
                var leaf = new Leaf { Levels = new Run[_levels] };
                for (int a = 0; a < 3; a++)
                {
                    if (float.IsNaN(mn[a]) || float.IsNaN(mx[a]) || float.IsInfinity(mn[a]) || float.IsInfinity(mx[a])) throw new SplatFormatException("Streamed SOG: a bounding box is not finite.");
                    leaf.Min[a] = Math.Min(mn[a], mx[a]); leaf.Max[a] = Math.Max(mn[a], mx[a]);
                }
                bool any = false;
                foreach (var kv in node["lods"].Members)
                {
                    int level;
                    if (!int.TryParse(kv.Key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out level) || level < 0 || level >= _levels) continue;
                    int file = kv.Value["file"].AsInt(-1), offset = kv.Value["offset"].AsInt(-1), count = kv.Value["count"].AsInt(-1);
                    if (file < 0 || file >= nf || offset < 0 || count < 0) throw new SplatFormatException("Streamed SOG: a leaf points outside 'filenames' or has a negative run.");
                    if (count == 0) continue;
                    leaf.Levels[level] = new Run { File = file, Offset = offset, Count = count }; any = true;
                }
                if (any) leaves.Add(leaf);
            }
            if (leaves.Count == 0) throw new SplatFormatException("Streamed SOG: the tree has no gaussians.");
            _leaves = leaves.ToArray();

            var b = new float[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue };
            var counts = new long[_levels];
            foreach (Leaf l in _leaves)
            {
                for (int a = 0; a < 3; a++) { b[a] = Math.Min(b[a], l.Min[a]); b[3 + a] = Math.Max(b[3 + a], l.Max[a]); }
                for (int k = 0; k < _levels; k++) if (l.Levels[k] != null) counts[k] += l.Levels[k].Count;
            }
            SceneBounds = b; LevelCounts = counts;
            long finest = 0; foreach (long c in counts) finest = Math.Max(finest, c);

            // The first picture: the coarsest level around the middle of the scene, read here so that opening returns
            // something to draw. Everything after that arrives on the worker.
            _ex = (b[0] + b[3]) * 0.5; _ey = (b[1] + b[4]) * 0.5; _ez = (b[2] + b[5]) * 0.5;
            Plan(_ex, _ey, _ez);
            int firstFile = -1; double best = double.MaxValue;
            foreach (Leaf l in _leaves)
            {
                int k = CoarsestLevel(l);
                if (k >= 0 && l.Distance < best) { best = l.Distance; firstFile = l.Levels[k].File; }
            }
            Chunk first = LoadChunk(firstFile);
            if (first == null || first.Frame == null) throw new SplatFormatException("Streamed SOG: could not read the first chunk '" + _files[firstFile] + "'" + (_error != null ? ": " + _error : "."));
            _shDegree = first.Frame.ShDegree;
            lock (_lock) _chunks[firstFile] = first;
            GaussianFrame f = Assemble();
            _ready = f; _readyVersion = ++_version;

            Info = new GaussianSourceInfo
            {
                Format = "Streamed SOG", FrameCount = 1, FrameRate = 0, MaxCount = (int)Math.Min(int.MaxValue, finest), ShDegree = _shDegree,
                Notes = _levels + " levels, " + _leaves.Length + " leaves, " + nf + " chunks, " + finest.ToString(System.Globalization.CultureInfo.InvariantCulture) + " gaussians at full detail"
            };
            _worker = Task.Run(() => Work(_stop.Token));
#endif
        }

        static int CoarsestLevel(Leaf l) { for (int k = l.Levels.Length - 1; k >= 0; k--) if (l.Levels[k] != null) return k; return -1; }

        public GaussianFrame OpenFrame(double timeSeconds)
        {
            lock (_lock) { if (_ready != null) { _outstanding++; GaussianFrame f = _ready; _ready = null; _last = f; return f; } return _last; }
        }
        GaussianFrame _last;

        public void SetView(double x, double y, double z)
        {
            lock (_lock)
            {
                if (_haveView && Math.Abs(x - _ex) + Math.Abs(y - _ey) + Math.Abs(z - _ez) < 1e-9) return;
                _ex = x; _ey = y; _ez = z; _haveView = true; _viewSerial++;
            }
        }

        public GaussianFrame AcquireFrame()
        {
            lock (_lock)
            {
                if (_ready == null) return null;
                GaussianFrame f = _ready; _ready = null; _outstanding++; _last = f;
                return f;
            }
        }

        public void ReleaseFrame(GaussianFrame frame)
        {
            if (frame == null) return;
            lock (_lock) { _outstanding = Math.Max(0, _outstanding - 1); if (!ReferenceEquals(frame, _last) && !_free.Contains(frame) && !ReferenceEquals(frame, _ready)) _free.Add(frame); Monitor.PulseAll(_lock); }
        }

        // ---- planning -------------------------------------------------------------------------------------------

        static double BoxDistance(Leaf l, double x, double y, double z)
        {
            double dx = Math.Max(Math.Max(l.Min[0] - x, 0), x - l.Max[0]);
            double dy = Math.Max(Math.Max(l.Min[1] - y, 0), y - l.Max[1]);
            double dz = Math.Max(Math.Max(l.Min[2] - z, 0), z - l.Max[2]);
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        int LevelAt(Leaf l, double distance)
        {
            int want = 0;
            if (_lodDistances != null)
            {
                while (want < _lodDistances.Length && distance >= _lodDistances[want]) want++;
            }
            else
            {
                double near = NearDefault();
                want = distance <= near ? 0 : (int)Math.Floor(Math.Log(distance / near, 2.0)) + 1;
            }
            if (want >= _levels) want = _levels - 1;
            // the nearest level that exists: coarser first, then finer (a leaf is never left out)
            for (int k = want; k < _levels; k++) if (l.Levels[k] != null) return k;
            for (int k = want - 1; k >= 0; k--) if (l.Levels[k] != null) return k;
            return -1;
        }

        /// <summary>Chooses a level per leaf from the authored distances only. Every leaf gets a level. Leaves it in Leaf.Want.</summary>
        void Plan(double x, double y, double z)
        {
            foreach (Leaf l in _leaves) { l.Distance = BoxDistance(l, x, y, z); l.Want = LevelAt(l, l.Distance); }
        }

        // ---- reading --------------------------------------------------------------------------------------------

        Chunk LoadChunk(int file)
        {
            var c = new Chunk();
            try
            {
                var sub = new CountingStorage(new SubSplatStorage(_storage, _files[file]), this);
                using (IGaussianSource src = _sog.Load(sub, _options)) c.Frame = src.OpenFrame(0);
                if (c.Frame == null) c.Failed = true;
            }
            catch (SplatFormatException e) { c.Failed = true; _error = "chunk '" + _files[file] + "': " + e.Message; }
            catch (System.IO.IOException e) { c.Failed = true; _error = "chunk '" + _files[file] + "': " + e.Message; }
            return c;
        }

        sealed class CountingStorage : ISplatStorage
        {
            readonly ISplatStorage _s; readonly StreamedSogSource _o;
            public CountingStorage(ISplatStorage s, StreamedSogSource o) { _s = s; _o = o; }
            public string MainName { get { return _s.MainName; } }
            public byte[] ReadMain() { byte[] d = _s.ReadMain(); Interlocked.Add(ref _o._bytesRead, d.Length); return d; }
            public bool Exists(string n) { return _s.Exists(n); }
            public byte[] Read(string n) { byte[] d = _s.Read(n); Interlocked.Add(ref _o._bytesRead, d.Length); return d; }
        }

        /// <summary>The level of a leaf that can be drawn now: the wanted one, else a coarser resident level, else the finer one already shown.</summary>
        int Drawable(Leaf l)
        {
            if (l.Want < 0) return -1;
            for (int k = l.Want; k < _levels; k++) if (l.Levels[k] != null && Resident(l.Levels[k].File)) return k;
            // a finer resident level while the wanted one has not arrived: never a hole where a level is already in memory
            for (int k = l.Want - 1; k >= 0; k--) if (l.Levels[k] != null && Resident(l.Levels[k].File)) return k;
            return -1;
        }

        bool Resident(int file) { Chunk c; return _chunks.TryGetValue(file, out c) && c.Frame != null; }

        void Work(CancellationToken stop)
        {
            int plannedSerial = -1;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double lastAssemble = -1e9;
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    double x, y, z; int serial;
                    lock (_lock) { x = _ex; y = _ey; z = _ez; serial = _viewSerial; }
                    if (serial != plannedSerial) { lock (_lock) Plan(x, y, z); plannedSerial = serial; }

                    // the nearest wanted chunk that is not resident
                    int next = -1; double best = double.MaxValue; long wanted = 0, have = 0;
                    lock (_lock)
                    {
                        foreach (Leaf l in _leaves)
                        {
                            if (l.Want < 0) continue;
                            Run r = l.Levels[l.Want]; wanted += r.Count;
                            Chunk c;
                            if (_chunks.TryGetValue(r.File, out c)) { if (c.Frame != null) { have += r.Count; c.LastUse = _clock; } continue; }
                            if (l.Distance < best) { best = l.Distance; next = r.File; }
                        }
                        _clock++;
                    }
                    _progress = wanted > 0 ? (double)have / wanted : 1;

                    bool changed = false;
                    if (next >= 0)
                    {
                        Chunk c = LoadChunk(next);
                        lock (_lock) { _chunks[next] = c; if (c.Frame != null) c.LastUse = _clock; }
                        changed = c.Frame != null;
                        Evict(wanted);
                    }

                    // a new picture when what can be drawn differs from what was assembled; not more often than a few times a second while chunks arrive
                    bool differs = false;
                    lock (_lock) foreach (Leaf l in _leaves) if (Drawable(l) != l.Shown) { differs = true; break; }
                    bool due = next < 0 || sw.Elapsed.TotalSeconds - lastAssemble > 0.35;
                    if (differs && due)
                    {
                        bool room;
                        lock (_lock)
                        {
                            // Two buffers exist at most: the one on screen and one more. A frame that was never taken is
                            // overwritten; when the second buffer is still with the caller (being uploaded), wait for it.
                            if (_ready != null) { _free.Add(_ready); _ready = null; }
                            room = _free.Count > 0 || _allocated < 2;
                        }
                        if (room)
                        {
                            GaussianFrame f = Assemble();
                            lock (_lock) { _ready = f; _readyVersion = ++_version; }
                            lastAssemble = sw.Elapsed.TotalSeconds;
                        }
                        else lock (_lock) Monitor.Wait(_lock, 20);
                    }
                    else if (next < 0 && !changed)
                    {
                        lock (_lock) { if (_viewSerial == plannedSerial) Monitor.Wait(_lock, 50); }
                    }
                }
            }
            catch (Exception e) { _error = e.Message; }
        }

        /// <summary>Cache only: drops chunk files no leaf wants or shows once the resident gaussians pass twice what the view
        /// wants (at least 3 million), least recently wanted first. Never touches what is drawn.</summary>
        void Evict(long wanted)
        {
            lock (_lock)
            {
                long resident = 0; foreach (var kv in _chunks) if (kv.Value.Frame != null) resident += kv.Value.Frame.Count;
                long cap = Math.Max(wanted * 2, 3000000);
                if (resident <= cap) return;
                var keep = new HashSet<int>();
                foreach (Leaf l in _leaves)
                {
                    if (l.Want >= 0) keep.Add(l.Levels[l.Want].File);
                    if (l.Shown >= 0) keep.Add(l.Levels[l.Shown].File); // still referenced by the frame on screen
                    int d = Drawable(l); if (d >= 0) keep.Add(l.Levels[d].File);
                }
                var victims = new List<KeyValuePair<long, int>>();
                foreach (var kv in _chunks) if (kv.Value.Frame != null && !keep.Contains(kv.Key)) victims.Add(new KeyValuePair<long, int>(kv.Value.LastUse, kv.Key));
                victims.Sort((a, b) => a.Key.CompareTo(b.Key));
                foreach (var v in victims)
                {
                    if (resident <= cap) break;
                    resident -= _chunks[v.Value].Frame.Count; _chunks.Remove(v.Value);
                }
            }
        }

        /// <summary>Builds one frame from the runs that can be drawn now.</summary>
        GaussianFrame Assemble()
        {
            var runs = new List<KeyValuePair<GaussianFrame, Run>>();
            long total = 0;
            lock (_lock)
            {
                foreach (Leaf l in _leaves)
                {
                    int k = Drawable(l); l.Shown = k;
                    if (k < 0) continue;
                    Run r = l.Levels[k]; GaussianFrame src = _chunks[r.File].Frame;
                    if ((long)r.Offset + r.Count > src.Count) { _error = "a leaf points past the end of chunk '" + _files[r.File] + "'"; l.Shown = -1; continue; }
                    runs.Add(new KeyValuePair<GaussianFrame, Run>(src, r)); total += r.Count;
                }
            }
            if (total > int.MaxValue / 64) total = int.MaxValue / 64;
            int n = (int)total, rest = GaussianFrame.RestCoeffCount(_shDegree) * 3;
            GaussianFrame f = null;
            lock (_lock)
            {
                // buffers are used again and again: large arrays that come and go are what
                // exhausts memory on engines whose collector does not compact
                for (int i = 0; i < _free.Count; i++)
                    if (_free[i].Opacities != null && _free[i].Opacities.Length >= n && _free[i].Opacities.Length <= n * 2L + 65536) { f = _free[i]; _free.RemoveAt(i); break; }
                if (f == null) { _allocated -= _free.Count; _free.Clear(); } // buffers of the wrong size are let go
                if (f == null) _allocated++;
            }
            if (f == null)
            {
                // sized for this frame plus an eighth, so small level changes reuse it (was sized by the budget, which overflowed
                // int when the budget is 'all' = int.MaxValue)
                int cap = (int)Math.Min(int.MaxValue / 64, n + (long)n / 8 + 1024);
                f = new GaussianFrame
                {
                    Positions = new float[(long)cap * 3], Scales = new float[(long)cap * 3], Rotations = new float[(long)cap * 4], Opacities = new float[cap],
                    ShDc = new float[(long)cap * 3], ShRest = rest > 0 ? new float[(long)cap * rest] : null
                };
            }
            f.Count = n; f.ShDegree = _shDegree; f.ShDegrees = null;
            int at = 0;
            foreach (var kv in runs)
            {
                GaussianFrame s = kv.Key; Run r = kv.Value;
                int c = Math.Min(r.Count, n - at); if (c <= 0) break;
                Array.Copy(s.Positions, (long)r.Offset * 3, f.Positions, (long)at * 3, (long)c * 3);
                Array.Copy(s.Scales, (long)r.Offset * 3, f.Scales, (long)at * 3, (long)c * 3);
                Array.Copy(s.Rotations, (long)r.Offset * 4, f.Rotations, (long)at * 4, (long)c * 4);
                Array.Copy(s.Opacities, r.Offset, f.Opacities, at, c);
                Array.Copy(s.ShDc, (long)r.Offset * 3, f.ShDc, (long)at * 3, (long)c * 3);
                if (rest > 0)
                {
                    int srest = GaussianFrame.RestCoeffCount(s.ShDegree) * 3;
                    if (s.ShRest != null && srest == rest) Array.Copy(s.ShRest, (long)r.Offset * rest, f.ShRest, (long)at * rest, (long)c * rest);
                    else
                    {
                        // a chunk with fewer bands: its coefficients first, zeros above
                        Array.Clear(f.ShRest, at * rest, c * rest);
                        if (s.ShRest != null) for (int i = 0; i < c; i++) Array.Copy(s.ShRest, (long)(r.Offset + i) * srest, f.ShRest, (long)(at + i) * rest, Math.Min(srest, rest));
                    }
                }
                at += c;
            }
            f.Count = at;
            return f;
        }

        public void Dispose()
        {
            _stop.Cancel();
            lock (_lock) Monitor.PulseAll(_lock);
            try { if (_worker != null) _worker.Wait(2000); } catch (AggregateException) { }
            lock (_lock) { _chunks.Clear(); _free.Clear(); _ready = null; _last = null; }
        }
    }
}
