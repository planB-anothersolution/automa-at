using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>画像の「押す位置」と「一致のきびしさ」を目で見て決める</summary>
    internal sealed class PatternDialog : Form
    {
        /// <summary>「今の画面で試す」を押すと一度閉じて開き直すので、その間の状態を持つ</summary>
        public sealed class State
        {
            public PatternExpr Expr; public Bitmap Image; public Bitmap Screen; public List<Hit> Hits; public Point? Where; public bool HasClue;
        }
        readonly State st; readonly Canvas canvas; readonly NumericUpDown dx = new NumericUpDown(), dy = new NumericUpDown();
        readonly TrackBar sim = new TrackBar(); readonly Label simText = new Label(), result = new Label(); bool sync;

        public PatternDialog(State s, Font font)
        {
            st = s; Font = font; Text = s.Expr.Name + " の押す位置"; AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(660, 590); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            if (s.Where == null) StartPosition = FormStartPosition.CenterParent; else { StartPosition = FormStartPosition.Manual; Location = s.Where.Value; }

            Label help = new Label(); help.Text = "押したい場所をクリックしてください（画像の外も選べます）"; help.SetBounds(12, 10, 636, 22);
            canvas = new Canvas(this); canvas.SetBounds(12, 34, 636, 330);
            result.SetBounds(12, 370, 636, 42);
            Label l1 = new Label(); l1.Text = "中心からのずれ  X"; l1.SetBounds(12, 422, 125, 22); dx.SetBounds(140, 419, 70, 26);
            Label l2 = new Label(); l2.Text = "Y"; l2.SetBounds(220, 422, 18, 22); dy.SetBounds(240, 419, 70, 26);
            Button mid = Btn("中央に戻す", 322, 417, 100); mid.Click += delegate { SetOffset(0, 0); };
            Label l3 = new Label(); l3.Text = "一致のきびしさ"; l3.SetBounds(12, 466, 125, 22);
            sim.Minimum = 50; sim.Maximum = 99; sim.TickFrequency = 5; sim.SetBounds(135, 458, 290, 40); simText.SetBounds(430, 466, 220, 22);
            foreach (NumericUpDown n in new NumericUpDown[] { dx, dy }) { n.Minimum = -5000; n.Maximum = 5000; }
            CheckBox ui = new CheckBox(); ui.SetBounds(12, 502, 636, 26); ui.Visible = s.Expr.UiName != null; ui.Checked = true;
            if (ui.Visible) { string n = s.Expr.UiName, shown = n.Substring(1, n.Length - 2); ui.Text = "画像で見つからないときは、部品名「" + (shown.Length > 24 ? shown.Substring(0, 24) + "…" : shown) + "」でも探す"; ui.UseMnemonic = false; FormClosing += delegate { if (DialogResult != DialogResult.Cancel) s.Expr.UiName = ui.Checked ? n : null; }; }
            Button test = Btn("今の画面で試す", 12, 544, 130); test.DialogResult = DialogResult.Yes;
            Button again = Btn("撮り直す", 150, 544, 100); again.DialogResult = DialogResult.Retry;
            Button ren = Btn("名前を変える", 258, 544, 120); ren.DialogResult = DialogResult.No;
            Button clue = Btn("手がかり", 384, 544, 66); clue.DialogResult = DialogResult.Abort; clue.Enabled = s.HasClue;
            Button ok = Btn("OK", 452, 544, 94); ok.DialogResult = DialogResult.OK; Button no = Btn("やめる", 554, 544, 94); no.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { help, canvas, result, l1, dx, l2, dy, mid, l3, sim, simText, ui, test, again, ren, clue, ok, no }); AcceptButton = ok; CancelButton = no;

            sync = true; dx.Value = Clamp(s.Expr.Dx); dy.Value = Clamp(s.Expr.Dy);
            sim.Value = Math.Max(50, Math.Min(99, (int)Math.Round((s.Expr.Similar ?? 0.7) * 100))); sync = false;
            EventHandler moved = delegate { if (!sync) { st.Expr.Dx = (int)dx.Value; st.Expr.Dy = (int)dy.Value; canvas.Invalidate(); } };
            dx.ValueChanged += moved; dy.ValueChanged += moved;
            sim.ValueChanged += delegate { if (!sync) { st.Expr.Similar = sim.Value / 100.0; Explain(); canvas.Invalidate(); } };
            FormClosing += delegate { st.Where = Location; };
            Explain();
        }
        Button Btn(string t, int x, int y, int w) { Button b = new Button(); b.Text = t; b.SetBounds(x, y, w, 32); return b; }
        static decimal Clamp(int v) { return Math.Max(-5000, Math.Min(5000, v)); }
        internal void SetOffset(int x, int y) { sync = true; dx.Value = Clamp(x); dy.Value = Clamp(y); sync = false; st.Expr.Dx = (int)dx.Value; st.Expr.Dy = (int)dy.Value; canvas.Invalidate(); }

        double Need { get { return st.Expr.Similar ?? 0.7; } }
        void Explain()
        {
            simText.Text = Need.ToString("0.00") + (st.Expr.Similar == null ? "（既定値）" : "");
            if (st.Hits == null) { result.ForeColor = Color.DimGray; result.Text = "「今の画面で試す」を押すと、実際の画面での見つかり方と周りの様子を確認できます。"; return; }
            int n = 0; foreach (Hit h in st.Hits) if (h.Score >= Need) n++;
            string top = st.Hits.Count == 0 ? "似たものもありません" : "1位 " + st.Hits[0].Score.ToString("0.000") + (st.Hits.Count > 1 ? " / 2位 " + st.Hits[1].Score.ToString("0.000") : " / 2位なし");
            result.ForeColor = n == 1 ? Color.SeaGreen : Color.Firebrick;
            result.Text = (n == 1 ? "OK：1か所だけ見つかりました" : n == 0 ? "見つかりません" : "注意：" + n + " か所見つかりました。押し間違えるおそれがあります") + "（" + top + "）";
        }

        /// <summary>画像、または見つかった場所の周りを拡大表示する</summary>
        sealed class Canvas : Control
        {
            readonly PatternDialog d; bool drag;
            public Canvas(PatternDialog p) { d = p; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); Cursor = Cursors.Cross; BackColor = Color.FromArgb(235, 237, 240); }
            Hit Best { get { return d.st.Hits != null && d.st.Hits.Count > 0 && d.st.Hits[0].Score >= d.Need ? d.st.Hits[0] : null; } }
            float Zoom
            {
                get
                {
                    float w = d.st.Image.Width, h = d.st.Image.Height, room = Best != null ? 2.4f : 1.5f; // 周りを見せるときは引く
                    return Math.Max(0.1f, Math.Min(4f, Math.Min(Width / (w * room), Height / (h * room))));
                }
            }
            // 画像の中心（切り捨てでなく実行時と同じ W/2 の整数）をキャンバス中央に置く
            float OX { get { return Width / 2f - (d.st.Image.Width / 2) * Zoom; } }
            float OY { get { return Height / 2f - (d.st.Image.Height / 2) * Zoom; } }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.Clear(BackColor); float z = Zoom; Hit b = Best;
                g.InterpolationMode = z >= 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.Half;
                RectangleF box = new RectangleF(OX, OY, d.st.Image.Width * z, d.st.Image.Height * z);
                if (b != null)
                {
                    // 必要な部分だけを切り出して描く
                    int x0 = (int)Math.Floor(b.X - OX / z), y0 = (int)Math.Floor(b.Y - OY / z), x1 = (int)Math.Ceiling(b.X + (Width - OX) / z), y1 = (int)Math.Ceiling(b.Y + (Height - OY) / z);
                    Rectangle src = Rectangle.Intersect(Rectangle.FromLTRB(x0, y0, x1, y1), new Rectangle(0, 0, d.st.Screen.Width, d.st.Screen.Height));
                    g.DrawImage(d.st.Screen, new RectangleF(OX + (src.X - b.X) * z, OY + (src.Y - b.Y) * z, src.Width * z, src.Height * z), src, GraphicsUnit.Pixel);
                }
                else g.DrawImage(d.st.Image, box, new RectangleF(0, 0, d.st.Image.Width, d.st.Image.Height), GraphicsUnit.Pixel);
                using (Pen p = new Pen(Color.DarkOrange, 2)) g.DrawRectangle(p, box.X - 1, box.Y - 1, box.Width + 2, box.Height + 2);
                float cx = Width / 2f + (d.st.Expr.Dx + 0.5f) * z, cy = Height / 2f + (d.st.Expr.Dy + 0.5f) * z;
                if (ClientRectangle.Contains((int)cx, (int)cy)) CodeEditor.Cross(g, cx, cy, 11);
                else TextRenderer.DrawText(g, "押す位置は表示範囲の外です", Font, new Point(8, 8), Color.Firebrick);
            }
            void Pick(MouseEventArgs e) { d.SetOffset((int)Math.Floor((e.X - Width / 2f) / Zoom), (int)Math.Floor((e.Y - Height / 2f) / Zoom)); }
            protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { drag = true; Pick(e); } }
            protected override void OnMouseMove(MouseEventArgs e) { if (drag) Pick(e); }
            protected override void OnMouseUp(MouseEventArgs e) { drag = false; }
        }
    }
}
