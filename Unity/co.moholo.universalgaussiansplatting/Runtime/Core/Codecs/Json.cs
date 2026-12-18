// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Moholo.UniversalGaussianSplatting.Codecs
{
    /// <summary>
    /// A parsed JSON value. Accessors never throw on a missing key or a type mismatch: they return
    /// JsonValue.Null / a default, so loaders can probe optional fields and validate what they need.
    /// </summary>
    public sealed class JsonValue
    {
        public enum Kind { Null, Bool, Number, String, Array, Object }
        public static readonly JsonValue Null = new JsonValue { Type = Kind.Null };

        public Kind Type;
        public double Number;
        public string String;
        public bool Bool;
        public List<JsonValue> Items;
        public Dictionary<string, JsonValue> Members;

        public bool IsNull { get { return Type == Kind.Null; } }
        public bool IsNumber { get { return Type == Kind.Number; } }
        public bool IsString { get { return Type == Kind.String; } }
        public bool IsArray { get { return Type == Kind.Array; } }
        public bool IsObject { get { return Type == Kind.Object; } }
        public int Count { get { return Type == Kind.Array ? Items.Count : Type == Kind.Object ? Members.Count : 0; } }

        public JsonValue this[string key]
        {
            get { JsonValue v; return Type == Kind.Object && Members.TryGetValue(key, out v) ? v : Null; }
        }

        public JsonValue this[int index]
        {
            get { return Type == Kind.Array && index >= 0 && index < Items.Count ? Items[index] : Null; }
        }

        public bool Has(string key) { return Type == Kind.Object && Members.ContainsKey(key); }
        public double AsDouble(double fallback = 0) { return Type == Kind.Number ? Number : fallback; }
        public float AsFloat(float fallback = 0) { return Type == Kind.Number ? (float)Number : fallback; }
        public string AsString(string fallback = null) { return Type == Kind.String ? String : fallback; }
        public bool AsBool(bool fallback = false) { return Type == Kind.Bool ? Bool : fallback; }

        /// <summary>Integer value, or <paramref name="fallback"/> when absent, fractional or out of the int range.</summary>
        public int AsInt(int fallback = 0)
        {
            if (Type != Kind.Number || double.IsNaN(Number) || Number < int.MinValue || Number > int.MaxValue) return fallback;
            return (int)Number;
        }

        public long AsLong(long fallback = 0)
        {
            if (Type != Kind.Number || double.IsNaN(Number) || Number < -9.0e18 || Number > 9.0e18) return fallback;
            return (long)Number;
        }

        /// <summary>The array as floats, or null when this is not an array of numbers.</summary>
        public float[] AsFloatArray()
        {
            if (Type != Kind.Array) return null;
            var r = new float[Items.Count];
            for (int i = 0; i < r.Length; i++) { if (Items[i].Type != Kind.Number) return null; r[i] = (float)Items[i].Number; }
            return r;
        }
    }

    /// <summary>Strict, bounded JSON parser (RFC 8259). Errors are SplatFormatException.</summary>
    public static class Json
    {
        const int MaxDepth = 64;

        public static JsonValue Parse(byte[] data, int offset, int length, string what)
        {
            if (data == null || offset < 0 || length < 0 || (long)offset + length > data.Length) throw new SplatFormatException(what + ": no JSON data.");
            if (length >= 3 && data[offset] == 0xEF && data[offset + 1] == 0xBB && data[offset + 2] == 0xBF) { offset += 3; length -= 3; }
            string text;
            try { text = new UTF8Encoding(false, false).GetString(data, offset, length); }
            catch (Exception) { throw new SplatFormatException(what + ": not valid UTF-8."); }
            return Parse(text, what);
        }

        public static JsonValue Parse(string text, string what)
        {
            int pos = 0;
            JsonValue v = Value(text, ref pos, 0, what);
            Ws(text, ref pos);
            if (pos != text.Length) throw Bad(what, pos, "unexpected text after the document");
            return v;
        }

        static SplatFormatException Bad(string what, int pos, string why)
        {
            return new SplatFormatException(what + ": invalid JSON at character " + pos + " (" + why + ").");
        }

        static void Ws(string s, ref int pos)
        {
            while (pos < s.Length) { char c = s[pos]; if (c == ' ' || c == '\t' || c == '\n' || c == '\r') pos++; else break; }
        }

        static JsonValue Value(string s, ref int pos, int depth, string what)
        {
            if (depth > MaxDepth) throw Bad(what, pos, "nesting too deep");
            Ws(s, ref pos);
            if (pos >= s.Length) throw Bad(what, pos, "unexpected end");
            char c = s[pos];
            if (c == '{')
            {
                pos++;
                var v = new JsonValue { Type = JsonValue.Kind.Object, Members = new Dictionary<string, JsonValue>(StringComparer.Ordinal) };
                Ws(s, ref pos);
                if (pos < s.Length && s[pos] == '}') { pos++; return v; }
                for (;;)
                {
                    Ws(s, ref pos);
                    if (pos >= s.Length || s[pos] != '"') throw Bad(what, pos, "expected a member name");
                    string key = Str(s, ref pos, what);
                    Ws(s, ref pos);
                    if (pos >= s.Length || s[pos] != ':') throw Bad(what, pos, "expected ':'");
                    pos++;
                    v.Members[key] = Value(s, ref pos, depth + 1, what);
                    Ws(s, ref pos);
                    if (pos < s.Length && s[pos] == ',') { pos++; continue; }
                    if (pos < s.Length && s[pos] == '}') { pos++; return v; }
                    throw Bad(what, pos, "expected ',' or '}'");
                }
            }
            if (c == '[')
            {
                pos++;
                var v = new JsonValue { Type = JsonValue.Kind.Array, Items = new List<JsonValue>() };
                Ws(s, ref pos);
                if (pos < s.Length && s[pos] == ']') { pos++; return v; }
                for (;;)
                {
                    v.Items.Add(Value(s, ref pos, depth + 1, what));
                    Ws(s, ref pos);
                    if (pos < s.Length && s[pos] == ',') { pos++; continue; }
                    if (pos < s.Length && s[pos] == ']') { pos++; return v; }
                    throw Bad(what, pos, "expected ',' or ']'");
                }
            }
            if (c == '"') return new JsonValue { Type = JsonValue.Kind.String, String = Str(s, ref pos, what) };
            if (Lit(s, pos, "true")) { pos += 4; return new JsonValue { Type = JsonValue.Kind.Bool, Bool = true }; }
            if (Lit(s, pos, "false")) { pos += 5; return new JsonValue { Type = JsonValue.Kind.Bool, Bool = false }; }
            if (Lit(s, pos, "null")) { pos += 4; return JsonValue.Null; }
            // some writers emit bare NaN / Infinity for empty statistics; accept them as numbers
            if (Lit(s, pos, "NaN")) { pos += 3; return new JsonValue { Type = JsonValue.Kind.Number, Number = double.NaN }; }
            if (Lit(s, pos, "Infinity")) { pos += 8; return new JsonValue { Type = JsonValue.Kind.Number, Number = double.PositiveInfinity }; }
            if (Lit(s, pos, "-Infinity")) { pos += 9; return new JsonValue { Type = JsonValue.Kind.Number, Number = double.NegativeInfinity }; }
            int start = pos;
            while (pos < s.Length) { char d = s[pos]; if ((d >= '0' && d <= '9') || d == '-' || d == '+' || d == '.' || d == 'e' || d == 'E') pos++; else break; }
            double num;
            if (pos == start || pos - start > 400 || !double.TryParse(s.Substring(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out num))
                throw Bad(what, start, "unexpected character");
            return new JsonValue { Type = JsonValue.Kind.Number, Number = num };
        }

        static bool Lit(string s, int pos, string lit) { return string.CompareOrdinal(s, pos, lit, 0, lit.Length) == 0; }

        static string Str(string s, ref int pos, string what)
        {
            pos++; // opening quote
            StringBuilder sb = null; int runStart = pos;
            for (;;)
            {
                if (pos >= s.Length) throw Bad(what, pos, "unterminated string");
                char c = s[pos];
                if (c == '"')
                {
                    string r = sb == null ? s.Substring(runStart, pos - runStart) : sb.Append(s, runStart, pos - runStart).ToString();
                    pos++; return r;
                }
                if (c == '\\')
                {
                    if (sb == null) sb = new StringBuilder();
                    sb.Append(s, runStart, pos - runStart);
                    pos++;
                    if (pos >= s.Length) throw Bad(what, pos, "unterminated escape");
                    char e = s[pos++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            {
                                if (pos + 4 > s.Length) throw Bad(what, pos, "bad \\u escape");
                                int code;
                                if (!int.TryParse(s.Substring(pos, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)) throw Bad(what, pos, "bad \\u escape");
                                sb.Append((char)code); pos += 4; break;
                            }
                        default: throw Bad(what, pos, "unknown escape");
                    }
                    runStart = pos;
                    continue;
                }
                if (c < 0x20) throw Bad(what, pos, "control character in string");
                pos++;
            }
        }
    }
}
