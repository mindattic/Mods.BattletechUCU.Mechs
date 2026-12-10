using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>
    /// A small JSON reader and writer for game data (no Newtonsoft: the mods must not reference it). The reader is as
    /// lenient as the game's own: trailing commas, // and /* */ comments, and a byte order mark are fine.
    /// Objects are Dictionary&lt;string, object&gt; (keys case-sensitive, insertion order kept), arrays List&lt;object&gt;,
    /// numbers double, then string, bool and null.
    /// </summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            var p = new Reader(text ?? "");
            p.Skip();
            object v = p.Value();
            p.Skip();
            if (!p.End) throw p.Error("text after the value");
            return v;
        }

        /// <summary>Parse, or null when the text isn't JSON (the error goes to <paramref name="error"/>).</summary>
        public static object TryParse(string text, out string error)
        {
            try { error = null; return Parse(text); }
            catch (FormatException e) { error = e.Message; return null; }
        }

        sealed class Reader
        {
            readonly string s;
            int i;
            public Reader(string text) { s = text; if (s.Length > 0 && s[0] == '﻿') i = 1; }
            public bool End => i >= s.Length;

            public FormatException Error(string what)
            {
                int line = 1, col = 1;
                for (int k = 0; k < i && k < s.Length; k++) { if (s[k] == '\n') { line++; col = 1; } else col++; }
                return new FormatException("JSON: " + what + " at line " + line + ", column " + col);
            }

            public void Skip()
            {
                while (i < s.Length)
                {
                    char c = s[i];
                    if (char.IsWhiteSpace(c)) { i++; continue; }
                    if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
                    if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
                    {
                        int end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        i = end < 0 ? s.Length : end + 2;
                        continue;
                    }
                    break;
                }
            }

            public object Value()
            {
                if (End) throw Error("unexpected end");
                char c = s[i];
                if (c == '{') return Obj();
                if (c == '[') return Arr();
                if (c == '"' || c == '\'') return Str();
                if (c == '-' || c == '+' || c == '.' || char.IsDigit(c)) return Num();
                if (Word("true")) return true;
                if (Word("false")) return false;
                if (Word("null")) return null;
                if (Word("NaN")) return double.NaN;
                throw Error("unexpected '" + c + "'");
            }

            bool Word(string w)
            {
                if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) return false;
                i += w.Length;
                return true;
            }

            Dictionary<string, object> Obj()
            {
                var d = new Dictionary<string, object>();
                i++;
                while (true)
                {
                    Skip();
                    if (End) throw Error("unclosed object");
                    if (s[i] == '}') { i++; return d; }
                    if (s[i] == ',') { i++; continue; }
                    string key = s[i] == '"' || s[i] == '\'' ? Str() : Bare();
                    Skip();
                    if (End || s[i] != ':') throw Error("':' expected after \"" + key + "\"");
                    i++;
                    Skip();
                    d[key] = Value();
                }
            }

            string Bare()
            {
                int start = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '$')) i++;
                if (i == start) throw Error("a key expected");
                return s.Substring(start, i - start);
            }

            List<object> Arr()
            {
                var a = new List<object>();
                i++;
                while (true)
                {
                    Skip();
                    if (End) throw Error("unclosed array");
                    if (s[i] == ']') { i++; return a; }
                    if (s[i] == ',') { i++; continue; }
                    a.Add(Value());
                }
            }

            string Str()
            {
                char q = s[i++];
                var sb = new StringBuilder();
                while (true)
                {
                    if (End) throw Error("unclosed string");
                    char c = s[i++];
                    if (c == q) return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (End) throw Error("unclosed string");
                    char e = s[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw Error("bad \\u escape");
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            i += 4;
                            break;
                        default: sb.Append(e); break;
                    }
                }
            }

            object Num()
            {
                int start = i;
                if (s[i] == '-' || s[i] == '+') i++;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == 'e' || s[i] == 'E' || ((s[i] == '-' || s[i] == '+') && (s[i - 1] == 'e' || s[i - 1] == 'E')))) i++;
                string t = s.Substring(start, i - start);
                if (t.StartsWith("+")) t = t.Substring(1);
                if (t.EndsWith(".")) t += "0";
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) throw Error("bad number " + t);
                return v;
            }
        }

        /// <summary>Indented JSON, numbers in invariant culture, whole numbers without a decimal point.</summary>
        public static string Write(object value)
        {
            var sb = new StringBuilder();
            Emit(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        static void Emit(StringBuilder sb, object v, int depth)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case string str: Quote(sb, str); return;
                case double d: sb.Append(Number(d)); return;
                case float f: sb.Append(Number(f)); return;
                case int n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); return;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
                case IDictionary<string, object> d:
                    if (d.Count == 0) { sb.Append("{}"); return; }
                    sb.Append("{\n");
                    int k = 0;
                    foreach (var kv in d)
                    {
                        Indent(sb, depth + 1);
                        Quote(sb, kv.Key);
                        sb.Append(": ");
                        Emit(sb, kv.Value, depth + 1);
                        if (++k < d.Count) sb.Append(',');
                        sb.Append('\n');
                    }
                    Indent(sb, depth);
                    sb.Append('}');
                    return;
                case System.Collections.IEnumerable list:
                    var items = new List<object>();
                    foreach (var x in list) items.Add(x);
                    if (items.Count == 0) { sb.Append("[]"); return; }
                    bool flat = items.TrueForAll(x => !(x is IDictionary<string, object>) && !(x is List<object>));
                    if (flat)
                    {
                        sb.Append('[');
                        for (int j = 0; j < items.Count; j++) { if (j > 0) sb.Append(", "); Emit(sb, items[j], depth + 1); }
                        sb.Append(']');
                        return;
                    }
                    sb.Append("[\n");
                    for (int j = 0; j < items.Count; j++)
                    {
                        Indent(sb, depth + 1);
                        Emit(sb, items[j], depth + 1);
                        if (j + 1 < items.Count) sb.Append(',');
                        sb.Append('\n');
                    }
                    Indent(sb, depth);
                    sb.Append(']');
                    return;
                default: Quote(sb, Convert.ToString(v, CultureInfo.InvariantCulture)); return;
            }
        }

        static string Number(double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return "0";
            if (Math.Abs(d - Math.Round(d)) < 1e-9 && Math.Abs(d) < 1e15) return ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture);
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        static void Indent(StringBuilder sb, int depth) => sb.Append(' ', depth * 2);

        static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ---- reading helpers: a missing or wrong-typed field is null / the default, never an exception ----

        public static Dictionary<string, object> Obj(object o, string key) => (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;
        public static List<object> Arr(object o, string key) => (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(key, out var v) ? v as List<object> : null;
        public static string Str(object o, string key) => (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(key, out var v) ? v as string : null;

        public static double Num(object o, string key, double fallback = 0)
        {
            if (!(o is Dictionary<string, object> d) || !d.TryGetValue(key, out var v)) return fallback;
            if (v is double x) return x;
            if (v is string t && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double y)) return y;
            return fallback;
        }

        public static bool Bool(object o, string key, bool fallback = false)
        {
            if (!(o is Dictionary<string, object> d) || !d.TryGetValue(key, out var v)) return fallback;
            if (v is bool b) return b;
            if (v is string t) return string.Equals(t, "true", StringComparison.OrdinalIgnoreCase);
            return fallback;
        }

        /// <summary>The strings of a tag set ({"items": [...]}) or a plain string array.</summary>
        public static List<string> Tags(object o, string key)
        {
            var r = new List<string>();
            if (!(o is Dictionary<string, object> d) || !d.TryGetValue(key, out var v)) return r;
            var items = v is Dictionary<string, object> set ? Arr(set, "items") : v as List<object>;
            if (items != null) foreach (var x in items) if (x is string s && s.Length > 0) r.Add(s);
            return r;
        }

        /// <summary>A deep copy (objects and arrays), so a template can be changed without touching the original.</summary>
        public static object Clone(object v)
        {
            if (v is Dictionary<string, object> d)
            {
                var c = new Dictionary<string, object>();
                foreach (var kv in d) c[kv.Key] = Clone(kv.Value);
                return c;
            }
            if (v is List<object> a)
            {
                var c = new List<object>(a.Count);
                foreach (var x in a) c.Add(Clone(x));
                return c;
            }
            return v;
        }
    }
}
