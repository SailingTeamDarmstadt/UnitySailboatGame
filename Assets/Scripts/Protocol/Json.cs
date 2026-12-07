using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SailSim.Protocol
{
    /// <summary>
    /// Minimal JSON for the simulator protocol (JsonUtility cannot read objects with unknown keys or
    /// write dictionaries). Parse gives Dictionary&lt;string, object&gt;, List&lt;object&gt;, string,
    /// long (integer literals), double, bool or null.
    /// </summary>
    public static class Json
    {
        public class ParseError : Exception
        {
            public ParseError(string message) : base(message) { }
        }

        public static object Parse(string text)
        {
            var p = new Parser(text);
            p.SkipWs();
            object v = p.Value(0);
            p.SkipWs();
            if (!p.AtEnd) throw new ParseError("unexpected text after the JSON value at " + p.Pos);
            return v;
        }

        sealed class Parser
        {
            readonly string _s;
            int _i;
            const int MaxDepth = 64;

            public Parser(string s) { _s = s ?? ""; }
            public bool AtEnd { get { return _i >= _s.Length; } }
            public int Pos { get { return _i; } }

            public void SkipWs()
            {
                while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\n' || _s[_i] == '\r')) _i++;
            }

            char Peek()
            {
                if (_i >= _s.Length) throw new ParseError("unexpected end of JSON");
                return _s[_i];
            }

            public object Value(int depth)
            {
                if (depth > MaxDepth) throw new ParseError("JSON nested too deeply");
                SkipWs();
                char c = Peek();
                if (c == '{') return Obj(depth);
                if (c == '[') return Arr(depth);
                if (c == '"') return Str();
                if (c == 't') { Lit("true"); return true; }
                if (c == 'f') { Lit("false"); return false; }
                if (c == 'n') { Lit("null"); return null; }
                if (c == '-' || (c >= '0' && c <= '9')) return Num();
                throw new ParseError("unexpected character '" + c + "' at " + _i);
            }

            void Lit(string word)
            {
                if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw new ParseError("bad literal at " + _i);
                _i += word.Length;
            }

            Dictionary<string, object> Obj(int depth)
            {
                var d = new Dictionary<string, object>();
                _i++;
                SkipWs();
                if (Peek() == '}') { _i++; return d; }
                while (true)
                {
                    SkipWs();
                    if (Peek() != '"') throw new ParseError("expected a key at " + _i);
                    string k = Str();
                    SkipWs();
                    if (Peek() != ':') throw new ParseError("expected ':' at " + _i);
                    _i++;
                    d[k] = Value(depth + 1);
                    SkipWs();
                    char c = Peek();
                    _i++;
                    if (c == ',') continue;
                    if (c == '}') return d;
                    throw new ParseError("expected ',' or '}' at " + (_i - 1));
                }
            }

            List<object> Arr(int depth)
            {
                var l = new List<object>();
                _i++;
                SkipWs();
                if (Peek() == ']') { _i++; return l; }
                while (true)
                {
                    l.Add(Value(depth + 1));
                    SkipWs();
                    char c = Peek();
                    _i++;
                    if (c == ',') continue;
                    if (c == ']') return l;
                    throw new ParseError("expected ',' or ']' at " + (_i - 1));
                }
            }

            string Str()
            {
                _i++;
                var sb = new StringBuilder();
                while (true)
                {
                    char c = Peek();
                    _i++;
                    if (c == '"') return sb.ToString();
                    if (c < 0x20) throw new ParseError("control character in string at " + (_i - 1));
                    if (c != '\\') { sb.Append(c); continue; }
                    char e = Peek();
                    _i++;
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
                            if (_i + 4 > _s.Length) throw new ParseError("bad \\u escape");
                            sb.Append((char)int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            _i += 4;
                            break;
                        default: throw new ParseError("bad escape at " + (_i - 1));
                    }
                }
            }

            object Num()
            {
                int start = _i;
                bool isInt = true;
                if (_s[_i] == '-') _i++;
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    if (c >= '0' && c <= '9') { _i++; continue; }
                    if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') { isInt = false; _i++; continue; }
                    break;
                }
                string t = _s.Substring(start, _i - start);
                if (isInt)
                {
                    long l;
                    if (long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return l;
                }
                double d;
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    throw new ParseError("bad number '" + t + "'");
                return d;
            }
        }

        // ------------------------------------------------------------------ writing

        public static string Serialize(object v)
        {
            var sb = new StringBuilder(256);
            Write(sb, v);
            return sb.ToString();
        }

        public static void Write(StringBuilder sb, object v)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { WriteString(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is float) { WriteFloat(sb, (float)v); return; }
            if (v is double) { WriteDouble(sb, (double)v); return; }
            if (v is int) { sb.Append(((int)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is long) { sb.Append(((long)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is JsonObject) { ((JsonObject)v).WriteTo(sb); return; }
            var dict = v as IDictionary<string, object>;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (var kv in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, kv.Key);
                    sb.Append(':');
                    Write(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }
            var list = v as System.Collections.IList;
            if (list != null)
            {
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    Write(sb, list[i]);
                }
                sb.Append(']');
                return;
            }
            throw new ArgumentException("cannot write " + v.GetType().Name + " as JSON");
        }

        /// <summary>Shortest text that reads back as the same float; NaN and infinities become null.</summary>
        public static void WriteFloat(StringBuilder sb, float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) { sb.Append("null"); return; }
            if (f == 0f) f = 0f;   // no "-0"
            sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
        }

        public static void WriteDouble(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
            if (d == 0.0) d = 0.0;
            sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        public static void WriteString(StringBuilder sb, string s)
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
    }

    /// <summary>An ordered JSON object for replies (keys in insertion order, as the spec shows them).</summary>
    public class JsonObject
    {
        readonly List<KeyValuePair<string, object>> _items = new List<KeyValuePair<string, object>>();

        public JsonObject Add(string key, object value)
        {
            _items.Add(new KeyValuePair<string, object>(key, value));
            return this;
        }

        public void WriteTo(StringBuilder sb)
        {
            sb.Append('{');
            for (int i = 0; i < _items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                Json.WriteString(sb, _items[i].Key);
                sb.Append(':');
                Json.Write(sb, _items[i].Value);
            }
            sb.Append('}');
        }

        public override string ToString()
        {
            var sb = new StringBuilder(256);
            WriteTo(sb);
            return sb.ToString();
        }
    }
}
