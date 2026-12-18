// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.Text;
using Moholo.UniversalGaussianSplatting.Codecs;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// Reader for the binary "crate" form of USD (".usdc"), limited to what a splat needs: the
    /// prim hierarchy, attribute defaults (numeric scalars, tuples, arrays, tokens) and stage
    /// metadata. Layout: an 88-byte bootstrap, then sections named in a table of contents
    /// (TOKENS, STRINGS, FIELDS, FIELDSETS, PATHS, SPECS). Index tables are delta-coded integers
    /// inside LZ4 blocks; values are 8-byte descriptors that either hold the value or point at it.
    /// </summary>
    public sealed class UsdcReader
    {
        readonly byte[] _d; readonly long _maxBytes;
        int _major, _minor;
        string[] _tokens;
        uint[] _fieldToken; ulong[] _fieldRep; uint[] _fieldSets;
        string[] _pathName; int[] _pathParent; bool[] _pathIsProperty;

        UsdcReader(byte[] d, long maxBytes) { _d = d; _maxBytes = maxBytes; }

        public static bool LooksLikeUsdc(byte[] d, int n)
        {
            return n >= 8 && d[0] == 'P' && d[1] == 'X' && d[2] == 'R' && d[3] == '-' && d[4] == 'U' && d[5] == 'S' && d[6] == 'D' && d[7] == 'C';
        }

        static SplatFormatException Bad(string why) { return new SplatFormatException("USD: binary file is malformed (" + why + ")."); }

        public static UsdScene Parse(byte[] data, SplatLoadOptions options)
        {
            if (!LooksLikeUsdc(data, data.Length) || data.Length < 88) throw Bad("no crate header");
            var r = new UsdcReader(data, (long)options.MaxSplats * 256 + (64 << 20));
            return r.Run();
        }

        // ---- compressed building blocks ----
        byte[] Decompress(ref ByteReader r, long compressedSize, long uncompressedSize, bool exact = true)
        {
            if (compressedSize < 1 || compressedSize > r.Remaining) throw Bad("compressed block runs past the end");
            if (uncompressedSize < 0 || uncompressedSize > _maxBytes) throw new SplatFormatException("USD: a compressed block expands past the allowed size.");
            int start = r.Pos; r.Skip(compressedSize);
            int chunks = _d[start];
            if (chunks == 0)
                return exact ? Lz4.Block(_d, start + 1, (int)compressedSize - 1, uncompressedSize, _maxBytes)
                             : Lz4.BlockUpTo(_d, start + 1, (int)compressedSize - 1, uncompressedSize, _maxBytes);
            // several chunks: each is an int32 size and a block; all but the last expand to a fixed chunk size
            var o = new byte[uncompressedSize]; long at = 0; int p = start + 1, end = start + (int)compressedSize;
            const long ChunkSize = 2147483584; // largest input one block can represent
            for (int c = 0; c < chunks; c++)
            {
                if (end - p < 4) throw Bad("truncated chunk");
                int size = (int)Bits.U32(_d, p); p += 4;
                if (size < 0 || size > end - p) throw Bad("bad chunk size");
                long want = Math.Min(ChunkSize, uncompressedSize - at);
                byte[] part = Lz4.Block(_d, p, size, want, _maxBytes);
                Buffer.BlockCopy(part, 0, o, (int)at, part.Length); at += part.Length; p += size;
            }
            if (at != uncompressedSize) throw Bad("chunked block has the wrong size");
            return o;
        }

        static long EncodedSize(long count, int width) { return count == 0 ? 0 : width + (count * 2 + 7) / 8 + count * width; }

        /// <summary>Delta-coded integers: a common delta, 2-bit codes (0 = common, 1/2/3 = 1/2/4-byte delta), then the deltas.</summary>
        uint[] Ints(ref ByteReader r, long count)
        {
            if (count < 0 || count > _maxBytes / 4) throw Bad("bad integer count");
            if (count == 0) return new uint[0];
            long compressed = (long)r.U64();
            // the encoded size depends on the values; EncodedSize is its upper bound
            byte[] e = Decompress(ref r, compressed, EncodedSize(count, 4), false);
            return DecodeInts32(e, count);
        }

        static uint[] DecodeInts32(byte[] e, long count)
        {
            var o = new uint[count];
            long codesBytes = (count * 2 + 7) / 8;
            if (e.Length < 4 + codesBytes) throw Bad("integer table too short");
            int common = (int)Bits.U32(e, 0);
            long cp = 4, vp = 4 + codesBytes; int prev = 0;
            for (long i = 0; i < count; i++)
            {
                int code = (e[cp + (i >> 2)] >> (int)((i & 3) * 2)) & 3;
                int delta;
                if (code == 0) delta = common;
                else if (code == 1) { if (vp + 1 > e.Length) throw Bad("integer table too short"); delta = (sbyte)e[vp]; vp += 1; }
                else if (code == 2) { if (vp + 2 > e.Length) throw Bad("integer table too short"); delta = (short)Bits.U16(e, (int)vp); vp += 2; }
                else { if (vp + 4 > e.Length) throw Bad("integer table too short"); delta = (int)Bits.U32(e, (int)vp); vp += 4; }
                prev = unchecked(prev + delta);
                o[i] = (uint)prev;
            }
            return o;
        }

        ByteReader Section(Dictionary<string, long[]> toc, string name)
        {
            long[] s;
            if (!toc.TryGetValue(name, out s)) throw Bad("section " + name + " is missing");
            if (s[0] < 0 || s[1] < 0 || s[0] > _d.Length || s[1] > _d.Length - s[0]) throw Bad("section " + name + " runs past the end of the file");
            return new ByteReader(_d, (int)s[0], (int)s[1]);
        }

        UsdScene Run()
        {
            _major = _d[8]; _minor = _d[9];
            if (_major != 0 || _minor < 7) throw new SplatFormatException("USD: crate version " + _major + "." + _minor + " is not supported (needs 0.7 or newer; re-save the file with a current USD).");
            long tocOffset = (long)Bits.U32(_d, 16) | (long)Bits.U32(_d, 20) << 32;
            if (tocOffset < 88 || tocOffset > _d.Length - 8) throw Bad("table of contents out of range (file truncated)");
            var tr = new ByteReader(_d, (int)tocOffset, _d.Length - (int)tocOffset);
            long sections = (long)tr.U64();
            if (sections < 1 || sections > 64) throw Bad("bad section count");
            var toc = new Dictionary<string, long[]>();
            for (int i = 0; i < sections; i++)
            {
                string name = tr.Ascii(16); int z = name.IndexOf('\0'); if (z >= 0) name = name.Substring(0, z);
                long start = (long)tr.U64(), size = (long)tr.U64();
                toc[name] = new[] { start, size };
            }

            // tokens
            ByteReader r = Section(toc, "TOKENS");
            long numTokens = (long)r.U64(), rawSize = (long)r.U64(), compSize = (long)r.U64();
            if (numTokens < 0 || numTokens > 50000000) throw Bad("bad token count");
            byte[] tok = Decompress(ref r, compSize, rawSize);
            _tokens = new string[numTokens];
            int tp = 0;
            for (long i = 0; i < numTokens; i++)
            {
                int s = tp; while (tp < tok.Length && tok[tp] != 0) tp++;
                if (tp >= tok.Length && i + 1 < numTokens) throw Bad("token table too short");
                _tokens[i] = Encoding.UTF8.GetString(tok, s, tp - s); tp++;
            }

            // fields: a token (the field name) and a value descriptor each
            r = Section(toc, "FIELDS");
            long numFields = (long)r.U64();
            _fieldToken = Ints(ref r, numFields);
            long repsComp = (long)r.U64();
            byte[] reps = Decompress(ref r, repsComp, numFields * 8);
            _fieldRep = new ulong[numFields];
            for (long i = 0; i < numFields; i++) _fieldRep[i] = Bits.U32(reps, (int)(i * 8)) | (ulong)Bits.U32(reps, (int)(i * 8 + 4)) << 32;

            r = Section(toc, "FIELDSETS");
            _fieldSets = Ints(ref r, (long)r.U64());

            // paths: a pre-order tree encoded as (path index, element token, jump)
            r = Section(toc, "PATHS");
            long numPaths = (long)r.U64();
            if (numPaths < 0 || numPaths > 50000000) throw Bad("bad path count");
            long numEncoded = (long)r.U64();
            if (numEncoded < 0 || numEncoded > numPaths) throw Bad("bad path count");
            uint[] pathIndexes = Ints(ref r, numEncoded), elementTokens = Ints(ref r, numEncoded), jumps = Ints(ref r, numEncoded);
            _pathName = new string[numPaths]; _pathParent = new int[numPaths]; _pathIsProperty = new bool[numPaths];
            for (int i = 0; i < numPaths; i++) _pathParent[i] = -2;
            BuildPaths(pathIndexes, elementTokens, jumps);

            r = Section(toc, "SPECS");
            long numSpecs = (long)r.U64();
            uint[] specPath = Ints(ref r, numSpecs), specFieldSet = Ints(ref r, numSpecs), specType = Ints(ref r, numSpecs);

            // assemble prims, then hang attributes on them
            var scene = new UsdScene();
            var primOfPath = new Dictionary<int, int>();
            for (long s = 0; s < numSpecs; s++)
            {
                int path = (int)specPath[s];
                if (path < 0 || path >= numPaths || _pathParent[path] == -2) continue;
                if (specType[s] == 7) { ReadStage(scene, specFieldSet[s]); continue; }
                if (specType[s] != 6) continue;
                var prim = new UsdPrim { Name = _pathName[path] ?? "" };
                ulong rep;
                if (FindField(specFieldSet[s], "typeName", out rep)) prim.TypeName = TokenValue(rep);
                primOfPath[path] = scene.Prims.Count; scene.Prims.Add(prim);
            }
            foreach (var kv in primOfPath)
            {
                int parentPath = _pathParent[kv.Key], pp;
                scene.Prims[kv.Value].Parent = parentPath >= 0 && primOfPath.TryGetValue(parentPath, out pp) ? pp : -1;
            }
            for (long s = 0; s < numSpecs; s++)
            {
                if (specType[s] != 1) continue;
                int path = (int)specPath[s];
                if (path < 0 || path >= numPaths || !_pathIsProperty[path]) continue;
                int owner;
                if (!primOfPath.TryGetValue(_pathParent[path], out owner)) continue;
                ulong typeRep, valueRep;
                string type = FindField(specFieldSet[s], "typeName", out typeRep) ? TokenValue(typeRep) : "";
                if (!FindField(specFieldSet[s], "default", out valueRep)) continue;
                UsdValue v = Value(valueRep, type);
                if (v != null) scene.Prims[owner].Attributes[_pathName[path]] = v;
            }
            return scene;
        }

        void BuildPaths(uint[] pathIndexes, uint[] elementTokens, uint[] jumps)
        {
            int n = pathIndexes.Length;
            if (n == 0) return;
            // explicit stack instead of recursion: (start index, parent path index)
            var stack = new Stack<long>();
            stack.Push(0L << 32 | 0xFFFFFFFFL);
            int visited = 0;
            while (stack.Count > 0)
            {
                long top = stack.Pop();
                int cur = (int)(top >> 32); int parent = (int)(uint)(top & 0xFFFFFFFFL) == unchecked((int)0xFFFFFFFF) ? -1 : (int)(top & 0xFFFFFFFFL);
                bool first = parent == -1 && cur == 0;
                for (;;)
                {
                    if (cur < 0 || cur >= n || ++visited > n) { if (visited > n) throw Bad("path tree loops"); throw Bad("path tree out of range"); }
                    int pi = (int)pathIndexes[cur];
                    if (pi < 0 || pi >= _pathName.Length) throw Bad("path index out of range");
                    if (first) { _pathName[pi] = ""; _pathParent[pi] = -1; first = false; }
                    else
                    {
                        int t = (int)elementTokens[cur]; bool prop = t < 0; if (prop) t = -t;
                        if (t < 0 || t >= _tokens.Length) throw Bad("path token out of range");
                        _pathName[pi] = _tokens[t]; _pathParent[pi] = parent; _pathIsProperty[pi] = prop;
                    }
                    int jump = (int)jumps[cur];
                    bool hasChild = jump > 0 || jump == -1, hasSibling = jump >= 0;
                    if (hasChild)
                    {
                        if (hasSibling) stack.Push((long)(cur + jump) << 32 | (uint)parent);
                        parent = pi; cur++;
                    }
                    else if (hasSibling) cur++;
                    else break;
                }
            }
        }

        bool FindField(uint fieldSetStart, string name, out ulong rep)
        {
            rep = 0;
            for (long i = fieldSetStart; i < _fieldSets.Length; i++)
            {
                uint f = _fieldSets[i];
                if (f == 0xFFFFFFFFu) return false;
                if (f >= _fieldToken.Length) throw Bad("field index out of range");
                uint t = _fieldToken[f];
                if (t < _tokens.Length && _tokens[t] == name) { rep = _fieldRep[f]; return true; }
            }
            return false;
        }

        string TokenValue(ulong rep)
        {
            long payload = (long)(rep & 0xFFFFFFFFFFFFUL);
            int type = (int)((rep >> 48) & 0xFF);
            if (type != 11 || (rep >> 62 & 1) == 0 || payload < 0 || payload >= _tokens.Length) return "";
            return _tokens[payload];
        }

        void ReadStage(UsdScene scene, uint fieldSet)
        {
            ulong rep;
            if (FindField(fieldSet, "upAxis", out rep)) { string a = TokenValue(rep); if (a == "Y" || a == "Z") scene.UpAxis = a; }
            if (FindField(fieldSet, "metersPerUnit", out rep))
            {
                UsdValue v = Value(rep, "double");
                if (v != null && v.Doubles != null && v.Doubles.Length == 1 && v.Doubles[0] > 0) scene.MetersPerUnit = v.Doubles[0];
            }
        }

        // element layout of the numeric crate types: component kind (h = half, f = float, d = double, i = int32, u = uint32, b = byte) and component count
        static bool Numeric(int type, out char kind, out int comps)
        {
            switch (type)
            {
                case 1: case 2: kind = 'b'; comps = 1; return true;
                case 3: kind = 'i'; comps = 1; return true;
                case 4: kind = 'u'; comps = 1; return true;
                case 7: kind = 'h'; comps = 1; return true;
                case 8: kind = 'f'; comps = 1; return true;
                case 9: kind = 'd'; comps = 1; return true;
                case 15: kind = 'd'; comps = 16; return true;
                case 16: kind = 'd'; comps = 4; return true;
                case 17: kind = 'f'; comps = 4; return true;
                case 18: kind = 'h'; comps = 4; return true;
                case 19: kind = 'd'; comps = 2; return true;
                case 20: kind = 'f'; comps = 2; return true;
                case 21: kind = 'h'; comps = 2; return true;
                case 22: kind = 'i'; comps = 2; return true;
                case 23: kind = 'd'; comps = 3; return true;
                case 24: kind = 'f'; comps = 3; return true;
                case 25: kind = 'h'; comps = 3; return true;
                case 26: kind = 'i'; comps = 3; return true;
                case 27: kind = 'd'; comps = 4; return true;
                case 28: kind = 'f'; comps = 4; return true;
                case 29: kind = 'h'; comps = 4; return true;
                case 30: kind = 'i'; comps = 4; return true;
            }
            kind = ' '; comps = 0; return false;
        }

        static int KindSize(char k) { return k == 'b' ? 1 : k == 'h' ? 2 : k == 'd' ? 8 : 4; }

        double Component(int offset, char kind)
        {
            switch (kind)
            {
                case 'b': return _d[offset];
                case 'h': return Bits.HalfToSingle(Bits.U16(_d, offset));
                case 'f': return Bits.F32(_d, offset);
                case 'i': return (int)Bits.U32(_d, offset);
                case 'u': return Bits.U32(_d, offset);
                default: return BitConverter.Int64BitsToDouble((long)(Bits.U32(_d, offset) | (ulong)Bits.U32(_d, offset + 4) << 32));
            }
        }

        UsdValue Value(ulong rep, string typeName)
        {
            long payload = (long)(rep & 0xFFFFFFFFFFFFUL);
            int type = (int)((rep >> 48) & 0xFF);
            bool isArray = (rep >> 63 & 1) != 0, inlined = (rep >> 62 & 1) != 0, compressed = (rep >> 61 & 1) != 0;
            var v = new UsdValue { TypeName = typeName };
            if (type == 11 || type == 10)
            {
                // tokens (and strings, which index a table of token indices that this reader does not need)
                if (type == 10) return null;
                if (!isArray) { v.Strings = new[] { TokenValue(rep) }; return v; }
                if (payload == 0) { v.Strings = new string[0]; return v; }
                var r = new ByteReader(_d); r.Seek(payload);
                long count = (long)r.U64();
                if (count < 0 || count > r.Remaining / 4) throw Bad("token array runs past the end");
                v.Strings = new string[count];
                for (long i = 0; i < count; i++) { uint t = r.U32(); v.Strings[i] = t < _tokens.Length ? _tokens[t] : ""; }
                return v;
            }
            char kind; int comps;
            if (!Numeric(type, out kind, out comps)) return null;
            bool quat = type >= 16 && type <= 18;
            v.TupleSize = comps;
            if (!isArray)
            {
                var d = new double[comps];
                if (inlined)
                {
                    if (comps == 1)
                    {
                        uint bits = (uint)payload;
                        d[0] = kind == 'f' || kind == 'd' ? Bits.ToSingle(bits) : kind == 'h' ? Bits.HalfToSingle((ushort)bits) : kind == 'i' ? (int)bits : bits;
                    }
                    else if (comps == 16)
                    {
                        // a matrix stored inline keeps only its diagonal, as signed bytes
                        for (int i = 0; i < 4; i++) d[i * 5] = (sbyte)(payload >> (8 * i));
                    }
                    else for (int i = 0; i < comps; i++) d[i] = (sbyte)(payload >> (8 * i)); // small integer tuples
                }
                else
                {
                    int size = KindSize(kind);
                    if (payload < 0 || payload + (long)comps * size > _d.Length) throw Bad("value points outside the file");
                    for (int i = 0; i < comps; i++) d[i] = Component((int)payload + i * size, kind);
                }
                // quaternions are stored imaginary first, real last: already (x, y, z, w)
                v.Doubles = d;
                return v;
            }
            if (payload == 0) { v.Floats = new float[0]; return v; }
            {
                var r = new ByteReader(_d); r.Seek(payload);
                long count = (long)r.U64();
                if (count < 0 || count > _maxBytes / 4 / comps) throw new SplatFormatException("USD: an array is larger than the allowed size.");
                long total = count * comps;
                var f = new float[total];
                if (compressed && comps == 1 && (kind == 'i' || kind == 'u'))
                {
                    uint[] ints = Ints(ref r, count);
                    for (long i = 0; i < count; i++) f[i] = kind == 'i' ? (int)ints[i] : ints[i];
                }
                else if (compressed && comps == 1 && (kind == 'f' || kind == 'h' || kind == 'd'))
                {
                    int code = r.U8();
                    if (code == 'i')
                    {
                        uint[] ints = Ints(ref r, count);
                        for (long i = 0; i < count; i++) f[i] = (int)ints[i];
                    }
                    else if (code == 't')
                    {
                        long lutSize = r.U32();
                        int size = KindSize(kind);
                        r.Need(lutSize * size);
                        int lutAt = r.Pos; r.Skip(lutSize * size);
                        uint[] idx = Ints(ref r, count);
                        for (long i = 0; i < count; i++)
                        {
                            if (idx[i] >= lutSize) throw Bad("lookup index out of range");
                            f[i] = (float)Component(lutAt + (int)idx[i] * size, kind);
                        }
                    }
                    else throw Bad("unknown array compression");
                }
                else
                {
                    int size = KindSize(kind);
                    r.Need(total * size);
                    int at = r.Pos;
                    if (kind == 'f') { for (long i = 0; i < total; i++) f[i] = Bits.F32(_d, at + (int)i * 4); }
                    else if (kind == 'h') { for (long i = 0; i < total; i++) f[i] = Bits.HalfToSingle(Bits.U16(_d, at + (int)i * 2)); }
                    else for (long i = 0; i < total; i++) f[i] = (float)Component(at + (int)(i * size), kind);
                }
                v.Floats = f;
                return v;
            }
        }
    }
}
