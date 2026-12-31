using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>実行の記録。行の頭の印で色を分け、範囲を選んでコピーできる</summary>
    internal sealed class LogView : Skin
    {
        sealed class Seg { public int Line, From, Len; }
        readonly List<string> lines = new List<string>(); readonly List<Seg> segs = new List<Seg>(); readonly SlimBar bar = new SlimBar(true);
        int cw = 7, ch = 18, wrapAt = -1; Point a, b; bool drag; // a,b は（文字の位置, 段）
        public LogView()
        {
            Font = Ui.Mono(13.5f); SetStyle(ControlStyles.Selectable, true); TabStop = true; Cursor = Cursors.IBeam; BackColor = Color.White; bar.Dock = DockStyle.Right; Controls.Add(bar); bar.ValueChanged += delegate { Invalidate(); };
            cw = Math.Max(4, (int)Math.Round(Ui.Step(Font, "M"))); ch = TextRenderer.MeasureText("M", Font, new Size(999, 999), CodeEditor.Flat).Height + Ui.S(5);
            ContextMenuStrip m = Ui.Menu(); Ui.Item(m, "コピー", Copy); Ui.Item(m, "すべてコピー", CopyAll); m.Items.Add(new ToolStripSeparator()); Ui.Item(m, "消去", Clear); ContextMenuStrip = m;
        }
        public void Append(string s)
        {
            bool end = bar.Value + Height >= segs.Count * ch - ch; foreach (string l in s.Replace("\r", "").Split('\n')) { lines.Add(l); Cut(lines.Count - 1); }
            if (lines.Count > 5000) { lines.RemoveRange(0, 1000); wrapAt = -1; Flow(); }
            Bars(); if (end) bar.Go(int.MaxValue / 2); Invalidate();
        }
        public void Clear() { lines.Clear(); segs.Clear(); a = b = Point.Empty; Bars(); Invalidate(); }
        public void CopyAll() { Put(string.Join("\r\n", lines.ToArray())); }
        static void Put(string s) { if (s.Length > 0) try { Clipboard.SetDataObject(s, true, 5, 50); } catch (ExternalException) { } }
        int Cols { get { return Math.Max(10, (Width - bar.Width - Ui.S(16)) / cw); } }
        void Cut(int n)
        {
            string s = lines[n]; int from = 0, x = 0, max = wrapAt > 0 ? wrapAt : Cols; // 実行中は最小化されて幅が0になるので、最後に見えていた幅で折る
            for (int i = 0; i < s.Length; i++) { int w = CodeEditor.Wide(s[i]) ? 2 : 1; if (x + w > max && i > from) { Add(n, from, i - from); from = i; x = 0; } x += w; }
            Add(n, from, s.Length - from);
        }
        void Add(int n, int from, int len) { Seg g = new Seg(); g.Line = n; g.From = from; g.Len = len; segs.Add(g); }
        void Flow() { if (wrapAt == Cols) return; wrapAt = Cols; segs.Clear(); a = b = Point.Empty; for (int i = 0; i < lines.Count; i++) Cut(i); }
        void Bars() { bar.Set(segs.Count * ch + Ui.S(4), Math.Max(1, Height), ch); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (bar == null || Width < 20) return; Flow(); Bars(); bar.Go(int.MaxValue / 2); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); bar.Go(bar.Value - Math.Sign(e.Delta) * ch * 3); }

        static Color Hue(string s)
        {
            if (s.StartsWith("OK ") || s.StartsWith("すべてOK") || s.StartsWith("■ 正常")) return Ui.Green;
            if (s.StartsWith("NG") || s.StartsWith("[エラー]") || s.StartsWith("[内部エラー]") || s.StartsWith("■ 失敗")) return Ui.Red;
            if (s.StartsWith("[注意]") || s.StartsWith("■ 中断")) return Ui.Amber;
            return s.StartsWith("▶") || s.StartsWith("◉") ? Ui.Blue : s.StartsWith("---") ? Ui.Faint : Ui.Ink;
        }
        /// <summary>OKやNGの印だけに色を付け、続きは普通の色で読みやすくする</summary>
        static int Lead(string s) { if (s.StartsWith("OK ") || s.StartsWith("NG ")) return 2; int k = s.StartsWith("[エラー]") || s.StartsWith("[注意]") || s.StartsWith("[内部エラー]") ? s.IndexOf(']') + 1 : 0; return k > 0 ? k : int.MaxValue; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Color.White); Point p = First, q = Last; int x0 = Ui.S(8);
            using (Brush sel = new SolidBrush(Color.FromArgb(200, 222, 252)))
            for (int n = bar.Value / ch; n < segs.Count; n++)
            {
                int y = n * ch - bar.Value; if (y > Height) break; Seg s = segs[n]; string t = lines[s.Line]; Color c = Hue(t); int lead = Lead(t), x = x0;
                for (int i = 0; i <= s.Len; i++)
                {
                    int w = i == s.Len ? cw / 2 : CodeEditor.Wide(t[s.From + i]) ? cw * 2 : cw; bool on = p != q && (n > p.Y || (n == p.Y && i >= p.X)) && (n < q.Y || (n == q.Y && i < q.X)); if (on) g.FillRectangle(sel, x, y, w, ch);
                    if (i < s.Len && t[s.From + i] != ' ') TextRenderer.DrawText(g, t[s.From + i].ToString(), Font, new Point(x, y + Ui.S(2)), s.From + i < lead ? c : Ui.Ink, CodeEditor.Flat); x += w;
                }
            }
        }
        Point First { get { return a.Y < b.Y || (a.Y == b.Y && a.X <= b.X) ? a : b; } }
        Point Last { get { return First == a ? b : a; } }
        Point Hit(MouseEventArgs e)
        {
            if (segs.Count == 0) return Point.Empty; int n = Math.Max(0, Math.Min(segs.Count - 1, (e.Y + bar.Value) / ch)), x = Ui.S(8), i = 0; Seg s = segs[n]; string t = lines[s.Line];
            for (; i < s.Len; i++) { int w = CodeEditor.Wide(t[s.From + i]) ? cw * 2 : cw; if (e.X < x + w / 2) break; x += w; } return new Point(i, n);
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); if (e.Button == MouseButtons.Left) { a = b = Hit(e); drag = true; Invalidate(); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (!drag) return; b = Hit(e); if (e.Y < 0) bar.Go(bar.Value - ch); else if (e.Y > Height) bar.Go(bar.Value + ch); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.Control && e.KeyCode == Keys.C) Copy(); else if (e.Control && e.KeyCode == Keys.A && segs.Count > 0) { a = Point.Empty; b = new Point(segs[segs.Count - 1].Len, segs.Count - 1); Invalidate(); } }
        void Copy()
        {
            Point p = First, q = Last; if (p == q) return; StringBuilder s = new StringBuilder();
            for (int n = p.Y; n <= q.Y; n++) { Seg g = segs[n]; int f = n == p.Y ? p.X : 0, t = n == q.Y ? q.X : g.Len; if (n > p.Y && g.From == 0) s.Append("\r\n"); s.Append(lines[g.Line], g.From + f, Math.Max(0, t - f)); }
            Put(s.ToString());
        }
    }

    /// <summary>画像の一覧。Pickingのときは、チェックを付けて選ぶ</summary>
    internal sealed class Gallery : Skin
    {
        public sealed class Item { public string Name; public Bitmap Image; public bool Unused, On = true; }
        public readonly List<Item> Items = new List<Item>(); readonly SlimBar bar = new SlimBar(true); readonly ToolTip tip = new ToolTip(); int hot = -1; public bool Picking; public string Empty = "";
        public event Action<string> Opened, MenuWanted; public event Action<string, Point> Moving, Dropped; string grab; Point from; bool moving; 
        public Gallery() { BackColor = Color.White; bar.Dock = DockStyle.Right; Controls.Add(bar); bar.ValueChanged += delegate { Invalidate(); }; SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true); }
        int Cols { get { return Math.Max(1, (Width - bar.Width) / Ui.S(150)); } }
        int CW { get { return Math.Max(20, (Width - bar.Width) / Cols); } }
        static int CH { get { return Ui.S(100); } }
        public void Refill() { hot = -1; Bars(); Invalidate(); }
        void Bars() { bar.Set((Items.Count + Cols - 1) / Cols * CH + Ui.S(4), Math.Max(1, Height), CH); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (bar != null && Width > 20) Bars(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); bar.Go(bar.Value - Math.Sign(e.Delta) * CH); }
        int At(Point p) { int c = p.X / CW, n = (p.Y + bar.Value) / CH * Cols + c; return c < Cols && p.X >= 0 && n >= 0 && n < Items.Count ? n : -1; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (grab != null && e.Button == MouseButtons.Left) { if (!moving && Math.Abs(e.X - from.X) + Math.Abs(e.Y - from.Y) < Ui.S(6)) return; moving = true; if (Moving != null) Moving(grab, PointToScreen(e.Location)); return; }
            int n = At(e.Location); if (n == hot) return; hot = n; Cursor = n < 0 ? Cursors.Default : Cursors.Hand; Invalidate();
            tip.SetToolTip(this, n < 0 || Picking ? "" : Items[n].Name + "（" + Items[n].Image.Width + " x " + Items[n].Image.Height + "）\nコードへ運ぶと click( ) として入ります / 右クリックでメニュー");
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); int n = At(e.Location); if (n < 0) return; if (Picking) { Items[n].On = !Items[n].On; Invalidate(); } else if (e.Button == MouseButtons.Right && MenuWanted != null) MenuWanted(Items[n].Name); else if (e.Button == MouseButtons.Left) { grab = Items[n].Name; from = e.Location; } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); string g = grab; bool m = moving; grab = null; moving = false; if (m && g != null && Dropped != null) Dropped(g, PointToScreen(e.Location)); }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); int n = At(e.Location); if (n >= 0 && !Picking && e.Button == MouseButtons.Left && Opened != null) Opened(Items[n].Name); }
        protected override void Dispose(bool d) { if (d) tip.Dispose(); base.Dispose(d); }
        public static void Fit(Graphics g, Bitmap b, Rectangle r)
        {
            float k = Math.Min(Ui.K, Math.Min(r.Width / (float)b.Width, r.Height / (float)b.Height)), w = b.Width * k, h = b.Height * k; GraphicsState s = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(b, new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h)); g.Restore(s);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Color.White);
            if (Items.Count == 0) { TextRenderer.DrawText(g, Empty, Ui.Small, new Rectangle(Ui.S(8), Ui.S(8), Width - Ui.S(20), Height), Ui.Faint, Ui.Wrap); return; }
            for (int n = 0; n < Items.Count; n++)
            {
                Rectangle c = new Rectangle(n % Cols * CW, n / Cols * CH - bar.Value, CW, CH); if (c.Bottom < 0) continue; if (c.Y > Height) break; Item i = Items[n]; bool on = Picking && i.On;
                Rectangle r = new Rectangle(c.X + Ui.S(4), c.Y + Ui.S(2), c.Width - Ui.S(8), Ui.S(68)); Ui.Box(g, r, Ui.S(10), on || n == hot ? Ui.Tint : Ui.Back, on ? Ui.Blue : n == hot ? Ui.Blue4 : Color.Transparent, Ui.S(on ? 2 : 1));
                Fit(g, i.Image, Rectangle.Inflate(r, -Ui.S(10), -Ui.S(8))); if (Picking) Tick.Draw(g, r.X + Ui.S(7), r.Y + Ui.S(7), i.On);
                int tag = i.Unused ? Ui.Wide("未使用", Ui.Small) + Ui.S(12) : 0; TextRenderer.DrawText(g, i.Name, Ui.Small, new Rectangle(r.X + Ui.S(4), r.Bottom, r.Width - Ui.S(8) - tag, Ui.S(24)), i.Unused ? Ui.Sub : Ui.Ink, Ui.Left);
                if (tag > 0) { Rectangle q = new Rectangle(r.Right - tag, r.Bottom + Ui.S(3), tag, Ui.S(18)); Ui.Box(g, q, q.Height / 2f, Ui.Mix(Color.White, Ui.Yellow4, 0.25), Color.Transparent, 0); TextRenderer.DrawText(g, "未使用", Ui.Small, q, Ui.Amber, Ui.Mid); }
            }
        }
    }

    /// <summary>順番・種類・内容・結果を並べる一覧</summary>
    internal sealed class RowList : Skin
    {
        public sealed class Item { public string Kind, Text, Result = ""; public Color Hue = Ui.Sub; public object Tag; }
        public readonly List<Item> Items = new List<Item>(); readonly SlimBar bar = new SlimBar(true); int sel = -1; public event EventHandler Changed;
        public RowList() { BackColor = Color.White; bar.Dock = DockStyle.Right; Controls.Add(bar); bar.ValueChanged += delegate { Invalidate(); }; SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick, true); TabStop = true; }
        static int RH { get { return Ui.S(44); } }
        public int Index { get { return sel; } set { sel = Math.Max(-1, Math.Min(Items.Count - 1, value)); bar.Set(Items.Count * RH, Math.Max(1, Height), RH); if (sel >= 0) { if (sel * RH < bar.Value) bar.Go(sel * RH); else if ((sel + 1) * RH > bar.Value + Height) bar.Go((sel + 1) * RH - Height); } Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); } }
        public Item Current { get { return sel >= 0 && sel < Items.Count ? Items[sel] : null; } }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); int n = (e.Y + bar.Value) / RH; if (n < Items.Count) Index = n; }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); bar.Go(bar.Value - Math.Sign(e.Delta) * RH); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Up && sel > 0) Index = sel - 1; else if (e.KeyCode == Keys.Down && sel < Items.Count - 1) Index = sel + 1; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Color.White); int w = Width - bar.Width, res = Ui.S(230);
            for (int n = 0; n < Items.Count; n++)
            {
                int y = n * RH - bar.Value; if (y + RH < 0) continue; if (y > Height) break; Item i = Items[n]; if (n == sel) Ui.Box(g, new RectangleF(0, y + Ui.S(2), w, RH - Ui.S(4)), Ui.S(10), Ui.Tint, Color.Transparent, 0);
                TextRenderer.DrawText(g, (n + 1).ToString(), Ui.Bold, new Rectangle(0, y, Ui.S(36), RH), Ui.Sub, Ui.Mid); int k = i.Kind == null ? 0 : Ui.Wide(i.Kind, Ui.Small) + Ui.S(18); if (k == 0) { TextRenderer.DrawText(g, i.Text, Ui.Body, new Rectangle(Ui.S(40), y, w - Ui.S(44), RH), Ui.Ink, Ui.Left); continue; } Color c = i.Kind == "画像" ? Ui.Amber : i.Kind.StartsWith("UI") ? Ui.Green : Ui.Blue;
                Rectangle q = new Rectangle(Ui.S(38), y + (RH - Ui.S(24)) / 2, k, Ui.S(24)); Ui.Box(g, q, q.Height / 2f, n == sel ? Color.White : Ui.Mix(Color.White, c, 0.1), Color.Transparent, 0); TextRenderer.DrawText(g, i.Kind, Ui.Small, q, c, Ui.Mid);
                int x = Ui.S(38 + 122), r = i.Result.Length > 0 ? res : 0; TextRenderer.DrawText(g, i.Text, Ui.Body, new Rectangle(x, y, w - x - r - Ui.S(12), RH), Ui.Ink, Ui.Left); if (r > 0) TextRenderer.DrawText(g, i.Result, Ui.Small, new Rectangle(w - r, y, r - Ui.S(10), RH), i.Hue, Ui.Left);
            }
        }
    }

    /// <summary>一番下の帯。左に今の状態、右に止め方・カーソル位置・版</summary>
    internal sealed class StatusBar : Skin
    {
        string state = "準備完了", place = ""; Color hue = Ui.Green4;
        public StatusBar() { Height = Ui.S(32); SetStyle(ControlStyles.Selectable, false); }
        public void State(string s, Color c) { state = s; hue = c; AccessibleName = s; Invalidate(); }
        public string Place { set { if (place == value) return; place = value; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; int x = Ui.S(18); Ui.Dot(g, x + Ui.S(4), Height / 2f, Ui.S(4), hue); TextRenderer.DrawText(g, state, Ui.Small, new Rectangle(x + Ui.S(16), 0, Width / 2, Height), Ui.Ink, Ui.Left);
            int r = Width - Ui.S(18); r = Put(g, App.Version, r, Ui.Sub); r = Put(g, place, r, Ui.Sub);
            for (int i = 2; i >= 0; i--)
            {
                string k = new string[] { "Shift", "Alt", "C" }[i]; int w = Ui.Wide(k, Ui.Small) + Ui.S(12); r -= w; Rectangle q = new Rectangle(r, (Height - Ui.S(20)) / 2, w, Ui.S(20)); Ui.Box(g, q, Ui.S(5), Color.White, Ui.Line, Math.Max(1, Ui.K)); TextRenderer.DrawText(g, k, Ui.Small, q, Ui.Ink, Ui.Mid);
                if (i > 0) { r -= Ui.S(14); TextRenderer.DrawText(g, "+", Ui.Small, new Rectangle(r, 0, Ui.S(14), Height), Ui.Sub, Ui.Mid); }
            }
            Put(g, "実行中の停止", r - Ui.S(8), Ui.Sub);
        }
        int Put(Graphics g, string s, int right, Color c) { int w = Ui.Wide(s, Ui.Small); TextRenderer.DrawText(g, s, Ui.Small, new Rectangle(right - w, 0, w + Ui.S(4), Height), c, Ui.Left); return right - w - Ui.S(20); }
    }
}
