using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace AutomaAt
{
    internal enum FlowKind { Step, If, Loop, Try, Box, End }

    /// <summary>フローの1つの箱。もとのコードの何行目から何行目かを覚えている（0始まり）</summary>
    internal sealed class FlowNode
    {
        public FlowKind Kind; public int Top, Line, Last, Indent, No; public string Title = "", Note = "", Icon = "code", Group = "データ"; public bool Raw, Bad;
        public readonly List<string> Images = new List<string>(); public FlowSeq Body, Other; public string OtherName; // Other: いいえ／エラーのとき
    }
    internal sealed class FlowSeq { public readonly List<FlowNode> Items = new List<FlowNode>(); public int Indent, Line, Pass = -1, Tail = -1; /* Tail: 別に描く「手順」も含めた最後の行 */ public bool Inline; }

    /// <summary>コードを、業務の言葉のフローに読み替える。書き換えはしない。読めない行は、そのままの文で出す</summary>
    internal sealed class Flow
    {
        sealed class L { public int Top, Start, End, Indent; public string Text, Note = ""; public bool Inline; }
        readonly List<L> ls = new List<L>(); readonly HashSet<string> defs = new HashSet<string>(); int at, no;
        public readonly FlowSeq Main; public readonly List<FlowNode> Subs = new List<FlowNode>(); public readonly List<FlowNode> All = new List<FlowNode>();

        public Flow(string code)
        {
            Lines(code); foreach (L l in ls) { Match m = Regex.Match(l.Text, @"^def\s+(\w+)"); if (m.Success) defs.Add(m.Groups[1].Value); }
            Main = Seq(0, 0); foreach (FlowNode n in Subs.ToArray()) Number(n.Body); 
        }

        // ---- 行に分ける（かっこや三重引用符が閉じるまでを1行と見る） ----
        void Lines(string code)
        {
            string[] p = code.Replace("\r", "").Split('\n'); int i = 0, top = -1; List<string> notes = new List<string>();
            while (i < p.Length)
            {
                int s = i, depth = 0; string tri = null, note = ""; StringBuilder b = new StringBuilder();
                while (true)
                {
                    string t = p[i]; int k = 0; if (i > s) b.Append(tri != null ? "\n" : " ");
                    while (k < t.Length)
                    {
                        if (tri != null) { if (string.CompareOrdinal(t, k, tri, 0, 3) == 0) { b.Append(tri); k += 3; tri = null; } else b.Append(t[k++]); continue; }
                        char c = t[k]; if (c == '#') { note = t.Substring(k + 1).Trim(); break; }
                        if (c == '"' || c == '\'')
                        {
                            string q = new string(c, 3); if (string.CompareOrdinal(t, k, q, 0, 3) == 0) { tri = q; b.Append(q); k += 3; continue; }
                            int e = k + 1; while (e < t.Length && t[e] != c) e += t[e] == '\\' ? 2 : 1; e = Math.Min(t.Length, e + 1); b.Append(t, k, e - k); k = e; continue;
                        }
                        if (c == '(' || c == '[' || c == '{') depth++; else if (c == ')' || c == ']' || c == '}') depth--;
                        b.Append(c); k++;
                    }
                    if ((tri != null || depth > 0) && i + 1 < p.Length) i++; else break;
                }
                string x = b.ToString();
                if (x.Trim().Length == 0) { if (note.Length > 0) { if (!Regex.IsMatch(note, @"^\w+\(.*\)?$|^\w+ = ")) notes.Add(note); if (top < 0) top = s; } else { notes.Clear(); top = -1; } }
                else
                {
                    L l = new L(); l.Start = s; l.End = i; l.Top = top >= 0 ? top : s; l.Indent = x.Length - x.TrimStart(' ').Length; l.Text = x.Trim(); if (note.Length > 0 && !Regex.IsMatch(l.Text, "^pass$")) notes.Add(note); l.Note = string.Join(" ", notes.ToArray()); ls.Add(l); notes.Clear(); top = -1;
                }
                i++;
            }
        }

        // ---- 組み立てる ----
        void Number(FlowSeq s) { if (s != null) foreach (FlowNode n in s.Items) { n.No = ++no; All.Add(n); Number(n.Body); Number(n.Other); } }
        FlowSeq Seq(int indent, int line)
        {
            FlowSeq s = new FlowSeq(); s.Indent = indent; s.Line = line; bool outer = indent == 0 && line == 0;
            while (at < ls.Count && ls[at].Indent >= indent)
            {
                L l = ls[at]; string t = l.Text;
                if (t == "pass") { s.Pass = l.Start; at++; continue; }
                if (Regex.IsMatch(t, @"^(from|import)\s|^setAutoWaitTimeout\(|^global\s")) { at++; continue; }
                if (Regex.IsMatch(t, "^[\"']{3}")) { at++; continue; }
                s.Items.Add(Node(l)); if (s.Items[s.Items.Count - 1].Kind == FlowKind.Box && s.Items[s.Items.Count - 1].Group == "def") { s.Tail = s.Items[s.Items.Count - 1].Last; Subs.Add(s.Items[s.Items.Count - 1]); s.Items.RemoveAt(s.Items.Count - 1); }
            }
            if (outer) Number(s); return s;
        }
        /// <summary>見出しの行に続く中身。「if x: break」のような1行の書き方も受ける</summary>
        FlowSeq Under(L head, string rest)
        {
            if (rest.Length > 0) { FlowSeq o = new FlowSeq(); o.Inline = true; o.Indent = head.Indent; o.Line = head.Start; if (rest != "pass") { L l = new L(); l.Start = l.Top = l.End = head.Start; l.Indent = head.Indent; l.Text = rest; l.Inline = true; o.Items.Add(Step(l)); } return o; }
            if (at < ls.Count && ls[at].Indent > head.Indent) return Seq(ls[at].Indent, head.End + 1); FlowSeq e = new FlowSeq(); e.Inline = true; e.Indent = head.Indent + 4; e.Line = head.End + 1; return e;
        }
        static int End(FlowSeq s, int d) { if (s == null) return d; d = Math.Max(d, Math.Max(s.Pass, s.Tail)); foreach (FlowNode n in s.Items) d = Math.Max(d, n.Last); return d; }

        FlowNode Node(L l)
        {
            Match m = Regex.Match(l.Text, @"^(if|elif|for|while|try|def|with|class|else|except|finally)\b"); string w = m.Value; int c = w.Length > 0 ? Colon(l.Text) : -1;
            if (c < 0) { at++; return Step(l); }
            string head = l.Text.Substring(w.Length, c - w.Length).Trim(), rest = l.Text.Substring(c + 1).Trim(); at++;
            FlowNode n = new FlowNode(); n.Top = l.Top; n.Line = l.Start; n.Indent = l.Indent; n.Note = l.Note; n.Last = l.End;
            if (w == "if" || w == "elif")
            {
                n.Kind = FlowKind.If; n.Icon = "branch"; n.Group = "分岐・繰り返し"; n.Title = Cond(head, n); if (!Regex.IsMatch(n.Title, "？」$")) n.Title += "？"; n.Body = Under(l, rest); n.Last = End(n.Body, l.End);
                if (at < ls.Count && ls[at].Indent == l.Indent)
                {
                    L e = ls[at];
                    if (Regex.IsMatch(e.Text, @"^elif\b")) { FlowSeq o = new FlowSeq(); o.Inline = true; o.Indent = l.Indent; o.Line = e.Start; o.Items.Add(Node(e)); n.Other = o; n.Last = End(o, n.Last); }
                    else if (Regex.IsMatch(e.Text, @"^else\s*:")) { at++; n.Other = Under(e, e.Text.Substring(e.Text.IndexOf(':') + 1).Trim()); n.Last = Math.Max(End(n.Other, n.Last), e.End); }
                }
                return n;
            }
            if (w == "for" || w == "while")
            {
                n.Kind = FlowKind.Loop; n.Icon = "loop"; n.Group = "分岐・繰り返し"; Match f = Regex.Match(head, @"^(.+?)\s+in\s+(.+)$"); string name = f.Groups[1].Value, over = f.Groups[2].Value.Trim(), fn; List<string> a;
                if (w == "while") n.Title = head == "True" || head == "1" ? "ずっと繰り返す" : Cond(head, n) + "間、繰り返す"; else if (!f.Success) n.Title = head + " を繰り返す";
                else if (Call(over, out fn, out a) && fn == "range") n.Title = a.Count == 1 ? Say(a[0], n) + "回繰り返す" : a.Count > 1 ? Say(a[0], n) + "から" + Say(a[1], n) + "の手前まで繰り返す" : "繰り返す";
                else if (Call(over, out fn, out a) && fn == "readCsv" && a.Count > 0) n.Title = Say(a[0], n) + "の1行ずつ、繰り返す"; else if (Call(over, out fn, out a) && fn == "book.rows") n.Title = "Excelの" + (a.Count > 0 && Lit(a[0]) != null ? "シート" + Say(a[0], n) + "の" : "") + "1行ずつ、繰り返す"; else n.Title = Say(over, n) + "を1つずつ、繰り返す";
                if (w == "while" && n.Title.EndsWith("い間、繰り返す")) { } n.Body = Under(l, rest); n.Last = End(n.Body, l.End);
                if (at < ls.Count && ls[at].Indent == l.Indent && Regex.IsMatch(ls[at].Text, @"^else\s*:")) { L e = ls[at++]; End(Under(e, ""), 0); }
                return n;
            }
            if (w == "try")
            {
                n.Kind = FlowKind.Try; n.Icon = "shield"; n.Group = "分岐・繰り返し"; n.Title = "エラーに備えて行う"; n.OtherName = "エラーのとき"; n.Body = Under(l, rest); n.Last = End(n.Body, l.End);
                while (at < ls.Count && ls[at].Indent == l.Indent && Regex.IsMatch(ls[at].Text, @"^(except|finally|else)\b"))
                {
                    L e = ls[at++]; int k = Colon(e.Text); FlowSeq o = Under(e, k < 0 ? "" : e.Text.Substring(k + 1).Trim()); n.Last = Math.Max(End(o, n.Last), e.End);
                    if (n.Other == null) { n.Other = o; if (e.Text.StartsWith("finally")) n.OtherName = "最後に必ず"; } else { if (e.Text.StartsWith("finally")) n.OtherName += "（続けて、最後に必ず）"; foreach (FlowNode x in o.Items) n.Other.Items.Add(x); }
                }
                return n;
            }
            n.Kind = FlowKind.Box; n.Icon = "box"; n.Body = Under(l, rest); n.Last = End(n.Body, l.End);
            if (w == "def") { n.Group = "def"; n.Title = "手順「" + Regex.Match(head, @"^\w+").Value + "」"; } else { n.Raw = true; n.Title = l.Text.TrimEnd(':'); }
            return n;
        }

        FlowNode Step(L l)
        {
            FlowNode n = new FlowNode(); n.Top = l.Top; n.Line = l.Start; n.Last = l.End; n.Indent = l.Indent; n.Note = l.Note; string t = l.Text, fn; List<string> a;
            if (t == "break" || t == "continue") { n.Kind = FlowKind.End; n.Icon = t == "break" ? "exit" : "next"; n.Title = t == "break" ? "繰り返しを抜ける" : "次の回へ進む"; return n; }
            if (Regex.IsMatch(t, @"^return\b")) { n.Kind = FlowKind.End; n.Icon = "exit"; string v = t.Substring(6).Trim(); n.Title = v.Length == 0 ? "この手順を終わる" : Say(v, n) + "を返して、この手順を終わる"; return n; }
            if (Regex.IsMatch(t, @"^raise\b")) { n.Kind = FlowKind.End; n.Bad = true; n.Icon = "warn"; n.Title = "エラーにする"; return n; }
            Match m = Regex.Match(t, @"^([\w\.]+(?:\[[^\]]*\])?)\s*([-+*/]?)=(?!=)\s*(.+)$", RegexOptions.Singleline);
            if (m.Success)
            {
                string to = Say(m.Groups[1].Value, n), v = m.Groups[3].Value.Trim(), op = m.Groups[2].Value; n.Icon = "equal"; if (op.Length > 0) { n.Title = to + (op == "+" ? " に " + Say(v, n) + " を足す" : op == "-" ? " から " + Say(v, n) + " を引く" : " を計算し直す（" + t + "）"); return n; }
                if (Call(v, out fn, out a) && Known(fn, a, n, to)) return n; n.Images.Clear(); n.Title = to + " を " + Say(v, n) + " にする"; return n;
            }
            if (Call(t, out fn, out a)) { if (Known(fn, a, n, null)) return n; if (defs.Contains(fn)) { n.Icon = "box"; n.Group = "分岐・繰り返し"; n.Title = "手順「" + fn + "」を行う"; return n; } }
            n.Images.Clear(); n.Raw = true; n.Title = t; return n;
        }

        static readonly Dictionary<string, string> KeyNames = new Dictionary<string, string> { { "ENTER", "Enter" }, { "TAB", "Tab" }, { "ESC", "Esc" }, { "BACKSPACE", "Backspace" }, { "DELETE", "Delete" }, { "SPACE", "スペース" }, { "UP", "↑" }, { "DOWN", "↓" }, { "LEFT", "←" }, { "RIGHT", "→" }, { "CTRL", "Ctrl" }, { "ALT", "Alt" }, { "SHIFT", "Shift" }, { "WIN", "Windows" }, { "PAGE_UP", "PageUp" }, { "PAGE_DOWN", "PageDown" }, { "HOME", "Home" }, { "END", "End" } };
        static string Keys_(string s)
        {
            List<string> r = new List<string>(); foreach (string p in Split(s, "+")) { Match m = Regex.Match(p.Trim(), @"^Key(?:Modifier)?\.(?:KEY_)?(\w+)$"); string k; if (!m.Success) return null; r.Add(KeyNames.TryGetValue(m.Groups[1].Value, out k) ? k : m.Groups[1].Value); } return string.Join("+", r.ToArray());
        }
        /// <summary>オートマの命令を、日本語の文にする</summary>
        bool Known(string f, List<string> a, FlowNode n, string to)
        {
            Func<int, string> s = delegate(int i) { return i < a.Count ? Say(a[i], n) : ""; }; string k, r = null; string into = to == null ? "" : "（" + to + " に入れる）"; int c = a.Count;
            n.Group = "操作";
            switch (f)
            {
                case "click": n.Icon = "click"; n.Title = s(0) + "をクリック"; break;
                case "doubleClick": n.Icon = "click2"; n.Title = s(0) + "をダブルクリック"; break;
                case "rightClick": n.Icon = "menu"; n.Title = s(0) + "を右クリック"; break;
                case "hover": case "mouseMove": n.Icon = "hover"; n.Title = s(0) + "にマウスを乗せる"; break;
                case "dragDrop": n.Icon = "drag"; n.Title = s(0) + "を" + s(1) + "へドラッグ"; break;
                case "wheel": n.Icon = "wheel"; n.Title = "画面を" + (string.Join(",", a.ToArray()).Contains("WHEEL_UP") ? "上" : "下") + "へ送る"; break;
                case "select": n.Icon = "list"; n.Title = s(0) + "から" + s(1) + "を選ぶ"; break;
                case "paste": n.Icon = "text"; n.Title = c > 1 ? s(0) + "に" + s(1) + "を入力" : s(0) + "を入力"; break;
                case "type":
                    n.Icon = "key"; if (c == 0) return false; k = Keys_(a[0]);
                    if (c == 1) n.Title = k != null ? k + "キーを押す" : s(0) + "を入力"; else { string mod = Keys_(a[c - 1]); if (mod != null && c == 2) { string x = k ?? Lit(a[0]); n.Title = mod + "+" + (x == null ? s(0) : x.ToUpperInvariant()) + " を押す"; } else n.Title = s(0) + "に" + (Keys_(a[1]) != null ? Keys_(a[1]) + "キー" : s(1)) + "を入力"; } if (k == null && !n.Title.EndsWith("押す")) n.Icon = "text"; break;
                case "wait": case "find": n.Group = "待つ"; n.Icon = "eye"; double d; if (c > 0 && double.TryParse(a[0], out d)) { n.Icon = "clock"; n.Title = a[0] + "秒待つ"; } else n.Title = s(0) + "が現れるまで待つ" + (c > 1 ? "（最大" + s(1) + "秒）" : ""); break;
                case "waitVanish": n.Group = "待つ"; n.Icon = "eyeoff"; n.Title = s(0) + "が消えるまで待つ" + (c > 1 ? "（最大" + s(1) + "秒）" : ""); break;
                case "sleep": n.Group = "待つ"; n.Icon = "clock"; n.Title = s(0) + "秒待つ"; break;
                case "openChrome": n.Group = "ブラウザ"; n.Icon = "web"; n.Title = "ページを開く： " + (Lit(c > 0 ? a[0] : "") ?? s(0)); break;
                case "runJs": n.Group = "ブラウザ"; n.Icon = "code"; n.Title = "ページの中で処理を動かす" + into; break;
                case "pageText": n.Group = "ブラウザ"; n.Icon = "text"; n.Title = "ページの文字を取り出す" + into; break;
                case "pageUrl": n.Group = "ブラウザ"; n.Icon = "link"; n.Title = "ページのURLを取り出す" + into; break;
                case "popup": n.Group = "知らせる・止める"; n.Icon = "info"; n.Title = "お知らせを出し、OKを待つ： " + s(0); break;
                case "confirm": n.Group = "知らせる・止める"; n.Icon = "ask"; n.Title = "はい・いいえで聞く： " + s(0) + into; break;
                case "ask": n.Group = "知らせる・止める"; n.Icon = "edit"; n.Title = "入力してもらう： " + s(0) + into; break;
                case "choose": n.Group = "知らせる・止める"; n.Icon = "list"; n.Title = "選んでもらう： " + s(0) + into; break;
                case "log": case "print": n.Group = "知らせる・止める"; n.Icon = "log"; List<string> p = new List<string>(); for (int i = 0; i < c; i++) p.Add(s(i)); n.Title = "ログに書く： " + string.Join(" ", p.ToArray()); break;
                case "exit": n.Kind = FlowKind.End; n.Icon = "check"; n.Title = c == 0 || a[0] == "0" ? "ここで終わる" : "終わる（終了コード" + s(0) + "）"; break;
                case "stop": n.Kind = FlowKind.End; n.Bad = true; n.Icon = "stop"; n.Title = "中断する" + (c > 0 ? "： " + s(0) : ""); break;
                case "fail": n.Kind = FlowKind.End; n.Bad = true; n.Icon = "warn"; n.Title = "エラーにする" + (c > 0 ? "： " + s(0) : ""); break;
                case "runAt": n.Group = "分岐・繰り返し"; n.Icon = "call"; n.Title = "別の" + s(0) + "を動かす"; break;
                case "openApp": n.Group = "アプリ・窓"; n.Icon = "app"; n.Title = s(0) + "を開く"; break;
                case "focusWindow": n.Group = "アプリ・窓"; n.Icon = "window"; n.Title = s(0) + "の窓を前に出す"; break;
                case "closeWindow": n.Group = "アプリ・窓"; n.Icon = "close"; n.Title = s(0) + "の窓を閉じる"; break;
                case "openExcel": n.Group = "Excel"; n.Icon = "table"; n.Title = "Excel" + s(0) + "を開く"; into = ""; break;
                case "book.rows": case "book.get": case "book.text": case "book.set": case "book.formula": case "book.add": case "book.save": case "book.close": case "book.runMacro":
                    n.Group = "Excel"; r = Book(f.Substring(5), a, n, into); if (r == null) return false; n.Title = r; break;
                default: n.Group = "データ"; r = Data(f, a, n, s, into); if (r == null) return false; n.Title = r; break;
            }
            if (to != null && into.Length > 0 && n.Title.IndexOf(into, StringComparison.Ordinal) < 0) n.Title += into; return true;
        }
        /// <summary>Excelの場所の言い方： B2、その行の「結果」、シート「申請」の B2</summary>
        string Place(List<string> a, int c, FlowNode n)
        {
            int i = 0; string sheet = ""; if (c == 3 || c == 2 && Lit(a[0]) != null) { sheet = "シート" + Say(a[0], n) + "の "; i = 1; }
            if (c - i == 1) { string x = Lit(a[i]) ?? Say(a[i], n); return sheet + x + " "; } if (c - i != 2) return null;
            string row = Say(a[i], n); return sheet + (row == "row" ? "その行" : Regex.IsMatch(row, @"^\d+$") ? row + "行目" : row) + "の" + Say(a[i + 1], n);
        }
        string Book(string f, List<string> a, FlowNode n, string into)
        {
            int c = a.Count; string p; n.Icon = "table";
            switch (f)
            {
                case "rows": return "Excelの表を全部読む" + into;
                case "get": case "text": n.Icon = "extract"; p = Place(a, c, n); return p == null ? null : "Excelの" + Air(p, true).TrimEnd() + (p.EndsWith(" ") ? " " : "") + "を読む" + into;
                case "set": case "formula": n.Icon = "edit"; p = Place(a, c - 1, n); return p == null ? null : "Excelの" + Air(p, true).TrimEnd() + (p.EndsWith(" ") ? " " : "") + "に" + Say(a[c - 1], n) + (f == "set" ? "を書く" : "の式を入れる");
                case "add":
                    { int i = c > 0 && Lit(a[0]) != null ? 1 : 0; List<string> x = new List<string>(); if (c > i && a[i].StartsWith("[")) foreach (string q in Args(a[i].Substring(1, Math.Max(0, a[i].Length - 2)))) x.Add(Lit(q) ?? q); return "Excelの" + (i == 1 ? "シート" + Say(a[0], n) + "の" : "表の") + "下に1行追加" + (x.Count > 0 ? "（" + string.Join("、", x.ToArray()) + "）" : ""); }
                case "save": n.Icon = "file"; return c > 0 ? "Excelを" + Say(a[0], n) + "という名前で保存する" : "Excelを保存する";
                case "close": n.Icon = "close"; return "Excelを閉じる"; case "runMacro": n.Icon = "call"; return "Excelのマクロ" + (c > 0 ? Say(a[0], n) : "") + "を動かす" + into;
            }
            return null;
        }
        string Data(string f, List<string> a, FlowNode n, Func<int, string> s, string into)
        {
            switch (f)
            {
                case "getText": n.Icon = "extract"; return s(0) + "の文字を取り出す" + into;
                case "readCsv": n.Icon = "table"; return s(0) + "を読む" + into;
                case "appendCsv":
                    n.Icon = "table"; List<string> c = a.Count > 1 && a[1].StartsWith("[") ? Args(a[1].Substring(1, Math.Max(0, a[1].Length - 2))) : null; string w = ""; if (c != null) { List<string> x = new List<string>(); foreach (string i in c) x.Add(Lit(i) ?? i); w = "（" + string.Join("、", x.ToArray()) + "）"; } return s(0) + "に1行追加" + w;
                case "readText": case "readJson": n.Icon = "file"; return s(0) + "を読む" + into;
                case "writeText": case "writeJson": n.Icon = "file"; return s(0) + "に" + s(1) + "を書く";
                case "getClipboard": n.Icon = "copy"; return "コピーされている文字を取り出す" + into;
                case "setClipboard": n.Icon = "copy"; return s(0) + "をコピーする";
                case "screenshot": n.Icon = "camera"; return "画面の写真を残す"; case "now": n.Icon = "calendar"; return "今の日時を取る" + into;
                case "exists": n.Icon = "eye"; return s(0) + "が出ているか調べる" + into;
            }
            return null;
        }

        // ---- 条件 ----
        string Cond(string s, FlowNode n)
        {
            s = Bare(s); List<string> p = Split(s, " or "); if (p.Count > 1) return Join(p, "、または ", n); p = Split(s, " and "); if (p.Count > 1) return Join(p, "、かつ ", n);
            bool not = Regex.IsMatch(s, @"^not\b"); if (not) s = Bare(s.Substring(3)); string f; List<string> a;
            if (Call(s, out f, out a) && a.Count > 0)
            {
                string x = f == "exists" || f == "find" || f == "wait" || f == "windowExists" || f == "waitVanish" || f == "confirm" ? Say(a[0], n) : "";
                if (f == "exists" || f == "find" || f == "wait") return x + (not ? "が出ていない" : "が出ている"); if (f == "windowExists") return x + (not ? "の窓が開いていない" : "の窓が開いている"); if (f == "waitVanish") return x + (not ? "が時間内に消えない" : "が消えた"); if (f == "confirm") return "人に確認： " + x + (not ? " で「いいえ」" : "");
            }
            foreach (string[] o in new string[][] { new string[] { " not in ", "に", "が含まれない" }, new string[] { " in ", "に", "が含まれる" } }) { p = Split(s, o[0]); if (p.Count == 2) return Say(p[1], n) + o[1] + Say(p[0], n) + (not ? "が含まれない" : o[2]); }
            foreach (string[] o in new string[][] { new string[] { "==", "と同じ" }, new string[] { "!=", "と違う" }, new string[] { ">=", "以上" }, new string[] { "<=", "以下" }, new string[] { ">", "より大きい" }, new string[] { "<", "より小さい" } }) { p = Split(s, o[0]); if (p.Count == 2 && Lit(p[1]) == "" && o[0].EndsWith("=")) return Say(p[0], n) + ((o[0] == "==") != not ? "が空" : "に値がある"); if (p.Count == 2) { string v = Air(Say(p[0], n)) + "が" + Air(Say(p[1], n), true) + o[1]; return not ? v + "、ではない" : v; } }
            return Say(s, n) + (Regex.IsMatch(s, @"^[\w\.]+$") ? (not ? "が空" : "がある") : not ? " ではない" : "");
        }
        string Join(List<string> p, string w, FlowNode n) { List<string> r = new List<string>(); foreach (string x in p) r.Add(Cond(x, n)); return string.Join(w, r.ToArray()); }
        /// <summary>英数字と日本語の間を少し空ける</summary>
        static string Air(string s) { return s.Length > 0 && s[s.Length - 1] < 128 ? s + " " : s; }
        static string Air(string s, bool front) { return (s.Length > 0 && s[0] < 128 ? " " : "") + Air(s); }
        static string Bare(string s) { s = s.Trim(); while (s.Length > 1 && s[0] == '(' && Close(s, 0) == s.Length - 1) s = s.Substring(1, s.Length - 2).Trim(); return s; }

        // ---- 値の言い方 ----
        static string Lit(string s) { Match m = Regex.Match(s.Trim(), "^[fru]?([\"'])((?:\\\\.|(?!\\1).)*)\\1$", RegexOptions.Singleline); return m.Success ? m.Groups[2].Value.Replace("\\n", " ").Replace("\\\"", "\"").Replace("\\\\", "\\") : null; }
        string Say(string s, FlowNode n)
        {
            s = Bare(s); string v = Lit(s), f; List<string> a; if (v != null) { if (v.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) { if (!n.Images.Contains(v)) n.Images.Add(v); v = v.Substring(0, v.Length - 4).Replace('_', ' '); } return "「" + v + "」"; }
            Match m = Regex.Match(s, "^Pattern\\(\\s*([\"'][^\"']+[\"'])\\s*\\)"); if (m.Success) return Say(m.Groups[1].Value, n);
            List<string> p = Split(s, "+"); if (p.Count > 1) { List<string> r = new List<string>(); bool words = false; foreach (string x in p) words |= Lit(x) != null;
                foreach (string x in p) { string q = Lit(x); r.Add(!words ? Say(x, n) : q != null ? q : "〔" + Say(x, n) + "〕"); } return words ? "「" + string.Join("", r.ToArray()) + "」" : string.Join(" ＋ ", r.ToArray()); }
            m = Regex.Match(s, "^(\\w+)\\[\\s*([\"'][^\"']+[\"'])\\s*\\]$"); if (m.Success) return (m.Groups[1].Value == "row" ? "その行" : m.Groups[1].Value) + "の「" + Lit(m.Groups[2].Value) + "」";
            if (Call(s, out f, out a)) switch (f) { case "str": case "int": case "float": if (a.Count == 1) return Say(a[0], n); break; case "now": return "今の日時"; case "pageText": return "ページの文字"; case "pageUrl": return "ページのURL"; case "getClipboard": return "コピーした文字"; case "len": if (a.Count == 1) return Say(a[0], n) + "の数"; break; case "getText": if (a.Count == 1) return Say(a[0], n) + "の文字"; break; case "readCsv": if (a.Count == 1) return Say(a[0], n) + "の中身"; break; }
            return s == "True" ? "はい" : s == "False" ? "いいえ" : s == "None" ? "なし" : s;
        }

        // ---- 文字の切り分け ----
        static int Skip(string s, int i) { char c = s[i]; int e = i + 1; while (e < s.Length && s[e] != c) e += s[e] == '\\' ? 2 : 1; return Math.Min(s.Length, e + 1); }
        static int Close(string s, int i) { int d = 0; while (i < s.Length) { char c = s[i]; if (c == '"' || c == '\'') { i = Skip(s, i); continue; } if (c == '(' || c == '[' || c == '{') d++; else if (c == ')' || c == ']' || c == '}') { d--; if (d == 0) return i; } i++; } return -1; }
        static int Colon(string s) { int i = 0; while (i < s.Length) { char c = s[i]; if (c == '"' || c == '\'') { i = Skip(s, i); continue; } if (c == '(' || c == '[' || c == '{') { int e = Close(s, i); if (e < 0) return -1; i = e + 1; continue; } if (c == ':') return i; i++; } return -1; }
        static List<string> Split(string s, string by)
        {
            List<string> r = new List<string>(); int i = 0, from = 0;
            while (i < s.Length)
            {
                char c = s[i]; if (c == '"' || c == '\'') { i = Skip(s, i); continue; } if (c == '(' || c == '[' || c == '{') { int e = Close(s, i); if (e < 0) break; i = e + 1; continue; }
                if (string.CompareOrdinal(s, i, by, 0, by.Length) == 0) { r.Add(s.Substring(from, i - from).Trim()); i += by.Length; from = i; } else i++;
            }
            r.Add(s.Substring(from).Trim()); return r;
        }
        static List<string> Args(string s) { List<string> r = Split(s, ","); if (r[r.Count - 1].Length == 0) r.RemoveAt(r.Count - 1); return r; }
        static bool Call(string s, out string f, out List<string> a)
        {
            f = null; a = null; Match m = Regex.Match(s, @"^([^\W\d]\w*)\("); if (!m.Success) m = Regex.Match(s, @"^book\w*\.(?:rows|get|set|text|formula|add|save|close|runMacro)\("); if (!m.Success || Close(s, m.Length - 1) != s.Length - 1) return false; f = m.Groups[1].Success && m.Groups[1].Length > 0 ? m.Groups[1].Value : "book" + m.Value.Substring(m.Value.IndexOf('.')).TrimEnd('('); a = Args(s.Substring(m.Length, s.Length - m.Length - 1)); return true;
        }
    }
}
