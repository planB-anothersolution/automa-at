using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>左のコマンド一覧。つかんでコードへ運ぶか、ダブルクリックで入れる</summary>
    internal sealed class Palette : Panel
    {
        readonly Field box = new Field("", false); readonly Label say = new Label(); readonly CmdList list = new CmdList(); readonly Pill mic; Phrase phrase;
        public event Action<Cmd, Phrase> Chosen; public event Action<Cmd, Point> Moving; public event Action<Cmd, Point> Dropped; public event Action Canceled, Voice;
        public Palette(ToolTip tip)
        {
            BackColor = Color.White; mic = new Pill("", "mic", Look.Plain, Ui.Blue); mic.TabStop = false; mic.AccessibleName = "音声で入れる"; tip.SetToolTip(mic, "音声で入れる（Windowsの音声入力 Win+H を使います）\n例：「3行目の下に5秒待つを入れて」→ Enter");
            say.UseMnemonic = false; say.Font = Ui.Small; say.ForeColor = Ui.Sub; say.BackColor = Color.White; say.AutoEllipsis = true; box.Box.AccessibleName = "コマンドを探す"; tip.SetToolTip(box.Box, "名前で探すか、「3行目の下に5秒待つを入れて」のように書いて Enter");
            Controls.Add(box); Controls.Add(mic); Controls.Add(say); Controls.Add(list); list.Tip = tip; Hint(); Ui.Cue(box.Box, "探す・言葉で入れる");
            box.Box.TextChanged += delegate { Find(); }; mic.Click += delegate { box.Box.Focus(); box.Box.SelectAll(); if (Voice != null) Voice(); };
            box.Box.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; Take(list.Current); }
                else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) { list.Step(e.KeyCode == Keys.Down ? 1 : -1); Hint(); e.Handled = true; }
                else if (e.KeyCode == Keys.Escape) { box.Box.Clear(); e.Handled = e.SuppressKeyPress = true; }
            };
            list.Chosen += Take; list.Moving += delegate(Cmd c, Point p) { if (Moving != null) Moving(c, p); }; list.Dropped += delegate(Cmd c, Point p) { if (Dropped != null) Dropped(c, p); }; list.Canceled += delegate { if (Canceled != null) Canceled(); };
        }
        public void FocusBox() { box.Box.Focus(); box.Box.SelectAll(); }
        void Take(Cmd c) { if (c == null) return; Phrase p = phrase; if (Chosen != null) Chosen(c, p); if (box.Box.TextLength > 0) box.Box.Clear(); }
        void Find()
        {
            string s = box.Box.Text.Trim(); if (s.Length == 0) { phrase = null; list.Show_(null); }
            else { phrase = Phrase.Parse(s); List<Cmd> r = Cmd.Search(phrase.Rest.Length > 0 ? phrase.Rest : phrase.Seconds != null ? "待つ" : s); if (r.Count == 0) r = Cmd.Search(s); list.Show_(r); }
            Hint();
        }
        void Hint()
        {
            Cmd c = list.Current; if (box.Box.Text.Trim().Length == 0) say.Text = "つかんでコードへ運びます"; else if (c == null) say.Text = "見つかりません。言い方を変えてください";
            else { Phrase p = phrase; string at = p.Line > 0 ? p.Line + "行目の" + (p.Above ? "上" : "下") + "に " : p.First ? "最初に " : p.Last ? "最後に " : ""; say.Text = "Enterで： " + at + "「" + c.Name + "」" + (p.Seconds != null ? " " + p.Seconds + "秒" : "") + (p.Count != null ? " " + p.Count + "回" : "") + (p.Text != null ? " " + p.Text : ""); }
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e); if (list == null || Width < 40) return; int h = Ui.S(36); mic.Location = new Point(Width - mic.Width, (h - mic.Height) / 2); box.SetBounds(0, 0, Width - mic.Width - Ui.S(4), h); say.SetBounds(Ui.S(4), h + Ui.S(4), Width - Ui.S(8), Ui.S(20)); list.SetBounds(0, h + Ui.S(28), Width, Math.Max(10, Height - h - Ui.S(28)));
        }
    }

    internal sealed class CmdList : Skin
    {
        sealed class Row { public string Group; public Cmd Cmd; public int Y; }
        readonly List<Row> rows = new List<Row>(); readonly HashSet<string> shut = new HashSet<string>(new string[] { "データ", "ブラウザ", "アプリ・窓" }); readonly SlimBar bar = new SlimBar(true); List<Cmd> only; int hot = -1, sel = -1, tall; Point from; Cmd grab; bool moving; string told = "";
        public ToolTip Tip; public event Action<Cmd> Chosen; public event Action<Cmd, Point> Moving; public event Action<Cmd, Point> Dropped; public event Action Canceled;
        public CmdList() { BackColor = Color.White; bar.Dock = DockStyle.Right; Controls.Add(bar); bar.ValueChanged += delegate { Invalidate(); }; SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick | ControlStyles.StandardClick, true); Fill(); }
        static int RH { get { return Ui.S(32); } }
        public Cmd Current { get { return sel >= 0 && sel < rows.Count ? rows[sel].Cmd : null; } }
        public void Show_(List<Cmd> r) { only = r; Fill(); sel = only != null && rows.Count > 0 ? 0 : -1; bar.Go(0); }
        public void Step(int d) { int n = sel + d; while (n >= 0 && n < rows.Count && rows[n].Cmd == null) n += d; if (n < 0 || n >= rows.Count) return; sel = n; if (rows[n].Y < bar.Value) bar.Go(rows[n].Y); else if (rows[n].Y + RH > bar.Value + Height) bar.Go(rows[n].Y + RH - Height); Invalidate(); }
        void Add(string g, Cmd c) { Row r = new Row(); r.Group = g; r.Cmd = c; r.Y = tall; rows.Add(r); tall += RH; }
        void Fill()
        {
            rows.Clear(); tall = 0; hot = -1;
            if (only != null) foreach (Cmd c in only) Add(null, c); else foreach (string g in Cmd.Groups) { Add(g, null); if (!shut.Contains(g)) foreach (Cmd c in Cmd.All) if (c.Group == g) Add(null, c); }
            bar.Set(tall + Ui.S(4), Math.Max(1, Height), RH); Invalidate();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (bar != null && Width > 20) bar.Set(tall + Ui.S(4), Math.Max(1, Height), RH); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); bar.Go(bar.Value - Math.Sign(e.Delta) * RH * 2); }
        int At(Point p) { int n = (p.Y + bar.Value) / RH; return p.Y >= 0 && p.X >= 0 && p.X < Width - bar.Width && n < rows.Count ? n : -1; }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus(); int n = At(e.Location); if (n < 0 || e.Button != MouseButtons.Left) { if (moving) Stop(); return; }
            if (rows[n].Cmd == null) { string g = rows[n].Group; if (!shut.Remove(g)) shut.Add(g); Fill(); return; }
            sel = n; grab = rows[n].Cmd; from = e.Location; Invalidate();
        }
        void Stop() { grab = null; moving = false; Capture = false; Cursor = Cursors.Default; if (Canceled != null) Canceled(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (grab != null && e.Button == MouseButtons.Left)
            {
                if (!moving && Math.Abs(e.X - from.X) + Math.Abs(e.Y - from.Y) < Ui.S(6)) return; if (!moving) { moving = true; if (Tip != null) Tip.Hide(this); }
                Cursor = Cursors.Hand; if (Moving != null) Moving(grab, PointToScreen(e.Location)); return;
            }
            int n = At(e.Location); if (n == hot) return; hot = n; Cursor = n < 0 ? Cursors.Default : Cursors.Hand; Invalidate();
            string t = n < 0 || rows[n].Cmd == null ? "" : rows[n].Cmd.Help + "\n\n" + Plain(rows[n].Cmd); if (Tip != null && t != told) { told = t; Tip.SetToolTip(this, t); }
        }
        static string Plain(Cmd c) { return string.Join("\n", c.Lines(delegate { return "目印.png"; }, null)).Replace("\u0001", "").Replace("\u0002", ""); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Cmd c = grab; bool m = moving; grab = null; moving = false; Cursor = Cursors.Default; if (m && c != null && Dropped != null) Dropped(c, PointToScreen(e.Location)); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture && moving && (MouseButtons & MouseButtons.Left) != 0) Stop(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); int n = At(e.Location); if (n >= 0 && rows[n].Cmd != null && e.Button == MouseButtons.Left) { grab = null; if (Chosen != null) Chosen(rows[n].Cmd); } }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || k == Keys.Enter || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Escape && moving) Stop(); else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) Step(e.KeyCode == Keys.Down ? 1 : -1); else if (e.KeyCode == Keys.Enter && Current != null && Chosen != null) Chosen(Current); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Color.White); int w = Width - bar.Width;
            for (int n = 0; n < rows.Count; n++)
            {
                Row r = rows[n]; int y = r.Y - bar.Value; if (y + RH < 0) continue; if (y > Height) break;
                if (n == hot || (n == sel && r.Cmd != null)) Ui.Box(g, new RectangleF(0, y + 1, w, RH - 2), Ui.S(9), n == sel && r.Cmd != null ? Ui.Tint : Ui.Soft, Color.Transparent, 0);
                if (r.Cmd == null) { Ui.Icon(g, shut.Contains(r.Group) ? "right" : "fold", Ui.S(6), y + (RH - Ui.S(14)) / 2f, Ui.S(14), Ui.Sub); TextRenderer.DrawText(g, r.Group, Ui.Bold, new Rectangle(Ui.S(26), y, w - Ui.S(26), RH), Ui.Ink, Ui.Left); continue; }
                int x = Ui.S(only == null ? 22 : 8); Ui.Icon(g, r.Cmd.Icon, x, y + (RH - Ui.S(17)) / 2f, Ui.S(17), Cmd.Hue(r.Cmd.Group)); TextRenderer.DrawText(g, r.Cmd.Name, Ui.Body, new Rectangle(x + Ui.S(26), y, w - x - Ui.S(28), RH), Ui.Ink, Ui.Left);
            }
        }
    }
}
