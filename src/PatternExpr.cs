using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AutomaAt
{
    /// <summary>
    /// コード中の "x.png" と、それを包む Pattern(...).similar(...).targetOffset(...) を読み書きする。
    /// 画面での編集結果は必ずここを通して「文字」に戻す（コードが常に正本）。
    /// </summary>
    internal sealed class PatternExpr
    {
        public int Start, End;          // 置き換える範囲
        public string Name; public char Quote = '"';
        public bool Wrapped;            // 元から Pattern(...) で包まれていたか
        public double? Similar; public int Dx, Dy;
        public string Problem;          // 数値で書かれていない等、画面から編集できない理由

        static readonly Regex Literal = new Regex("\\G([\"'])([^\"'\\\\/:*?<>|\\r\\n]+\\.png)\\1", RegexOptions.IgnoreCase);
        static readonly Regex Before = new Regex(@"(?<![\w.])Pattern\([ \t]*$");
        static readonly Regex Close = new Regex(@"\G[ \t]*\)");
        static readonly Regex Chain = new Regex(@"\G[ \t]*\.[ \t]*(similar|targetOffset|exact)[ \t]*\(([^()\r\n]*)(\)?)");

        public static PatternExpr Parse(string text, int literalStart)
        {
            Match m = Literal.Match(text, literalStart);
            if (!m.Success) return null;
            PatternExpr p = new PatternExpr();
            p.Start = literalStart; p.End = m.Index + m.Length; p.Quote = m.Groups[1].Value[0]; p.Name = m.Groups[2].Value;
            int ls = literalStart == 0 ? 0 : text.LastIndexOf('\n', literalStart - 1) + 1;
            Match b = Before.Match(text.Substring(ls, literalStart - ls)), c = Close.Match(text, p.End);
            if (!b.Success || !c.Success) return p;
            p.Wrapped = true; p.Start = ls + b.Index; p.End = c.Index + c.Length;
            while (true)
            {
                Match k = Chain.Match(text, p.End);
                if (!k.Success) return p;
                string f = k.Groups[1].Value; string[] a = k.Groups[2].Value.Split(',');
                double s; int x = 0, y = 0;
                bool ok = k.Groups[3].Length > 0;
                if (ok && f == "exact") { ok = a.Length == 1 && a[0].Trim().Length == 0; if (ok) p.Similar = 0.99; }
                else if (ok && f == "similar") { ok = a.Length == 1 && double.TryParse(a[0], NumberStyles.Float, CultureInfo.InvariantCulture, out s) && Set(p, s); }
                else if (ok)
                {
                    ok = a.Length == 2 && int.TryParse(a[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) && int.TryParse(a[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y);
                    if (ok) { p.Dx = x; p.Dy = y; }
                }
                if (!ok) { p.Problem = "." + f + "( ) の中が数値ではないため、画面からは編集できません。コードを直接直してください。"; return p; }
                p.End = k.Index + k.Length;
            }
        }
        static bool Set(PatternExpr p, double s) { p.Similar = s; return s > 0 && s <= 1; }

        public string Build()
        {
            string lit = Quote + Name + Quote;
            if (!Wrapped && Similar == null && Dx == 0 && Dy == 0) return lit;
            string s = "Pattern(" + lit + ")";
            if (Similar != null) s += ".similar(" + Similar.Value.ToString("0.0##", CultureInfo.InvariantCulture) + ")";
            if (Dx != 0 || Dy != 0) s += string.Format(CultureInfo.InvariantCulture, ".targetOffset({0}, {1})", Dx, Dy);
            return s;
        }
    }
}
