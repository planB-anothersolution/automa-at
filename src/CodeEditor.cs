using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>
    /// 画像入りのコードエディタ。中身は常にただの文字列で、"x.png" の部分だけを画像として描く。
    /// 外部部品なし。改行は \n で持つ。
    /// </summary>
    internal sealed class CodeEditor : Control
    {
        sealed class Token { public int Start, End; public string Name; public Rectangle Box; } // 画像
        sealed class Row { public int Start, Len, Top, Height; public int[] X; public List<Token> Images = new List<Token>(); }
        struct Snap { public string Text; public int Caret, Anchor; }

        string text = ""; int caret, anchor, goalX = -1, errorLine = -1;
        byte[] kind = new byte[0]; // 文字ごとの色分け 0=普通 1=予約語 2=文字列 3=コメント 4=数字 5=命令
        List<Row> rows = new List<Row>();
        readonly List<Snap> undo = new List<Snap>(), redo = new List<Snap>(); string lastEdit = "";
        readonly SlimBar vs = new SlimBar(true), hs = new SlimBar(false);
        readonly Timer blink = new Timer(); bool caretOn = true;
        int cw = 8, ch = 18, gutter = 44, contentW, contentH; bool selecting; Token pressed, over; Point pressAt;
        bool showImages = true, readOnly;
        Dictionary<string, Bitmap> images = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        public event EventHandler Edited, Moved;
        public string Place { get { int r = RowOf(caret); return "行 " + (r + 1) + "、列 " + (caret - rows[r].Start + 1); } }
        /// <summary>手がかりファイルに書かれた、画像の中心からのずれ</summary>
        public Func<string, Point?> OffsetOf;
        public event Action<int> ImageClicked; // 引数は "x.png" の開始位置

        public CodeEditor()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White; ForeColor = Color.FromArgb(32, 33, 36); Cursor = Cursors.IBeam; TabStop = true; ImeMode = ImeMode.NoControl;
            vs.Dock = DockStyle.Right; hs.Dock = DockStyle.Bottom; 
            vs.ValueChanged += delegate { Invalidate(); }; hs.ValueChanged += delegate { Invalidate(); };
            Controls.Add(vs); Controls.Add(hs);
            blink.Interval = 530; blink.Tick += delegate { if (Focused) { caretOn = !caretOn; Invalidate(CaretBox()); } }; blink.Start();
            ContextMenuStrip m = Ui.Menu();
            Ui.Item(m, "元に戻す", Undo); Ui.Item(m, "やり直し", Redo); m.Items.Add(new ToolStripSeparator());
            Ui.Item(m, "切り取り", Cut); Ui.Item(m, "コピー", Copy); Ui.Item(m, "貼り付け", PasteText);
            m.Items.Add(new ToolStripSeparator()); Ui.Item(m, "すべて選択", SelectAll);
            ContextMenuStrip = m;
        }
        protected override void Dispose(bool d) { if (d) { blink.Dispose(); foreach (Bitmap b in images.Values) b.Dispose(); } base.Dispose(d); }

        // ---- 外から使う ----
        public string Code { get { return text; } }
        public bool ReadOnly { get { return readOnly; } set { readOnly = value; } }
        public bool ShowImages { get { return showImages; } set { showImages = value; Relayout(); KeepVisible(); } }
        public void SetCode(string t) { text = Clean(t); caret = anchor = text.Length; undo.Clear(); redo.Clear(); lastEdit = ""; errorLine = -1; Relayout(); vs.Value = 0; hs.Value = 0; if (Moved != null) Moved(this, EventArgs.Empty); }
        public void SetImages(Dictionary<string, Bitmap> d) { Dictionary<string, Bitmap> old = images; images = d; Relayout(); foreach (Bitmap b in old.Values) b.Dispose(); }
        public Dictionary<string, Bitmap> Images { get { return images; } }
        public void InsertText(string s) { Replace(SelStart, SelEnd, s, "insert"); }
        public bool OnBlankLine { get { Row r = rows[RowOf(SelStart)]; return SelStart == SelEnd && text.Substring(r.Start, r.Len).Trim().Length == 0; } }
        /// <summary>今の行の次に、字下げをそろえて何行か入れる（空行ならその行から）</summary>
        public void InsertLines(IList<string> lines)
        {
            Row r = rows[RowOf(SelStart)]; string now = text.Substring(r.Start, r.Len); bool blank = now.Trim().Length == 0;
            string pad = new string(' ', now.Length - now.TrimStart(' ').Length); if (!blank && now.TrimEnd().EndsWith(":")) pad += "    ";
            string body = pad + string.Join("\n" + pad, lines) + "\n";
            if (blank) Replace(r.Start, Math.Min(text.Length, r.Start + r.Len + 1), body, "lines"); else Replace(r.Start + r.Len, r.Start + r.Len, "\n" + body.TrimEnd('\n'), "lines");
        }
        // ---- コマンドを入れる場所 ----
        sealed class Spot { public int Row, Indent; public bool Over; } // Over: その行（空行か pass）と置き換える
        Spot spot; string spotName = "";
        string RowText(int n) { return text.Substring(rows[n].Start, rows[n].Len); }
        static int Lead(string s) { return s.Length - s.TrimStart(' ').Length; }
        static bool Holder(string s) { return Regex.IsMatch(s, "^\\s*pass\\s*(#.*)?$"); }
        /// <summary>n行目の前に入れるとき、文法として正しい字下げの範囲</summary>
        void Depths(int n, bool over, out int lo, out int hi)
        {
            int p = n - 1; while (p >= 0 && RowText(p).Trim().Length == 0) p--; int q = over ? n + 1 : n; while (q < rows.Count && RowText(q).Trim().Length == 0) q++;
            string a = p < 0 ? "" : RowText(p); bool open = Regex.IsMatch(a, ":\\s*(#.*)?$") && !a.TrimStart().StartsWith("#"); hi = Lead(a) + (open ? 4 : 0); lo = 0;
            if (q < rows.Count) { string b = RowText(q); lo = Lead(b); if (Regex.IsMatch(b, "^\\s*(else|elif|except|finally)\\b")) lo += 4; }
            if (open || lo > hi) lo = hi;
        }
        Spot SpotAt(Point m)
        {
            int y = m.Y + vs.Value, n = 0; while (n < rows.Count - 1 && y >= rows[n].Top + rows[n].Height) n++; Row r = rows[n]; Spot s = new Spot(); string t = RowText(n);
            if (t.Trim().Length == 0 || Holder(t)) { s.Row = n; s.Over = true; }
            else
            {
                s.Row = y < r.Top + r.Height / 2 ? n : n + 1;
                if (s.Row < rows.Count && Holder(RowText(s.Row))) s.Over = true; else if (s.Row > 0 && Holder(RowText(s.Row - 1))) { s.Row--; s.Over = true; }
            }
            int lo, hi; Depths(s.Row, s.Over, out lo, out hi); int want = (int)Math.Round((m.X - gutter + hs.Value - cw * 2) / (cw * 4.0)) * 4; if (s.Over && Holder(RowText(s.Row))) want = Lead(RowText(s.Row));
            s.Indent = Math.Max(lo, Math.Min(hi, want)); return s;
        }
        /// <summary>運んでいる間、入る場所を見せる。エディタの外なら消す</summary>
        public bool ShowDrop(Point screen, string name)
        {
            Point m = PointToClient(screen); bool inside = !readOnly && Visible && ClientRectangle.Contains(m); if (inside) { if (m.Y < ch) Scroll(vs, vs.Value - ch / 2); else if (m.Y > ViewH - ch) Scroll(vs, vs.Value + ch / 2); }
            spot = inside ? SpotAt(m) : null; spotName = name; Invalidate(); return inside;
        }
        public void HideDrop() { if (spot != null) { spot = null; Invalidate(); } }
        public bool Drop(Point screen, string[] lines) { Point m = PointToClient(screen); spot = null; Invalidate(); if (readOnly || !Visible || !ClientRectangle.Contains(m)) return false; Put(SpotAt(m), lines, null); return true; }
        /// <summary>line行目（1始まり）の上か下に入れる。0ならカーソルの所、範囲を選んでいてブロックなら選んだ行を包む</summary>
        public void InsertCommand(string[] lines, int line, bool above, bool last)
        {
            if (readOnly) return; int n = line > 0 ? Math.Min(line, rows.Count) - 1 : RowOf(SelStart), r2 = RowOf(SelEnd); if (r2 > n && SelEnd == rows[r2].Start) r2--;
            if (line == 0 && !last && r2 > n && Array.Exists(lines, Holder)) { Wrap(n, r2, lines); return; }
            if (last) { n = rows.Count - 1; while (n > 0 && RowText(n).Trim().Length == 0) n--; }
            Spot s = new Spot(); string t = RowText(n); if (!above && (t.Trim().Length == 0 || Holder(t))) { s.Row = n; s.Over = true; } else s.Row = above ? n : n + 1;
            if (!s.Over && s.Row < rows.Count && (Holder(RowText(s.Row)) || (last && RowText(s.Row).Trim().Length == 0))) s.Over = true;
            int lo, hi, want = Lead(t); if (!above && Regex.IsMatch(t, ":\\s*(#.*)?$")) want += 4; if (last) want = 0; if (s.Over && Holder(RowText(s.Row))) want = Lead(RowText(s.Row)); else if (t.Trim().Length == 0) { int p = n; while (p > 0 && RowText(p).Trim().Length == 0) p--; want = t.Length > 0 ? t.Length : 0; }
            Depths(s.Row, s.Over, out lo, out hi); s.Indent = Math.Max(lo, Math.Min(hi, want)); Put(s, lines, null); Focus();
        }
        /// <summary>フローの線の上に落としたとき：line行目（0始まり）の前へ、決まった字下げで入れる。passがあれば置き換える</summary>
        public void InsertAt(int line, int indent, int pass, string[] lines) { if (readOnly) return; Spot s = new Spot(); s.Over = pass >= 0 && pass < rows.Count; s.Row = s.Over ? pass : Math.Min(line, rows.Count); if (!s.Over && s.Row == rows.Count - 1 && RowText(s.Row).Trim().Length == 0) s.Over = true; s.Indent = indent; Put(s, lines, null); }
        public int Line { get { return RowOf(caret); } }
        public void GoLine(int line) { if (line < 0 || line >= rows.Count) return; Row r = rows[line]; caret = anchor = r.Start + r.Len; KeepVisible(); }
        void Wrap(int a, int b, string[] lines)
        {
            int min = int.MaxValue; for (int i = a; i <= b; i++) if (RowText(i).Trim().Length > 0) min = Math.Min(min, Lead(RowText(i))); if (min == int.MaxValue) return; List<string> all = new List<string>(); bool done = false;
            foreach (string l in lines) { if (!done && Holder(l)) { done = true; int d = Lead(l); for (int i = a; i <= b; i++) { string t = RowText(i); all.Add(t.Trim().Length == 0 ? "" : new string(' ', d) + t.Substring(min)); } } else all.Add(l); }
            Spot s = new Spot(); s.Row = a; s.Indent = min; Put(s, all.ToArray(), b);
        }
        void Put(Spot s, string[] lines, int? through)
        {
            string pad = new string(' ', s.Indent), body = ""; foreach (string l in lines) body += (l.Length == 0 ? "" : pad + l) + "\n";
            int a, b; if (through != null) { a = rows[s.Row].Start; b = through.Value + 1 < rows.Count ? rows[through.Value + 1].Start : text.Length; }
            else if (s.Row >= rows.Count) { a = b = text.Length; body = "\n" + body; } else { a = rows[s.Row].Start; b = !s.Over ? a : s.Row + 1 < rows.Count ? rows[s.Row + 1].Start : text.Length; }
            int m1 = body.IndexOf('\u0001'); if (m1 >= 0) body = body.Remove(m1, 1); int m2 = body.IndexOf('\u0002'); if (m2 >= 0) body = body.Remove(m2, 1);
            Replace(a, b, body, "command");
            // 直す場所があればそこを選び、ブロックなら中へ、どちらでもなければ入れた行の終わりへ
            Match h = Regex.Match(body, "^ *pass.*$", RegexOptions.Multiline);
            if (m1 >= 0 && m2 >= m1) { anchor = a + m1; caret = a + m2; } else if (h.Success) { anchor = caret = a + h.Index + h.Length; } else { anchor = caret = a + body.TrimEnd('\n').Length; }
            KeepVisible(); Focus();
        }
        void DrawSpot(Graphics g)
        {
            if (spot == null) return; int x = gutter + spot.Indent * cw - hs.Value, y = spot.Row < rows.Count ? rows[spot.Row].Top : rows[rows.Count - 1].Top + rows[rows.Count - 1].Height; y -= vs.Value; int h = spot.Over ? rows[spot.Row].Height : 0;
            if (spot.Over) Ui.Box(g, new RectangleF(x, y, Math.Max(10, ClientSize.Width - x - vs.Width - Ui.S(6)), h), Ui.S(6), Ui.Tint, Ui.Blue4, 1); else using (Brush b = new SolidBrush(Ui.Blue)) { g.FillRectangle(b, x, y - 1, Math.Max(10, ClientSize.Width - x - vs.Width - Ui.S(6)), Ui.S(2)); Ui.Dot(g, x, y, Ui.S(4), Ui.Blue); }
            int w = Ui.Wide(spotName, Ui.Small) + Ui.S(20), ph = Ui.S(22), py = spot.Over ? y + (h - ph) / 2 : y - ph / 2; Rectangle q = new Rectangle(x + Ui.S(12), Math.Max(0, py), w, ph); Ui.Box(g, q, ph / 2f, Ui.Blue, Color.Transparent, 0); TextRenderer.DrawText(g, spotName, Ui.Small, q, Color.White, Ui.Mid);
        }

        public void ReplaceRange(int a, int b, string s) { Replace(a, b, s, "range"); }
        public void MarkError(int line) // 1始まり
        {
            if (line < 1 || line > rows.Count) return;
            errorLine = line - 1; caret = anchor = rows[line - 1].Start; KeepVisible(); Invalidate(); Focus();
        }
        public void ClearError() { errorLine = -1; Invalidate(); }

        static string Clean(string t) { return t.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    "); }
        int SelStart { get { return Math.Min(caret, anchor); } }
        int SelEnd { get { return Math.Max(caret, anchor); } }

        // ---- 編集 ----
        void Replace(int a, int b, string s, string how)
        {
            if (readOnly) return;
            s = Clean(s);
            if (a == b && s.Length == 0) return;
            if (how != "type" || lastEdit != "type" || s == " " || s.IndexOf('\n') >= 0)
            {
                Snap z = new Snap(); z.Text = text; z.Caret = caret; z.Anchor = anchor; undo.Add(z); if (undo.Count > 300) undo.RemoveAt(0);
            }
            lastEdit = how; redo.Clear(); errorLine = -1;
            text = text.Substring(0, a) + s + text.Substring(b); caret = anchor = a + s.Length;
            AfterEdit();
        }
        void AfterEdit() { goalX = -1; Relayout(); KeepVisible(); if (Edited != null) Edited(this, EventArgs.Empty); }
        void Travel(List<Snap> from, List<Snap> to)
        {
            if (readOnly || from.Count == 0) return;
            Snap now = new Snap(); now.Text = text; now.Caret = caret; now.Anchor = anchor; to.Add(now);
            Snap z = from[from.Count - 1]; from.RemoveAt(from.Count - 1);
            text = z.Text; caret = z.Caret; anchor = z.Anchor; lastEdit = ""; errorLine = -1; AfterEdit();
        }
        public void Undo() { Travel(undo, redo); }
        public void Redo() { Travel(redo, undo); }
        void SelectAll() { anchor = 0; caret = text.Length; Invalidate(); }
        void Copy()
        {
            if (SelStart == SelEnd) return;
            try { Clipboard.SetDataObject(text.Substring(SelStart, SelEnd - SelStart).Replace("\n", "\r\n"), true, 5, 50); } catch (ExternalException) { }
        }
        void Cut() { if (!readOnly && SelStart != SelEnd) { Copy(); Replace(SelStart, SelEnd, "", "cut"); } }
        void PasteText() { try { if (Clipboard.ContainsText()) Replace(SelStart, SelEnd, Clipboard.GetText(), "paste"); } catch (ExternalException) { } }

        void Indent(bool back)
        {
            if (readOnly) return;
            int r1 = RowOf(SelStart), r2 = RowOf(SelEnd); if (r2 > r1 && SelEnd == rows[r2].Start) r2--;
            StringBuilder sb = new StringBuilder(); int a = rows[r1].Start, b = rows[r2].Start + rows[r2].Len;
            for (int r = r1; r <= r2; r++)
            {
                string l = text.Substring(rows[r].Start, rows[r].Len);
                if (back) { int n = 0; while (n < 4 && n < l.Length && l[n] == ' ') n++; l = l.Substring(n); } else if (l.Length > 0) l = "    " + l;
                if (r > r1) sb.Append('\n'); sb.Append(l);
            }
            bool one = SelStart == SelEnd; int col = caret - b;
            if (sb.ToString() == text.Substring(a, b - a)) return;
            Replace(a, b, sb.ToString(), "indent");
            if (one) caret = anchor = Math.Max(a, caret + col); else { anchor = a; caret = a + sb.Length; }
            Invalidate();
        }

        // ---- 文字の分類 ----
        static readonly HashSet<string> Words = new HashSet<string>("and as assert break class continue def del elif else except finally for from global if import in is lambda None nonlocal not or pass raise return True False try while with yield".Split(' '));
        static readonly HashSet<string> Calls = new HashSet<string>("click doubleClick rightClick hover dragDrop type paste wait waitVanish exists find findAll Pattern Region Screen Location similar targetOffset ui select openChrome exact wheel setAutoWaitTimeout highlight popup sleep keyDown keyUp getScore print log stop fail confirm ask choose runAt getText runJs pageText pageUrl readText writeText readJson writeJson readCsv appendCsv openExcel rows runMacro getClipboard setClipboard now screenshot openApp focusWindow windowExists closeWindow exit range".Split(' '));
        static readonly Regex Png = new Regex("^[^\"'\\\\/:*?<>|\n]+\\.png$", RegexOptions.IgnoreCase);

        List<Token> Scan()
        {
            List<Token> pics = new List<Token>(); kind = new byte[text.Length]; int i = 0, n = text.Length;
            while (i < n)
            {
                char c = text[i]; int s = i;
                if (c == '#') { while (i < n && text[i] != '\n') i++; Fill(s, i, 3); }
                else if (c == '"' || c == '\'')
                {
                    if (string.CompareOrdinal(text, i, new string(c, 3), 0, 3) == 0)
                    {
                        int e = text.IndexOf(new string(c, 3), i + 3, StringComparison.Ordinal); i = e < 0 ? n : e + 3; Fill(s, i, 2);
                    }
                    else
                    {
                        i++; while (i < n && text[i] != c && text[i] != '\n') i += text[i] == '\\' && i + 1 < n && text[i + 1] != '\n' ? 2 : 1;
                        bool closed = i < n && text[i] == c; if (closed) i++;
                        Fill(s, i, 2);
                        if (closed && Png.IsMatch(text.Substring(s + 1, i - s - 2))) { Token t = new Token(); t.Start = s; t.End = i; t.Name = text.Substring(s + 1, i - s - 2); pics.Add(t); }
                    }
                }
                else if (char.IsLetter(c) || c == '_') { while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++; string w = text.Substring(s, i - s); Fill(s, i, (byte)(Words.Contains(w) ? 1 : Calls.Contains(w) ? 5 : 0)); }
                else if (char.IsDigit(c)) { while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '.')) i++; Fill(s, i, 4); }
                else i++;
            }
            return pics;
        }
        void Fill(int a, int b, byte k) { for (int i = a; i < b && i < kind.Length; i++) kind[i] = k; }

        // ---- 配置 ----
        internal static bool Wide(char c) { return c >= 0x1100 && (c <= 0x115F || (c >= 0x2E80 && c <= 0xA4CF) || (c >= 0xAC00 && c <= 0xD7A3) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFE30 && c <= 0xFE6F) || (c >= 0xFF01 && c <= 0xFF60) || (c >= 0xFFE0 && c <= 0xFFE6)) || (c >= 0x2010 && c < 0x2E80) || c == '×' || c == '±'; }
        internal const TextFormatFlags Flat = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        Size PicSize(string name)
        {
            Bitmap b; if (!images.TryGetValue(name, out b)) return new Size(cw * (Cells(name) + 7) + 8, ch + 6);
            double k = Math.Min(1.0, Math.Min(ch * 3.0 / b.Height, cw * 34.0 / b.Width));
            return new Size(Math.Max(10, (int)(b.Width * k)) + 4, Math.Max(8, (int)(b.Height * k)) + 4);
        }
        static int Cells(string s) { int n = 0; foreach (char c in s) n += Wide(c) ? 2 : 1; return n; }

        void Relayout()
        {
            Size m = TextRenderer.MeasureText("MMMMMMMMMM", Font, new Size(int.MaxValue, int.MaxValue), Flat);
            cw = Math.Max(4, (int)Math.Round(Ui.Step(Font, "M"))); ch = m.Height + 4;
            List<Token> pics = Scan(); if (!showImages) pics.Clear();
            rows = new List<Row>(); int y = 6, at = 0, pi = 0; contentW = 0;
            while (true)
            {
                int e = text.IndexOf('\n', at); if (e < 0) e = text.Length;
                Row r = new Row(); r.Start = at; r.Len = e - at; r.Top = y; r.X = new int[r.Len + 1]; r.Height = ch;
                int x = 0, i = 0;
                while (i < r.Len)
                {
                    if (pi < pics.Count && pics[pi].Start == at + i)
                    {
                        Token t = pics[pi++]; Size z = PicSize(t.Name); int len = t.End - t.Start;
                        for (int k = 0; k < len; k++) r.X[i + k] = x; // 画像の途中にはカーソルを置かない
                        t.Box = new Rectangle(x + 2, 0, z.Width, z.Height); r.Height = Math.Max(r.Height, z.Height + 8); r.Images.Add(t);
                        x += z.Width + 4; i += len;
                    }
                    else { r.X[i] = x; x += Wide(text[at + i]) ? cw * 2 : cw; i++; }
                }
                r.X[r.Len] = x; contentW = Math.Max(contentW, x);
                foreach (Token t in r.Images) t.Box.Y = y + (r.Height - t.Box.Height) / 2;
                rows.Add(r); y += r.Height;
                if (e == text.Length) break;
                at = e + 1;
            }
            contentH = y + 6; gutter = cw * Math.Max(3, rows.Count.ToString().Length + 1) + 10;
            caret = Snapped(Math.Min(caret, text.Length), true); anchor = Snapped(Math.Min(anchor, text.Length), true);
            Bars(); Invalidate();
        }
        int ViewW { get { return Math.Max(1, ClientSize.Width - vs.Width - gutter); } }
        int ViewH { get { return Math.Max(1, ClientSize.Height - hs.Height); } }
        void Bars()
        {
            Bar(vs, contentH, ViewH, ch); Bar(hs, contentW + cw * 4, ViewW, cw * 4);
        }
        static void Bar(SlimBar b, int content, int view, int step)
        {
            b.Set(content, view, step);
        }
        static void Scroll(SlimBar b, int v) { b.Go(v); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (rows.Count > 0) Bars(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Relayout(); }

        int RowOf(int p) { int a = 0, b = rows.Count - 1; while (a < b) { int m = (a + b + 1) / 2; if (rows[m].Start <= p) a = m; else b = m - 1; } return a; }
        Token ImageAt(int p) { foreach (Token t in rows[RowOf(p)].Images) if (p > t.Start && p < t.End) return t; return null; }
        int Snapped(int p, bool forward) { if (rows.Count == 0) return p; Token t = ImageAt(p); return t == null ? p : forward ? t.End : t.Start; }

        int HitTest(int mx, int my)
        {
            int y = my + vs.Value, x = mx - gutter + hs.Value; Row r = rows[0];
            foreach (Row q in rows) { r = q; if (y < q.Top + q.Height) break; }
            return Column(r, x);
        }
        int Column(Row r, int x)
        {
            int i = 0;
            while (i < r.Len)
            {
                int next = Snapped(r.Start + i + 1, true) - r.Start;
                if (x < (r.X[i] + r.X[next]) / 2) break;
                i = next;
            }
            return r.Start + i;
        }
        Rectangle CaretBox()
        {
            if (rows.Count == 0) return Rectangle.Empty;
            Row r = rows[RowOf(caret)];
            return new Rectangle(gutter + r.X[caret - r.Start] - hs.Value, r.Top + (r.Height - ch) / 2 + 1 - vs.Value, 2, ch - 2);
        }
        void KeepVisible()
        {
            if (rows.Count == 0) return;
            Row r = rows[RowOf(caret)]; int x = r.X[caret - r.Start];
            if (r.Top < vs.Value) Scroll(vs, r.Top - 4); else if (r.Top + r.Height > vs.Value + ViewH) Scroll(vs, r.Top + r.Height - ViewH + 4);
            if (x < hs.Value) Scroll(hs, x - cw * 4); else if (x > hs.Value + ViewW - cw * 3) Scroll(hs, x - ViewW + cw * 6);
            caretOn = true; Invalidate(); PlaceIme(); if (Moved != null) Moved(this, EventArgs.Empty);
        }

        // ---- 描画 ----
        static readonly Color[] Colors = { Color.FromArgb(32, 33, 36), Color.FromArgb(150, 40, 160), Color.FromArgb(24, 120, 60), Color.FromArgb(120, 125, 130), Color.FromArgb(176, 80, 0), Color.FromArgb(24, 90, 188) };
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(BackColor);
            int ox = gutter - hs.Value, a = SelStart, b = SelEnd;
            using (Brush sel = new SolidBrush(Focused ? Color.FromArgb(180, 212, 255) : Color.FromArgb(218, 220, 224))) using (Brush err = new SolidBrush(Color.FromArgb(252, 226, 224))) using (Brush side = new SolidBrush(Color.White)) using (Brush now = new SolidBrush(Color.FromArgb(246, 249, 254)))
            {
                for (int n = 0; n < rows.Count; n++)
                {
                    Row r = rows[n]; int y = r.Top - vs.Value;
                    if (y + r.Height < 0) continue; if (y > ViewH) break;
                    if (n == errorLine) g.FillRectangle(err, gutter, y, ClientSize.Width, r.Height); else if (a == b && caret >= r.Start && caret <= r.Start + r.Len) g.FillRectangle(now, gutter, y, ClientSize.Width, r.Height);
                    if (a != b && a <= r.Start + r.Len && b > r.Start)
                    {
                        int x1 = r.X[Math.Max(a, r.Start) - r.Start], x2 = b > r.Start + r.Len ? r.X[r.Len] + cw / 2 : r.X[b - r.Start];
                        if (x2 > x1) g.FillRectangle(sel, ox + x1, y, x2 - x1, r.Height);
                    }
                    int ty = y + (r.Height - ch) / 2 + 2, ti = 0;
                    for (int i = 0; i < r.Len; i++)
                    {
                        if (ti < r.Images.Count && r.Images[ti].Start == r.Start + i) { i = r.Images[ti].End - r.Start - 1; ti++; continue; }
                        char c = text[r.Start + i]; if (c == ' ') continue;
                        int x = ox + r.X[i]; if (x < gutter - cw * 2 || x > ClientSize.Width) continue;
                        if (char.IsHighSurrogate(c) && i + 1 < r.Len) { TextRenderer.DrawText(g, text.Substring(r.Start + i, 2), Font, new Point(x, ty), Colors[kind[r.Start + i]], Flat); i++; continue; }
                        TextRenderer.DrawText(g, c.ToString(), Font, new Point(x, ty), Colors[kind[r.Start + i]], Flat);
                    }
                    foreach (Token t in r.Images) DrawPic(g, t, ox);
                }
                g.FillRectangle(side, 0, 0, gutter - 6, ClientSize.Height);
                for (int n = 0; n < rows.Count; n++)
                {
                    int y = rows[n].Top - vs.Value; if (y + rows[n].Height < 0) continue; if (y > ViewH) break;
                    string s = (n + 1).ToString(); TextRenderer.DrawText(g, s, Font, new Point(gutter - 10 - cw * s.Length, y + (rows[n].Height - ch) / 2 + 2), n == errorLine ? Ui.Red : n == RowOf(caret) ? Ui.Ink : Color.FromArgb(154, 160, 166), Flat);
                }
            }
            DrawSpot(g);
            if (Focused && caretOn && spot == null) { Rectangle c = CaretBox(); if (c.X >= gutter - 1) using (Brush k = new SolidBrush(Ui.Blue)) g.FillRectangle(k, c); }
        }

        void DrawPic(Graphics g, Token t, int ox)
        {
            Rectangle r = t.Box; r.Offset(ox, -vs.Value); Bitmap b;
            if (!images.TryGetValue(t.Name, out b))
            {
                Ui.Box(g, new RectangleF(r.X, r.Y, r.Width, r.Height), Ui.S(8), Ui.Mix(Color.White, Ui.Red, 0.08), Ui.Red, 1);
                int x = r.X + cw / 2 + 2; foreach (char c in "[撮る]" + t.Name) { TextRenderer.DrawText(g, c.ToString(), Font, new Point(x, r.Y + 3), Ui.Red, Flat); x += Wide(c) ? cw * 2 : cw; }
                return;
            }
            Rectangle q = Rectangle.Inflate(r, -2, -2);
            GraphicsState keep = g.Save(); using (GraphicsPath c = Ui.Round(q, Ui.S(6))) g.SetClip(c, CombineMode.Intersect); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(b, q); g.Restore(keep);
            Ui.Box(g, new RectangleF(r.X, r.Y, r.Width, r.Height), Ui.S(8), Color.Transparent, over != null && over.Start == t.Start ? Ui.Blue : Color.FromArgb(189, 193, 198), over != null && over.Start == t.Start ? 2 : 1);
            // 押す位置の印。画像の外なら、その向きの端に出す
            PatternExpr e = PatternExpr.Parse(text, t.Start); if (e == null) return; int dx = e.Dx, dy = e.Dy;
            if (dx == 0 && dy == 0 && OffsetOf != null) { Point? o = OffsetOf(t.Name); if (o != null) { dx = o.Value.X; dy = o.Value.Y; } }
            if (dx == 0 && dy == 0) return;
            float k = q.Width / (float)b.Width, cx = q.X + q.Width / 2f + dx * k, cy = q.Y + q.Height / 2f + dy * k;
            cx = Math.Max(r.X + 1, Math.Min(r.Right - 2, cx)); cy = Math.Max(r.Y + 1, Math.Min(r.Bottom - 2, cy));
            Cross(g, cx, cy, 6);
        }
        internal static void Cross(Graphics g, float x, float y, float s)
        {
            using (Pen w = new Pen(Color.White, Ui.S(4))) using (Pen p = new Pen(Ui.Red4, Ui.S(2)))
                foreach (Pen q in new Pen[] { w, p }) { g.DrawLine(q, x - s, y, x + s, y); g.DrawLine(q, x, y - s, x, y + s); }
        }

        // ---- マウス ----
        Token PicUnder(Point p)
        {
            p.Offset(hs.Value - gutter, vs.Value);
            foreach (Row r in rows) foreach (Token t in r.Images) if (t.Box.Contains(p)) return t;
            return null;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            if (e.Button != MouseButtons.Left) return;
            pressed = PicUnder(e.Location); pressAt = e.Location; lastEdit = ""; goalX = -1;
            caret = HitTest(e.X, e.Y); if ((ModifierKeys & Keys.Shift) == 0) anchor = caret;
            selecting = true; KeepVisible();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Token u = PicUnder(e.Location); if (u != over) { over = u; Invalidate(); } Cursor = u != null ? Cursors.Hand : e.X < gutter ? Cursors.Default : Cursors.IBeam;
            if (!selecting) return;
            if (pressed != null && Math.Abs(e.X - pressAt.X) + Math.Abs(e.Y - pressAt.Y) < 6) return;
            pressed = null; int p = HitTest(e.X, e.Y); if (p != caret) { caret = p; KeepVisible(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); selecting = false; Token t = pressed; pressed = null;
            if (e.Button == MouseButtons.Left && t != null && !readOnly && ImageClicked != null) ImageClicked(t.Start);
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e); if (e.Button != MouseButtons.Left || PicUnder(e.Location) != null) return;
            int a = caret, b = caret; while (a > 0 && IsWord(text[a - 1])) a--; while (b < text.Length && IsWord(text[b])) b++;
            anchor = a; caret = b; selecting = false; Invalidate();
        }
        static bool IsWord(char c) { return char.IsLetterOrDigit(c) || c == '_'; }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Scroll(vs, vs.Value - Math.Sign(e.Delta) * ch * 3); }

        // ---- キーボード ----
        protected override bool IsInputKey(Keys k)
        {
            Keys c = k & Keys.KeyCode;
            return c == Keys.Left || c == Keys.Right || c == Keys.Up || c == Keys.Down || c == Keys.Tab || c == Keys.Enter || base.IsInputKey(k);
        }
        void Go(int p, bool shift, bool keepGoal)
        {
            caret = Math.Max(0, Math.Min(text.Length, p)); if (!shift) anchor = caret; if (!keepGoal) goalX = -1; lastEdit = ""; KeepVisible();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); if (e.Handled || e.Alt) return;
            bool sh = e.Shift, ct = e.Control; int ri = RowOf(caret); Row r = rows[ri]; e.Handled = true;
            switch (e.KeyCode)
            {
                case Keys.Left:
                    if (!sh && SelStart != SelEnd) Go(SelStart, false, false);
                    else { int p = caret - 1; if (ct) { while (p > 0 && !IsWord(text[p - 1])) p--; while (p > 0 && IsWord(text[p - 1])) p--; } Go(Snapped(Math.Max(0, p), false), sh, false); }
                    break;
                case Keys.Right:
                    if (!sh && SelStart != SelEnd) Go(SelEnd, false, false);
                    else { int p = caret + 1; if (ct) { while (p < text.Length && IsWord(text[p])) p++; while (p < text.Length && !IsWord(text[p])) p++; } Go(Snapped(Math.Min(text.Length, p), true), sh, false); }
                    break;
                case Keys.Up: case Keys.Down: case Keys.PageUp: case Keys.PageDown:
                    if (goalX < 0) goalX = r.X[caret - r.Start];
                    int step = e.KeyCode == Keys.Up ? -1 : e.KeyCode == Keys.Down ? 1 : (e.KeyCode == Keys.PageUp ? -1 : 1) * Math.Max(1, ViewH / ch - 2), to = Math.Max(0, Math.Min(rows.Count - 1, ri + step));
                    Go(Column(rows[to], goalX), sh, true); break;
                case Keys.Home:
                    int ind = 0; while (ind < r.Len && text[r.Start + ind] == ' ') ind++;
                    Go(ct ? 0 : caret == r.Start + ind ? r.Start : r.Start + ind, sh, false); break;
                case Keys.End: Go(ct ? text.Length : r.Start + r.Len, sh, false); break;
                case Keys.Back:
                    if (SelStart != SelEnd) Replace(SelStart, SelEnd, "", "back");
                    else if (caret > 0)
                    {
                        int col = caret - r.Start, n = 1;
                        if (col > 0 && text.Substring(r.Start, col).Trim(' ').Length == 0) n = (col - 1) % 4 + 1; // 字下げは4つずつ消す
                        Replace(Snapped(caret - n, false), caret, "", "back");
                    }
                    break;
                case Keys.Delete:
                    if (sh) Cut(); else if (SelStart != SelEnd) Replace(SelStart, SelEnd, "", "del"); else if (caret < text.Length) Replace(caret, Snapped(caret + 1, true), "", "del"); break;
                case Keys.Insert: if (sh) PasteText(); else if (ct) Copy(); break;
                case Keys.Enter:
                    int ls = rows[RowOf(SelStart)].Start; string line = text.Substring(ls, SelStart - ls);
                    int sp = 0; while (sp < line.Length && line[sp] == ' ') sp++;
                    Replace(SelStart, SelEnd, "\n" + new string(' ', sp + (line.TrimEnd().EndsWith(":") ? 4 : 0)), "enter"); break;
                case Keys.Tab: if (sh || RowOf(SelStart) != RowOf(SelEnd)) Indent(sh); else Replace(SelStart, SelEnd, new string(' ', 4 - (SelStart - r.Start) % 4), "tab"); break;
                default:
                    if (ct && e.KeyCode == Keys.A) SelectAll(); else if (ct && e.KeyCode == Keys.C) Copy(); else if (ct && e.KeyCode == Keys.X) Cut();
                    else if (ct && e.KeyCode == Keys.V) PasteText(); else if (ct && (e.KeyCode == Keys.Y || (sh && e.KeyCode == Keys.Z))) Redo(); else if (ct && e.KeyCode == Keys.Z) Undo();
                    else e.Handled = false; break;
            }
            if (e.Handled) e.SuppressKeyPress = true;
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e); if (e.Handled || e.KeyChar < ' ' || e.KeyChar == 127) return;
            Replace(SelStart, SelEnd, e.KeyChar.ToString(), "type"); e.Handled = true;
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); caretOn = true; Invalidate(); PlaceIme(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        // ---- 日本語入力の変換窓をカーソル位置へ ----
        [StructLayout(LayoutKind.Sequential)] struct COMPOSITIONFORM { public int Style, X, Y, L, T, R, B; }
        [DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr h);
        [DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr h, IntPtr c);
        [DllImport("imm32.dll")] static extern bool ImmSetCompositionWindow(IntPtr c, ref COMPOSITIONFORM f);
        void PlaceIme()
        {
            if (!Focused || Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            IntPtr c = ImmGetContext(Handle); if (c == IntPtr.Zero) return;
            Rectangle b = CaretBox(); COMPOSITIONFORM f = new COMPOSITIONFORM(); f.Style = 2; f.X = b.X; f.Y = b.Y + 1;
            ImmSetCompositionWindow(c, ref f); ImmReleaseContext(Handle, c);
        }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x10D) PlaceIme(); base.WndProc(ref m); } // WM_IME_STARTCOMPOSITION
    }
}
