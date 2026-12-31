using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AutomaAt
{
    /// <summary>小さなJSON読み書き。オブジェクト=JObj、配列=List&lt;object&gt;、数=double</summary>
    public sealed class JObj : Dictionary<string, object>
    {
        public string Str(string k) { object v; return TryGetValue(k, out v) && v is string ? (string)v : ""; }
        public int Int(string k) { object v; return TryGetValue(k, out v) && v is double ? (int)Math.Round((double)v) : 0; }
        public bool Bool(string k) { object v; return TryGetValue(k, out v) && v is bool && (bool)v; }
        public JObj Obj(string k) { object v; return TryGetValue(k, out v) ? v as JObj : null; }
        public List<object> List(string k) { object v; return (TryGetValue(k, out v) ? v as List<object> : null) ?? new List<object>(); }
        public JObj Set(string k, object v) { this[k] = v is int ? (double)(int)v : v; return this; }
    }

    public static class Json
    {
        public static object Parse(string s) { int i = 0; object v = Value(s, ref i); Skip(s, ref i); if (i < s.Length) throw new FormatException("JSONの後ろに余分な文字があります"); return v; }
        static void Skip(string s, ref int i) { while (i < s.Length && (s[i] <= ' ' || s[i] == '\ufeff')) i++; }
        static FormatException Bad(int i) { return new FormatException("JSONの書き方が正しくありません（" + i + "文字目）"); }

        static object Value(string s, ref int i)
        {
            Skip(s, ref i); if (i >= s.Length) throw Bad(i);
            char c = s[i];
            if (c == '"') return Text(s, ref i);
            if (c == '{')
            {
                JObj o = new JObj(); i++; Skip(s, ref i); if (i < s.Length && s[i] == '}') { i++; return o; }
                while (true)
                {
                    Skip(s, ref i); if (i >= s.Length || s[i] != '"') throw Bad(i); string k = Text(s, ref i); Skip(s, ref i); if (i >= s.Length || s[i++] != ':') throw Bad(i);
                    o[k] = Value(s, ref i); Skip(s, ref i); if (i >= s.Length) throw Bad(i); if (s[i] == ',') { i++; continue; } if (s[i] == '}') { i++; return o; } throw Bad(i);
                }
            }
            if (c == '[')
            {
                List<object> l = new List<object>(); i++; Skip(s, ref i); if (i < s.Length && s[i] == ']') { i++; return l; }
                while (true) { l.Add(Value(s, ref i)); Skip(s, ref i); if (i >= s.Length) throw Bad(i); if (s[i] == ',') { i++; continue; } if (s[i] == ']') { i++; return l; } throw Bad(i); }
            }
            foreach (string w in new string[] { "true", "false", "null" }) if (string.CompareOrdinal(s, i, w, 0, w.Length) == 0) { i += w.Length; return w == "null" ? null : (object)(w == "true"); }
            int st = i; while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            double d; if (i == st || !double.TryParse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) throw Bad(st);
            return d;
        }
        static string Text(string s, ref int i)
        {
            StringBuilder b = new StringBuilder(); i++;
            while (true)
            {
                if (i >= s.Length) throw Bad(i); char c = s[i++];
                if (c == '"') return b.ToString();
                if (c != '\\') { b.Append(c); continue; }
                if (i >= s.Length) throw Bad(i); c = s[i++];
                if (c == 'u') { int u; if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out u)) throw Bad(i); b.Append((char)u); i += 4; }
                else b.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c == 'b' ? '\b' : c == 'f' ? '\f' : c);
            }
        }

        /// <summary>indent が負なら1行、0以上なら人が読める形</summary>
        public static string Write(object v, int indent) { StringBuilder b = new StringBuilder(); Put(b, v, indent); return b.ToString(); }
        static void Put(StringBuilder b, object v, int ind)
        {
            JObj o = v as JObj; List<object> l = v as List<object>; string s = v as string;
            if (v == null) b.Append("null");
            else if (s != null) Quote(b, s);
            else if (v is bool) b.Append((bool)v ? "true" : "false");
            else if (o != null)
            {
                b.Append('{'); bool first = true;
                foreach (KeyValuePair<string, object> k in o) { if (!first) b.Append(','); first = false; Line(b, ind < 0 ? -1 : ind + 1); Quote(b, k.Key); b.Append(ind < 0 ? ":" : ": "); Put(b, k.Value, ind < 0 ? -1 : ind + 1); }
                if (!first) Line(b, ind); b.Append('}');
            }
            else if (l != null)
            {
                b.Append('['); for (int i = 0; i < l.Count; i++) { if (i > 0) b.Append(','); Line(b, ind < 0 ? -1 : ind + 1); Put(b, l[i], ind < 0 ? -1 : ind + 1); }
                if (l.Count > 0) Line(b, ind); b.Append(']');
            }
            else b.Append(Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture));
        }
        static void Line(StringBuilder b, int ind) { if (ind >= 0) b.Append('\n').Append(' ', ind * 2); }
        static void Quote(StringBuilder b, string s)
        {
            b.Append('"');
            foreach (char c in s) { if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c == '\n') b.Append("\\n"); else if (c < ' ' || c == '\u2028' || c == '\u2029') b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); }
            b.Append('"');
        }
    }
}
