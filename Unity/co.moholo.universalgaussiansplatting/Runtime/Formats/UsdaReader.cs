// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// Reader for the text form of USD (".usda"), limited to what a splat needs: stage metadata,
    /// the prim hierarchy and authored attribute values. Composition (references, payloads,
    /// variants) is not evaluated. Numeric arrays are scanned directly from the bytes.
    /// </summary>
    public sealed class UsdaReader
    {
        readonly byte[] _d; int _p; readonly int _end; readonly long _maxValues;
        readonly UsdScene _scene = new UsdScene();

        UsdaReader(byte[] d, long maxValues) { _d = d; _end = d.Length; _maxValues = maxValues; }

        public static bool LooksLikeUsda(byte[] d, int n) { return n >= 5 && d[0] == '#' && d[1] == 'u' && d[2] == 's' && d[3] == 'd' && d[4] == 'a'; }

        public static UsdScene Parse(byte[] data, SplatLoadOptions options)
        {
            if (!LooksLikeUsda(data, data.Length)) throw new SplatFormatException("USD: the file does not start with '#usda'.");
            var r = new UsdaReader(data, (long)options.MaxSplats * 64 + 4096);
            r.Run();
            return r._scene;
        }

        SplatFormatException Bad(string why)
        {
            int line = 1; for (int i = 0; i < _p && i < _end; i++) if (_d[i] == '\n') line++;
            return new SplatFormatException("USD: text file is malformed near line " + line + " (" + why + ").");
        }

        void Ws()
        {
            for (;;)
            {
                while (_p < _end && (_d[_p] <= 32 || _d[_p] == ';')) _p++;
                if (_p < _end && _d[_p] == '#') { while (_p < _end && _d[_p] != '\n') _p++; continue; }
                break;
            }
        }

        bool Peek(char c) { Ws(); return _p < _end && _d[_p] == c; }
        bool Take(char c) { if (Peek(c)) { _p++; return true; } return false; }
        void Expect(char c) { if (!Take(c)) throw Bad("expected '" + c + "'"); }

        static bool IsWord(byte b) { return b > 32 && b != '(' && b != ')' && b != '[' && b != ']' && b != '{' && b != '}' && b != '=' && b != ',' && b != '"' && b != '\'' && b != ';' && b != '<' && b != '@'; }

        string Word()
        {
            Ws(); int s = _p;
            while (_p < _end && IsWord(_d[_p])) _p++;
            return Encoding.UTF8.GetString(_d, s, _p - s);
        }

        string Str()
        {
            Ws();
            if (_p >= _end) throw Bad("unexpected end");
            byte q = _d[_p];
            if (q != '"' && q != '\'') throw Bad("expected a string");
            bool triple = _p + 2 < _end && _d[_p + 1] == q && _d[_p + 2] == q;
            _p += triple ? 3 : 1;
            var sb = new StringBuilder();
            for (;;)
            {
                if (_p >= _end) throw Bad("unterminated string");
                byte c = _d[_p];
                if (c == q && (!triple || (_p + 2 < _end && _d[_p + 1] == q && _d[_p + 2] == q))) { _p += triple ? 3 : 1; break; }
                if (c == '\\' && _p + 1 < _end) { sb.Append((char)_d[_p + 1]); _p += 2; continue; }
                sb.Append((char)c); _p++;
                if (sb.Length > 1 << 20) throw Bad("string too long");
            }
            return sb.ToString();
        }

        /// <summary>Skips one value of any shape.</summary>
        void SkipValue(int depth)
        {
            if (depth > 64) throw Bad("nesting too deep");
            Ws();
            if (_p >= _end) throw Bad("unexpected end");
            byte c = _d[_p];
            if (c == '"' || c == '\'') { Str(); return; }
            if (c == '(' || c == '[' || c == '{')
            {
                byte close = c == '(' ? (byte)')' : c == '[' ? (byte)']' : (byte)'}';
                _p++;
                for (;;)
                {
                    Ws();
                    if (_p >= _end) throw Bad("unbalanced brackets");
                    if (_d[_p] == close) { _p++; return; }
                    if (_d[_p] == ',' || _d[_p] == '=' || _d[_p] == ':') { _p++; continue; }
                    SkipValue(depth + 1);
                }
            }
            if (c == '<') { while (_p < _end && _d[_p] != '>') _p++; _p++; return; }
            if (c == '@') { _p++; while (_p < _end && _d[_p] != '@') _p++; _p++; return; }
            int s = _p; Word();
            if (_p == s) _p++; // an unexpected single character: step over it
        }

        void Run()
        {
            while (_p < _end && _d[_p] != '\n') _p++; // the "#usda 1.0" line
            if (Peek('(')) Metadata(null);
            for (;;)
            {
                Ws();
                if (_p >= _end) break;
                string w = Word();
                if (w == "def" || w == "over" || w == "class") Prim(-1, 0);
                else if (w.Length == 0) throw Bad("unexpected character");
                else SkipValue(0);
            }
        }

        /// <summary>Reads a "( ... )" metadata block; stage-level keys of interest are stored.</summary>
        void Metadata(UsdPrim prim)
        {
            Expect('(');
            for (;;)
            {
                Ws();
                if (_p >= _end) throw Bad("unterminated metadata");
                if (_d[_p] == ')') { _p++; return; }
                if (_d[_p] == '"' || _d[_p] == '\'') { Str(); continue; } // a bare documentation string
                string key = Word();
                if (key.Length == 0) { SkipValue(0); continue; }
                // "prepend apiSchemas = [...]" style list-op keywords
                if (key == "prepend" || key == "append" || key == "delete" || key == "add" || key == "reorder") key = Word();
                if (!Take('=')) continue;
                if (prim == null && key == "upAxis") { _scene.UpAxis = Str(); continue; }
                if (prim == null && key == "metersPerUnit") { double v; if (double.TryParse(Word(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) _scene.MetersPerUnit = v; continue; }
                SkipValue(0);
            }
        }

        void Prim(int parent, int depth)
        {
            if (depth > 256) throw Bad("prims nested too deep");
            Ws();
            var prim = new UsdPrim { Parent = parent };
            if (_p < _end && _d[_p] != '"') prim.TypeName = Word();
            prim.Name = Str();
            int index = _scene.Prims.Count; _scene.Prims.Add(prim);
            if (_scene.Prims.Count > 1000000) throw Bad("too many prims");
            if (Peek('(')) Metadata(prim);
            Expect('{');
            for (;;)
            {
                Ws();
                if (_p >= _end) throw Bad("unterminated prim");
                if (_d[_p] == '}') { _p++; return; }
                int start = _p;
                string w = Word();
                if (w == "def" || w == "over" || w == "class") { Prim(index, depth + 1); continue; }
                if (w == "variantSet") { Str(); Take('='); SkipValue(0); continue; }
                if (w == "rel") { Word(); if (Take('=')) SkipValue(0); if (Peek('(')) SkipValue(0); continue; }
                if (w.Length == 0) { SkipValue(0); continue; }
                // property: [custom] [uniform|varying|config] type name [= value] [(metadata)]
                while (w == "custom" || w == "uniform" || w == "varying" || w == "config" || w == "prepend" || w == "append" || w == "delete" || w == "add" || w == "reorder") w = Word();
                string type = w;
                if (Peek('[')) { _p++; Expect(']'); type += "[]"; }
                string name = Word();
                if (name.Length == 0) { _p = Math.Max(_p, start + 1); continue; }
                bool samples = false;
                if (name.EndsWith(".timeSamples")) { samples = true; name = name.Substring(0, name.Length - 12); }
                else if (name.EndsWith(".connect")) { if (Take('=')) SkipValue(0); continue; }
                if (Take('='))
                {
                    if (samples)
                    {
                        // { time: value, ... }: the first sample stands in for the animation
                        Expect('{'); Ws();
                        if (!Peek('}')) { Word(); Ws(); if (_p < _end && _d[_p] == ':') _p++; Value(prim, name, type); }
                        while (!Peek('}')) { if (_p >= _end) throw Bad("unterminated time samples"); SkipValue(0); if (_p < _end && (_d[_p] == ':' || _d[_p] == ',')) _p++; }
                        _p++;
                    }
                    else Value(prim, name, type);
                }
                if (Peek('(')) SkipValue(0);
            }
        }

        static int TupleOf(string type)
        {
            string t = type.EndsWith("[]") ? type.Substring(0, type.Length - 2) : type;
            if (t.StartsWith("matrix4")) return 16;
            if (t.StartsWith("matrix3")) return 9;
            if (t.StartsWith("matrix2")) return 4;
            if (t.StartsWith("quat")) return 4;
            if (t.Length > 1 && char.IsDigit(t[t.Length - 2])) return t[t.Length - 2] - '0'; // float3, half3, point3f, color3f ...
            if (t.Length > 0 && char.IsDigit(t[t.Length - 1])) return t[t.Length - 1] - '0'; // double3
            return 1;
        }

        static bool IsText(string type)
        {
            string t = type.EndsWith("[]") ? type.Substring(0, type.Length - 2) : type;
            return t == "token" || t == "string" || t == "asset";
        }

        void Value(UsdPrim prim, string name, string type)
        {
            Ws();
            var v = new UsdValue { TypeName = type, TupleSize = TupleOf(type) };
            bool array = type.EndsWith("[]");
            if (_p < _end && IsWord(_d[_p]) && !(_d[_p] == '-' || _d[_p] == '+' || _d[_p] == '.' || (_d[_p] >= '0' && _d[_p] <= '9')))
            {
                string w = Word(); // None, true, false, inf ...
                if (w == "true" || w == "false") v.Doubles = new[] { w == "true" ? 1.0 : 0.0 };
                else if (w == "None") return;
                else if (w == "inf" || w == "nan") v.Doubles = new[] { w == "inf" ? double.PositiveInfinity : double.NaN };
                prim.Attributes[name] = v; return;
            }
            if (IsText(type))
            {
                var list = new List<string>();
                if (array)
                {
                    Expect('[');
                    while (!Peek(']')) { if (_p >= _end) throw Bad("unterminated array"); if (Take(',')) continue; if (_d[_p] == '@') { SkipValue(0); continue; } list.Add(Str()); }
                    _p++;
                }
                else if (Peek('"') || Peek('\'')) list.Add(Str());
                else { SkipValue(0); return; }
                v.Strings = list.ToArray(); prim.Attributes[name] = v; return;
            }
            // numbers: scan every numeric token up to the end of the value, ignoring tuple punctuation
            bool quat = type.StartsWith("quat");
            if (array)
            {
                Expect('[');
                int est = Math.Max(16, Math.Min((_end - _p) / 4, 1 << 26));
                var buf = new float[Math.Min(est, 1 << 16)]; int n = 0;
                for (;;)
                {
                    while (_p < _end && (_d[_p] <= 32 || _d[_p] == ',' || _d[_p] == '(' || _d[_p] == ')')) _p++;
                    if (_p >= _end) throw Bad("unterminated array");
                    if (_d[_p] == ']') { _p++; break; }
                    double x = Number();
                    if (n == buf.Length)
                    {
                        if (n >= _maxValues) throw new SplatFormatException("USD: an array is larger than the allowed size.");
                        Array.Resize(ref buf, (int)Math.Min(Math.Max((long)n * 2, 16), int.MaxValue - 64));
                    }
                    buf[n++] = (float)x;
                }
                Array.Resize(ref buf, n);
                if (quat) for (int i = 0; i + 3 < n; i += 4) { float w = buf[i]; buf[i] = buf[i + 1]; buf[i + 1] = buf[i + 2]; buf[i + 2] = buf[i + 3]; buf[i + 3] = w; } // text is (w, x, y, z)
                v.Floats = buf;
            }
            else
            {
                var vals = new List<double>(16); int depth = 0;
                for (;;)
                {
                    while (_p < _end && (_d[_p] == ' ' || _d[_p] == '\t' || _d[_p] == ',')) _p++;
                    if (_p >= _end) break;
                    if (_d[_p] == '(') { depth++; _p++; continue; }
                    if (_d[_p] == ')') { if (depth == 0) break; depth--; _p++; if (depth == 0) break; continue; }
                    if (_d[_p] <= 32) { if (depth == 0) break; _p++; continue; }
                    vals.Add(Number());
                    if (depth == 0) break;
                    if (vals.Count > 64) throw Bad("tuple too long");
                }
                if (quat && vals.Count == 4) { double w = vals[0]; vals.RemoveAt(0); vals.Add(w); }
                v.Doubles = vals.ToArray();
            }
            prim.Attributes[name] = v;
        }

        /// <summary>Parses a number at the cursor without allocating for the common cases.</summary>
        double Number()
        {
            int s = _p; bool neg = false;
            if (_p < _end && (_d[_p] == '-' || _d[_p] == '+')) { neg = _d[_p] == '-'; _p++; }
            if (_p < _end && (_d[_p] == 'i' || _d[_p] == 'n'))
            {
                string w = Word();
                if (w == "inf") return neg ? double.NegativeInfinity : double.PositiveInfinity;
                if (w == "nan") return double.NaN;
                throw Bad("'" + w + "' is not a number");
            }
            long mant = 0; int digits = 0, exp10 = 0; bool any = false;
            while (_p < _end && _d[_p] >= '0' && _d[_p] <= '9') { if (digits < 18) { mant = mant * 10 + (_d[_p] - '0'); digits++; } else exp10++; _p++; any = true; }
            if (_p < _end && _d[_p] == '.')
            {
                _p++;
                while (_p < _end && _d[_p] >= '0' && _d[_p] <= '9') { if (digits < 18) { mant = mant * 10 + (_d[_p] - '0'); digits++; exp10--; } _p++; any = true; }
            }
            if (!any) throw Bad("expected a number");
            if (_p < _end && (_d[_p] == 'e' || _d[_p] == 'E'))
            {
                _p++; bool eneg = false; int e = 0;
                if (_p < _end && (_d[_p] == '-' || _d[_p] == '+')) { eneg = _d[_p] == '-'; _p++; }
                while (_p < _end && _d[_p] >= '0' && _d[_p] <= '9') { if (e < 10000) e = e * 10 + (_d[_p] - '0'); _p++; }
                exp10 += eneg ? -e : e;
            }
            double v;
            if (exp10 == 0) v = mant;
            else if (exp10 > 0 && exp10 <= 22) v = mant * Pow10[exp10];
            else if (exp10 < 0 && exp10 >= -22) v = mant / Pow10[-exp10];
            else if (!double.TryParse(Encoding.ASCII.GetString(_d, s, _p - s), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) throw Bad("bad number");
            else return v;
            return neg ? -v : v;
        }

        static readonly double[] Pow10 = { 1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22 };
    }
}
