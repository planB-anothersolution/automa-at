using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>画像の「押す位置」と「一致のきびしさ」を目で見て決める</summary>
    internal sealed class PatternDialog : Sheet
    {
        /// <summary>「今の画面で試す」を押すと一度閉じて開き直すので、その間の状態を持つ</summary>
        public sealed class State
        {
            public PatternExpr Expr; public Bitmap Image; public Bitmap Screen; public List<Hit> Hits; public Point? Where; public bool HasClue;
        }
        readonly State st; readonly Canvas canvas; readonly Stepper dx = new Stepper(-5000, 5000), dy = new Stepper(-5000, 5000);
        readonly Slider sim = new Slider(50, 99); readonly Label simText, result; bool sync;

        public PatternDialog(State s) : base(s.Expr.Name + " の押す位置", 720, 600)
        {
            st = s; if (s.Where != null) { StartPosition = FormStartPosition.Manual; Location = s.Where.Value; }
            // 上：この画像への操作　中：絵　下：調整　最下段：試す／決定
            Pill again = Act("撮り直す", "capture", Look.Line, DialogResult.Retry), ren = Act("名前を変える", "edit", Look.Line, DialogResult.No), clue = Act("手がかり", "list", Look.Line, DialogResult.Abort); clue.Enabled = s.HasClue;
            int x = M; foreach (Pill p in new Pill[] { again, ren, clue }) { p.Location = new Point(x, Ui.S(16)); Controls.Add(p); x += p.Width + Ui.S(8); }
            int w = ClientSize.Width - M * 2; canvas = new Canvas(this); canvas.SetBounds(M, Ui.S(62), w, Ui.S(300)); Controls.Add(canvas);
            result = Say("", M, Ui.S(370), w, Ui.Sub); result.Height = Ui.S(24); result.AutoEllipsis = true;
            int y = Ui.S(404), ly = y + Ui.S(8); Label l1 = Say("中心からのずれ", M, ly, Ui.S(120), Ui.Ink); x = M + Ui.S(124); Say("X", x, ly, Ui.S(16), Ui.Sub); dx.Location = new Point(x + Ui.S(18), y); x = dx.Right + Ui.S(16); Say("Y", x, ly, Ui.S(16), Ui.Sub); dy.Location = new Point(x + Ui.S(18), y);
            Pill mid = new Pill("中央に戻す", "center", Look.Plain, Ui.Blue); mid.Location = new Point(dy.Right + Ui.S(10), y + Ui.S(1)); mid.Click += delegate { SetOffset(0, 0); };
            y = Ui.S(452); Say("一致のきびしさ", M, y + Ui.S(6), Ui.S(120), Ui.Ink); sim.SetBounds(M + Ui.S(124), y, Ui.S(300), Ui.S(32)); simText = Say("", M + Ui.S(436), y + Ui.S(6), Ui.S(160), Ui.Ink); simText.Font = Ui.Bold; simText.Height = Ui.S(24);
            Controls.Add(dx); Controls.Add(dy); Controls.Add(mid); Controls.Add(sim);
            if (s.Expr.UiName != null)
            {
                string n = s.Expr.UiName, shown = n.Substring(1, n.Length - 2); Tick ui = new Tick("画像で見つからないときは、部品名「" + (shown.Length > 24 ? shown.Substring(0, 24) + "…" : shown) + "」でも探す"); ui.Checked = true; ui.SetBounds(M, Ui.S(494), w, Ui.S(28)); Controls.Add(ui);
                FormClosing += delegate { if (DialogResult != DialogResult.Cancel) s.Expr.UiName = ui.Checked ? n : null; };
            }
            Pill test = Act("今の画面で試す", "target", Look.Tonal, DialogResult.Yes), ok = Act("OK", null, Look.Fill, DialogResult.OK), no = Act("キャンセル", null, Look.Line, DialogResult.Cancel); Foot(new Pill[] { test }, new Pill[] { no, ok }); AcceptButton = ok; CancelButton = no; ActiveControl = ok;

            sync = true; dx.Value = Clamp(s.Expr.Dx); dy.Value = Clamp(s.Expr.Dy);
            sim.Value = Math.Max(50, Math.Min(99, (int)Math.Round((s.Expr.Similar ?? 0.7) * 100))); sync = false;
            EventHandler moved = delegate { if (!sync) { st.Expr.Dx = dx.Value; st.Expr.Dy = dy.Value; canvas.Invalidate(); } };
            dx.ValueChanged += moved; dy.ValueChanged += moved;
            sim.ValueChanged += delegate { if (!sync) { st.Expr.Similar = sim.Value / 100.0; Explain(); canvas.Invalidate(); } };
            FormClosing += delegate { st.Where = Location; };
            Explain();
        }
        static int Clamp(int v) { return Math.Max(-5000, Math.Min(5000, v)); }
        internal void SetOffset(int x, int y) { sync = true; dx.Value = Clamp(x); dy.Value = Clamp(y); sync = false; st.Expr.Dx = dx.Value; st.Expr.Dy = dy.Value; canvas.Invalidate(); }

        double Need { get { return st.Expr.Similar ?? 0.7; } }
        void Explain()
        {
            simText.Text = Need.ToString("0.00") + (st.Expr.Similar == null ? "（既定値）" : "");
            if (st.Hits == null) { result.ForeColor = Ui.Sub; result.Text = "絵の上をクリックすると、押す場所を変えられます（画像の外も選べます）。"; return; }
            int n = 0; foreach (Hit h in st.Hits) if (h.Score >= Need) n++;
            string top = st.Hits.Count == 0 ? "似たものもありません" : "1位 " + st.Hits[0].Score.ToString("0.000") + (st.Hits.Count > 1 ? " / 2位 " + st.Hits[1].Score.ToString("0.000") : " / 2位なし");
            result.ForeColor = n == 1 ? Ui.Green : Ui.Red;
            result.Text = (n == 1 ? "OK：1か所だけ見つかりました" : n == 0 ? "見つかりません" : "注意：" + n + " か所見つかりました。押し間違えるおそれがあります") + "（" + top + "）";
        }

        /// <summary>画像、または見つかった場所の周りを拡大表示する</summary>
        sealed class Canvas : Control
        {
            readonly PatternDialog d; bool drag;
            public Canvas(PatternDialog p) { d = p; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); Cursor = Cursors.Cross; BackColor = Ui.Back; }
            Hit Best { get { return d.st.Hits != null && d.st.Hits.Count > 0 && d.st.Hits[0].Score >= d.Need ? d.st.Hits[0] : null; } }
            float Zoom
            {
                get
                {
                    float w = d.st.Image.Width, h = d.st.Image.Height, room = Best != null ? 2.4f : 1.5f; // 周りを見せるときは引く
                    return Math.Max(0.1f, Math.Min(4f * Ui.K, Math.Min(Width / (w * room), Height / (h * room))));
                }
            }
            // 画像の中心（切り捨てでなく実行時と同じ W/2 の整数）をキャンバス中央に置く
            float OX { get { return Width / 2f - (d.st.Image.Width / 2) * Zoom; } }
            float OY { get { return Height / 2f - (d.st.Image.Height / 2) * Zoom; } }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.Clear(Color.White); using (GraphicsPath c = Ui.Round(ClientRectangle, Ui.S(12))) g.SetClip(c); g.Clear(BackColor); float z = Zoom; Hit b = Best;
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
                Ui.Box(g, new RectangleF(box.X - Ui.S(3), box.Y - Ui.S(3), box.Width + Ui.S(6), box.Height + Ui.S(6)), Ui.S(4), Color.Transparent, Ui.Blue4, Ui.S(2));
                float cx = Width / 2f + (d.st.Expr.Dx + 0.5f) * z, cy = Height / 2f + (d.st.Expr.Dy + 0.5f) * z;
                if (ClientRectangle.Contains((int)cx, (int)cy)) CodeEditor.Cross(g, cx, cy, Ui.S(11));
                else TextRenderer.DrawText(g, "押す位置は表示範囲の外です", Font, new Point(8, 8), Ui.Red);
            }
            void Pick(MouseEventArgs e) { d.SetOffset((int)Math.Floor((e.X - Width / 2f) / Zoom), (int)Math.Floor((e.Y - Height / 2f) / Zoom)); }
            protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { drag = true; Pick(e); } }
            protected override void OnMouseMove(MouseEventArgs e) { if (drag) Pick(e); }
            protected override void OnMouseUp(MouseEventArgs e) { drag = false; }
        }
    }
}
