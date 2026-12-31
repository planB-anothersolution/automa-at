using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>フローの配置と描画。画面にも、書き出す画像にも同じものを使う</summary>
    internal sealed class FlowChart
    {
        public sealed class Shape { public FlowNode Node; public RectangleF R; public string Cap; public bool Round; }
        public sealed class Frame { public FlowNode Node; public RectangleF R; public float Head; public float Split; public string Second; }
        public sealed class Path { public PointF[] P; public bool Arrow; public Color C; }
        public sealed class Tag { public PointF At; public string Text; public Color C; }
        public sealed class Spot { public float X, Y; public int Line, Indent, Pass = -1; }
        sealed class Size_ { public float W, H, Ax; public bool Stops; }

        public readonly List<Shape> Shapes = new List<Shape>(); public readonly List<Frame> Frames = new List<Frame>(); public readonly List<Path> Paths = new List<Path>(); public readonly List<Tag> Tags = new List<Tag>(); public readonly List<Spot> Spots = new List<Spot>();
        public float Width, Height; public readonly Flow Flow; readonly Dictionary<string, Bitmap> pics; static readonly Graphics g = Graphics.FromImage(new Bitmap(1, 1)); /* 大きさを測る用 */ readonly Dictionary<object, Size_> size = new Dictionary<object, Size_>();
        static readonly StringFormat Fmt = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoClip, Trimming = StringTrimming.None }, Mid = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoClip, Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        static float S(double n) { return (float)(n * Ui.K); }
        static readonly Color Wire = Color.FromArgb(128, 134, 139);
        static float CardW { get { return S(290); } }
        static float Gap { get { return S(30); } }

        public FlowChart(Flow f, Dictionary<string, Bitmap> pictures)
        {
            Flow = f; pics = pictures; 
            {
                float x = S(40), y = S(30); y = Chart("はじめ", "おわり", f.Main, x, y); foreach (FlowNode n in f.Subs) y = Chart(n.Title, "もとへ戻る", n.Body, x, y + S(50)); Height = y + S(30); Width += S(40);
            }
        }
        float Chart(string a, string b, FlowSeq s, float x, float y)
        {
            Size_ z = Seq(s); float w = Math.Max(S(120), Text(a, Ui.Bold, 9999).Width + S(48)), ax = x + Math.Max(z.Ax, w / 2), h = S(38); Cap(a, ax, y, w, h); y += h;
            Place(s, ax - z.Ax, y, true); y += z.H; if (!z.Stops) { Cap(b, ax, y, Math.Max(S(120), Text(b, Ui.Bold, 9999).Width + S(48)), h); y += h; }
            Width = Math.Max(Width, Math.Max(ax - z.Ax + z.W, ax + w / 2)); return y;
        }
        void Cap(string t, float ax, float y, float w, float h) { Shape s = new Shape(); s.Cap = t; s.Round = true; s.R = new RectangleF(ax - w / 2, y, w, h); Shapes.Add(s); }
        SizeF Text(string t, Font f, float w) { SizeF z = g.MeasureString(t, f, new SizeF(w, 99999), Fmt); return new SizeF(z.Width + 1, z.Height); }

        // ---- 大きさ ----
        List<Bitmap> Pics(FlowNode n) { List<Bitmap> r = new List<Bitmap>(); foreach (string i in n.Images) { Bitmap b; if (pics.TryGetValue(i, out b) && r.Count < 3) r.Add(b); } return r; }
        static SizeF Fit(Bitmap b, float w, float h) { float k = Math.Min(Ui.K, Math.Min(w / b.Width, h / b.Height)); return new SizeF(b.Width * k, b.Height * k); }
        float PicsH(FlowNode n, float w) { float h = 0; foreach (Bitmap b in Pics(n)) h = Math.Max(h, Fit(b, w / Pics(n).Count, S(46)).Height); return h > 0 ? h + S(8) : 0; }
        static float InW(FlowNode n) { return n.Kind == FlowKind.If ? S(176) : CardW - S(56); }
        float NoteH(FlowNode n, float w) { return n.Note.Length == 0 ? 0 : Text(n.Note, Ui.Small, w).Height + S(4); }
        Font Face(FlowNode n) { return n.Raw ? Mono : Ui.Body; }
        static readonly Font Mono = Ui.Mono(12.5f);
        float InH(FlowNode n) { float w = InW(n); return NoteH(n, w) + Text(n.Title, Face(n), w).Height + PicsH(n, w); }
        static bool Has(FlowSeq s) { return s != null && s.Items.Count > 0; }

        Size_ Seq(FlowSeq s)
        {
            Size_ z; if (size.TryGetValue(s, out z)) return z; z = new Size_(); size[s] = z; float l = 0, r = 0, h = 0; bool stop = false;
            foreach (FlowNode n in s.Items) { Size_ q = Node(n); l = Math.Max(l, q.Ax); r = Math.Max(r, q.W - q.Ax); h += Gap + q.H; stop = q.Stops; }
            if (s.Items.Count == 0) { l = r = S(40); h = S(24); } z.Ax = l; z.W = l + r; z.H = h + (stop ? 0 : Gap); z.Stops = stop; return z;
        }
        float DiaH(FlowNode n) { return Math.Max(S(84), InH(n) / 0.46f); } // ひし形：幅の55%と高さの46%に文字が収まる
        Size_ Node(FlowNode n)
        {
            Size_ z; if (size.TryGetValue(n, out z)) return z; z = new Size_(); size[n] = z;
            if (n.Kind == FlowKind.Step) { z.W = CardW; z.Ax = z.W / 2; z.H = Math.Max(S(46), InH(n) + S(22)); }
            else if (n.Kind == FlowKind.End) { z.W = CardW; z.Ax = z.W / 2; z.H = Math.Max(S(40), InH(n) + S(18)); z.Stops = true; }
            else if (n.Kind == FlowKind.If)
            {
                Size_ a = Seq(n.Body), b = n.Other == null ? null : Seq(n.Other); float half = S(320) / 2; z.Ax = Math.Max(half, a.Ax); float right = Math.Max(half + S(24), a.W - a.Ax + S(28));
                bool yes = !a.Stops, no = b == null || !b.Stops; z.Stops = !yes && !no; z.H = DiaH(n) + Math.Max(a.H + (a.Stops ? S(16) : 0), b == null ? S(24) : b.H + (b.Stops ? S(16) : 0)) + (z.Stops ? 0 : S(16)); z.W = z.Ax + right + (b == null || b.W == 0 ? S(10) : b.W);
            }
            else
            {
                Size_ a = Seq(n.Body); float pad = S(30), title = Text(n.Title, Ui.Bold, S(420)).Width + S(70); float inner = a.W, ax = a.Ax; Size_ b = n.Other == null ? null : Seq(n.Other); if (b != null) { float l = Math.Max(ax, b.Ax); inner = l + Math.Max(a.W - a.Ax, b.W - b.Ax); ax = l; }
                z.Ax = ax + pad; z.W = Math.Max(inner + pad * 2, title); z.H = Head(n) + a.H + S(16) + (b == null ? 0 : S(34) + b.H); 
            }
            return z;
        }
        float Head(FlowNode n) { return Text(n.Title, n.Raw ? Mono : Ui.Bold, S(420)).Height + (n.Note.Length > 0 ? Text(n.Note, Ui.Small, S(420)).Height + S(3) : 0) + S(18); }

        // ---- 置く ----
        void Line(Color c, bool arrow, params float[] v) { Path p = new Path(); p.C = c; p.Arrow = arrow; p.P = new PointF[v.Length / 2]; for (int i = 0; i < p.P.Length; i++) p.P[i] = new PointF(v[i * 2], v[i * 2 + 1]); Paths.Add(p); }
        void Mark(string t, float x, float y, Color c) { Tag k = new Tag(); k.Text = t; k.At = new PointF(x, y); k.C = c; Tags.Add(k); }
        void Add(FlowSeq s, float x, float y, int line, int pass) { if (s.Inline) return; Spot p = new Spot(); p.X = x; p.Y = y; p.Line = line; p.Indent = s.Indent; p.Pass = pass; Spots.Add(p); }
        void Place(FlowSeq s, float x, float y, bool main)
        {
            Size_ z = Seq(s); float ax = x + z.Ax; int last = -1;
            if (s.Items.Count == 0) { Line(Wire, main, ax, y, ax, y + z.H); Add(s, ax, y + z.H / 2, Math.Max(s.Line, s.Tail + 1), s.Pass); return; }
            foreach (FlowNode n in s.Items) { Line(Wire, true, ax, y, ax, y + Gap); Add(s, ax, y + Gap / 2 - S(2), n.Top, -1); y += Gap; Size_ q = Node(n); Place(n, ax - q.Ax, y); y += q.H; last = n.Last; }
            if (!z.Stops) { Line(Wire, main, ax, y, ax, y + Gap); Add(s, ax, y + Gap / 2 - S(2), Math.Max(last, s.Tail) + 1, -1); }
        }
        void Place(FlowNode n, float x, float y)
        {
            Size_ z = Node(n); float ax = x + z.Ax; Shape s = new Shape(); s.Node = n;
            if (n.Kind == FlowKind.Step || n.Kind == FlowKind.End) { s.R = new RectangleF(x, y, z.W, z.H); s.Round = n.Kind == FlowKind.End; Shapes.Add(s); return; }
            if (n.Kind == FlowKind.If)
            {
                float dh = DiaH(n), dw = S(320); s.R = new RectangleF(ax - dw / 2, y, dw, dh); Shapes.Add(s); Size_ a = Seq(n.Body), b = n.Other == null ? null : Seq(n.Other); float bottom = y + z.H - (z.Stops ? 0 : S(16)), top = y + dh;
                Place(n.Body, ax - a.Ax, top, false); Mark("はい", ax + S(8), top + S(3), Ui.Green); if (!a.Stops && top + a.H < bottom) Line(Wire, false, ax, top + a.H, ax, bottom);
                float right = Math.Max(dw / 2 + S(24), a.W - a.Ax + S(28)), bx = ax + right + (b == null ? S(4) : b.Ax); Mark("いいえ", ax + dw / 2 + S(4), y + dh / 2 - S(20), Ui.Red);
                Line(Wire, false, ax + dw / 2, y + dh / 2, bx, y + dh / 2, bx, top); if (b != null) Place(n.Other, bx - b.Ax, top, false); bool no = b == null || !b.Stops;
                if (no) { Line(Wire, false, bx, b == null ? top : top + b.H, bx, bottom, ax, bottom); } if (!z.Stops) Line(Wire, false, ax, bottom, ax, y + z.H); return;
            }
            Frame f = new Frame(); f.Node = n; f.R = new RectangleF(x, y, z.W, z.H); f.Head = Head(n); Frames.Add(f); Size_ c = Seq(n.Body); float t = y + f.Head; Place(n.Body, ax - c.Ax, t, false); t += c.H;
            if (n.Kind == FlowKind.Loop) { float lx = x + S(12); if (!c.Stops) Line(Ui.Green4, true, ax, t, ax, t + S(6), lx, t + S(6), lx, y + f.Head + S(8), ax, y + f.Head + S(8)); }
            else if (n.Other != null) { f.Split = t + S(4); f.Second = n.OtherName; Size_ o = Seq(n.Other); Place(n.Other, ax - o.Ax, t + S(34), false); }
        }

        // ---- 描く ----
        public void Paint(Graphics g, RectangleF view, int selected, int error, Spot aim, string aimName, bool numbers)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = TextRenderingHint.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            foreach (Frame f in Frames) if (f.R.IntersectsWith(view)) DrawFrame(g, f, selected, error, numbers);
            foreach (Path p in Paths) using (Pen q = new Pen(p.C, S(1.6))) { q.LineJoin = LineJoin.Round; if (p.Arrow) using (AdjustableArrowCap a = new AdjustableArrowCap(4, 4)) { q.CustomEndCap = a; g.DrawLines(q, p.P); } else g.DrawLines(q, p.P); }
            foreach (Shape s in Shapes) if (s.R.IntersectsWith(view)) Draw(g, s, selected, error, numbers);
            foreach (Tag t in Tags) using (Brush b = new SolidBrush(t.C)) g.DrawString(t.Text, Ui.Small, b, t.At, Fmt);
            if (aim != null) { float r = S(7); using (Brush b = new SolidBrush(Ui.Blue)) { g.FillEllipse(b, aim.X - r, aim.Y - r, r * 2, r * 2); SizeF z = g.MeasureString(aimName, Ui.Small, 9999, Fmt); RectangleF q = new RectangleF(aim.X + S(12), aim.Y - S(12), z.Width + S(22), S(24)); using (GraphicsPath p = Ui.Round(q, q.Height / 2)) g.FillPath(b, p); g.DrawString(aimName, Ui.Small, Brushes.White, q, Mid); } }
        }
        static bool Is(FlowNode n, int line) { return line >= 0 && n != null && line >= n.Line && line <= (n.Body == null ? n.Last : n.Line); }
        void DrawFrame(Graphics g, Frame f, int sel, int err, bool numbers)
        {
            FlowNode n = f.Node; Color c = n.Kind == FlowKind.Loop ? Ui.Green4 : n.Kind == FlowKind.Try ? Ui.Yellow4 : Ui.Line, ink = n.Kind == FlowKind.Loop ? Ui.Green : n.Kind == FlowKind.Try ? Ui.Amber : Ui.Sub;
            Ui.Box(g, f.R, S(14), Ui.Mix(Color.White, c, 0.05), Is(n, err) ? Ui.Red : Is(n, sel) ? Ui.Blue : c, S(Is(n, sel) || Is(n, err) ? 2.4 : 1.4)); g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float x = f.R.X + S(14), y = f.R.Y + S(9); if (numbers) x += Num(g, n.No, x, y, ink) + S(6); Ui.Icon(g, n.Icon, x, y + S(1), S(17), ink); x += S(23);
            if (n.Note.Length > 0) using (Brush b = new SolidBrush(Ui.Sub)) { float h = Text2(g, n.Note, Ui.Small, S(420)); g.DrawString(n.Note, Ui.Small, b, new RectangleF(x, y, S(430), h + 2), Fmt); y += h + S(3); }
            using (Brush b = new SolidBrush(ink)) { g.DrawString(n.Title, n.Raw ? Mono : Ui.Bold, b, new RectangleF(x, y, S(430), 9999), Fmt); if (f.Second != null) { using (Pen p = new Pen(c, S(1.2))) { p.DashStyle = DashStyle.Dash; g.DrawLine(p, f.R.X + S(8), f.Split, f.R.Right - S(8), f.Split); } g.DrawString(f.Second, Ui.Bold, b, f.R.X + S(16), f.Split + S(8), Fmt); } }
        }
        static float Text2(Graphics g, string t, Font f, float w) { return g.MeasureString(t, f, new SizeF(w, 99999), Fmt).Height; }
        static float Num(Graphics g, int n, float x, float y, Color c)
        {
            string t = n.ToString(); float w = Math.Max(S(20), g.MeasureString(t, Ui.Small, 999, Fmt).Width + S(10)); RectangleF r = new RectangleF(x, y, w, S(20)); using (GraphicsPath p = Ui.Round(r, r.Height / 2)) using (Brush b = new SolidBrush(c)) g.FillPath(b, p); g.DrawString(t, Ui.Small, Brushes.White, r, Mid); return w;
        }
        void Draw(Graphics g, Shape s, int sel, int err, bool numbers)
        {
            RectangleF r = s.R; FlowNode n = s.Node;
            if (n == null) { Ui.Box(g, r, r.Height / 2, Ui.Ink, Color.Transparent, 0); g.TextRenderingHint = TextRenderingHint.AntiAlias; g.DrawString(s.Cap, Ui.Bold, Brushes.White, r, Mid); return; }
            Color c = n.Kind == FlowKind.End ? (n.Bad ? Ui.Red : Ui.Sub) : Cmd.Hue(n.Group), line = Is(n, err) ? Ui.Red : Is(n, sel) ? Ui.Blue : n.Kind == FlowKind.If ? Ui.Green4 : n.Kind == FlowKind.End ? c : Color.FromArgb(189, 193, 198); float pw = S(Is(n, sel) || Is(n, err) ? 2.6 : 1.4), w = InW(n), h = InH(n), x, y;
            if (n.Kind == FlowKind.If)
            {
                PointF[] p = { new PointF(r.X + r.Width / 2, r.Y), new PointF(r.Right, r.Y + r.Height / 2), new PointF(r.X + r.Width / 2, r.Bottom), new PointF(r.X, r.Y + r.Height / 2) }; using (Brush b = new SolidBrush(Ui.Mix(Color.White, Is(n, err) ? Ui.Red4 : Ui.Green4, 0.08))) g.FillPolygon(b, p); using (Pen q = new Pen(line, pw)) { q.LineJoin = LineJoin.Round; g.DrawPolygon(q, p); }
                x = r.X + (r.Width - w) / 2; y = r.Y + (r.Height - h) / 2; if (numbers) Num(g, n.No, r.X + r.Width * 0.25f - S(18), r.Y + r.Height * 0.25f - S(18), Ui.Green);
            }
            else { Ui.Box(g, r, s.Round ? Math.Min(r.Height / 2, S(22)) : S(10), Is(n, err) ? Ui.Mix(Color.White, Ui.Red4, 0.1) : n.Kind == FlowKind.End ? Ui.Mix(Color.White, c, 0.08) : Color.White, line, pw); x = r.X + S(42); y = r.Y + (r.Height - h) / 2; Ui.Icon(g, n.Icon, r.X + S(15), y + S(1), S(18), c); if (numbers) Num(g, n.No, r.X - S(8), r.Y - S(8), c); }
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; bool mid = n.Kind == FlowKind.If; StringFormat f = Fmt;
            using (StringFormat cf = new StringFormat(Fmt)) using (Brush ink = new SolidBrush(Ui.Ink)) using (Brush sub = new SolidBrush(Ui.Sub))
            {
                if (mid) { cf.Alignment = StringAlignment.Center; f = cf; }
                if (n.Note.Length > 0) { float nh = Text2(g, n.Note, Ui.Small, w); g.DrawString(n.Note, Ui.Small, sub, new RectangleF(x, y, w + 2, nh + 4), f); y += nh + S(4); }
                float th = Text2(g, n.Title, Face(n), w); g.DrawString(n.Title, Face(n), ink, new RectangleF(x, y, w + 2, th + 4), f); y += th + S(8);
            }
            List<Bitmap> l = Pics(n); if (l.Count == 0) return; float all = 0; foreach (Bitmap b in l) all += Fit(b, w / l.Count - S(6), S(46)).Width + S(6); if (mid) x += (w - all) / 2;
            foreach (Bitmap b in l) { SizeF z = Fit(b, w / l.Count - S(6), S(46)); RectangleF q = new RectangleF(x, y, z.Width, z.Height); g.DrawImage(b, q); using (Pen p = new Pen(Ui.Line, 1)) g.DrawRectangle(p, q.X, q.Y, q.Width, q.Height); x += z.Width + S(6); }
        }

        /// <summary>確認してもらうための1枚のHTML。図と、番号つきの手順一覧</summary>
        public string Html(string name)
        {
            float k = 2f / Ui.K; k = Math.Min(k, Math.Min(14000 / Height, 6000 / Width)); string png;
            using (Bitmap b = new Bitmap(Math.Max(1, (int)(Width * k)), Math.Max(1, (int)(Height * k)), PixelFormat.Format24bppRgb)) using (Graphics q = Graphics.FromImage(b)) using (MemoryStream m = new MemoryStream())
            { q.Clear(Color.White); q.ScaleTransform(k, k); Paint(q, new RectangleF(0, 0, Width, Height), -1, -1, null, null, true); b.Save(m, ImageFormat.Png); png = Convert.ToBase64String(m.ToArray()); }
            StringBuilder s = new StringBuilder(); string t = WebUtility.HtmlEncode(name);
            s.Append("<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>" + t + "のフロー</title><style>*{box-sizing:border-box}body{margin:0;font:16px/1.6 \"Yu Gothic UI\",\"Hiragino Sans\",\"Noto Sans CJK JP\",sans-serif;color:#202124;background:#fff}header{background:#1a73e8;color:#fff;padding:22px 28px}h1{margin:0;font-size:26px}header p{margin:4px 0 0}main{padding:24px 28px;max-width:1200px;margin:auto}h2{font-size:20px;margin:28px 0 10px}.fig{overflow-x:auto;border:1px solid #dadce0;border-radius:12px;text-align:center;padding:8px}.fig img{max-width:100%;width:" + (int)(Width / Ui.K) + "px}table{border-collapse:collapse;width:100%}th,td{border:1px solid #dadce0;padding:7px 10px;text-align:left;vertical-align:top}th{background:#f1f3f4}td:first-child{text-align:right;width:3.5em;font-weight:700}td:last-child{width:34%}td[contenteditable]{background:#fffdf5}td[contenteditable]:focus{outline:2px solid #1a73e8;outline-offset:-2px}button{font:inherit;font-weight:700;color:#fff;background:#1a73e8;border:0;border-radius:99px;padding:9px 22px;cursor:pointer}td small{color:#5f6368;display:block}code{font-size:.92em}@media print{button{display:none}header{print-color-adjust:exact;-webkit-print-color-adjust:exact}.fig{border:0;padding:0}.fig img{max-height:250mm;width:auto}h2.l{break-before:page}tr{break-inside:avoid}}</style></head><body><header><h1>" + t + "</h1><p>" + DateTime.Now.ToString("yyyy/MM/dd HH:mm") + " 時点の内容です。図の番号は、下の一覧と対応しています。気づいたことは一覧の右の欄に書いて、最後のボタンでコピーできます（このファイルには保存されません）。</p></header><main><h2>流れ</h2><div class=\"fig\"><img alt=\"" + t + "のフロー図。内容は下の一覧と同じ\" src=\"data:image/png;base64," + png + "\"></div><h2 class=\"l\">手順の一覧</h2><table><thead><tr><th>番号</th><th>すること</th><th>気づいたこと・直してほしいこと</th></tr></thead><tbody>");
            Rows(s, Flow.Main, 0, ""); foreach (FlowNode n in Flow.Subs) { s.Append("<tr><td></td><td><strong>" + WebUtility.HtmlEncode(n.Title) + "</strong></td><td></td></tr>"); Rows(s, n.Body, 1, ""); }
            return s.Append("</tbody></table><p><button id=\"copy\">書いた内容をコピー</button> <span id=\"done\" role=\"status\"></span></p></main><script>document.getElementById('copy').onclick=()=>{const t=[...document.querySelectorAll('td[data-n]')].filter(c=>c.innerText.trim()).map(c=>c.dataset.n+'番： '+c.innerText.trim()).join('\\n'),d=document.getElementById('done');if(!t){d.textContent='まだ何も書かれていません';return}const a=document.createElement('textarea');a.value=document.querySelector('h1').textContent+'\\n'+t;document.body.append(a);a.select();const ok=document.execCommand('copy');a.remove();d.textContent=ok?'コピーしました。メールやチャットに貼り付けてください':'コピーできませんでした'}</script></body></html>").ToString();
        }
        static void Rows(StringBuilder s, FlowSeq q, int depth, string when)
        {
            if (q == null) return; foreach (FlowNode n in q.Items)
            {
                string t = WebUtility.HtmlEncode(n.Title); if (n.Raw) t = "<code>" + t + "</code>"; s.Append("<tr><td>" + n.No + "</td><td style=\"padding-left:" + (10 + depth * 24) + "px\">" + (when.Length > 0 ? "<small>" + WebUtility.HtmlEncode(when) + "</small>" : "") + t + (n.Note.Length > 0 ? "<small>" + WebUtility.HtmlEncode(n.Note) + "</small>" : "") + "</td><td contenteditable=\"true\" data-n=\"" + n.No + "\"></td></tr>");
                Rows(s, n.Body, depth + 1, n.Kind == FlowKind.If ? n.No + "が「はい」のとき" : n.Kind == FlowKind.Loop ? n.No + "の繰り返しの中" : ""); Rows(s, n.Other, depth + 1, n.Kind == FlowKind.If ? n.No + "が「いいえ」のとき" : n.No + "で" + n.OtherName);
            }
        }
    }

    /// <summary>フローの画面。コードと同じ中身を見せ、コマンドを運んで入れることもできる</summary>
    internal sealed class FlowView : Skin
    {
        FlowChart chart; readonly SlimBar vs = new SlimBar(true), hs = new SlimBar(false); float zoom = 1; int sel = -1, err = -1; Point from; int fx, fy; bool pan, moved, fresh = true; FlowChart.Spot aim; string aimName = "";
        public Func<Dictionary<string, Bitmap>> Pictures; public Func<string> Source; public event Action<int> Picked, Opened; public event Action Zoomed;
        public FlowView() { BackColor = Color.White; SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true); TabStop = true; vs.Dock = DockStyle.Right; hs.Dock = DockStyle.Bottom; Controls.Add(vs); Controls.Add(hs); vs.ValueChanged += delegate { Invalidate(); }; hs.ValueChanged += delegate { Invalidate(); }; }
        public FlowChart Chart { get { return chart; } }
        public int Percent { get { return (int)Math.Round(zoom * 100); } }
        public int Selected { set { sel = value; Invalidate(); } }
        public int Error { set { err = value; if (Visible && value >= 0) Show_(value); Invalidate(); } }
        public void Reload() { chart = new FlowChart(new Flow(Source()), Pictures()); if (fresh && Width > 60) { fresh = false; FitWidth(); hs.Go((int)((chart.Width * zoom - ViewW) / 2)); } Bars(); Invalidate(); }
        public void Forget() { fresh = true; vs.Value = 0; hs.Value = 0; sel = err = -1; }
        int ViewW { get { return Math.Max(1, Width - vs.Width); } } int ViewH { get { return Math.Max(1, Height - hs.Height); } }
        float OffX { get { return Math.Max(0, (ViewW - chart.Width * zoom) / 2) - hs.Value; } } float OffY { get { return -vs.Value; } }
        void Bars() { if (chart == null) return; vs.Set((int)(chart.Height * zoom), ViewH, Ui.S(40)); hs.Set((int)(chart.Width * zoom), ViewW, Ui.S(40)); }
        public void Zoom(float z, Point at)
        {
            if (chart == null) return; z = Math.Max(0.25f, Math.Min(2f, z)); float cx = (at.X - OffX) / zoom, cy = (at.Y - OffY) / zoom; zoom = z; Bars(); hs.Go((int)(cx * zoom - at.X + Math.Max(0, (ViewW - chart.Width * zoom) / 2))); vs.Go((int)(cy * zoom - at.Y)); Invalidate(); if (Zoomed != null) Zoomed();
        }
        public void Step(int d) { Zoom((float)(Math.Round(zoom * 10) + d) / 10, new Point(ViewW / 2, ViewH / 2)); }
        public void FitWidth() { if (chart != null) { zoom = Math.Max(0.5f, Math.Min(1f, ViewW / Math.Max(1, chart.Width))); Bars(); Invalidate(); if (Zoomed != null) Zoomed(); } }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (hs != null && Width > 40) Bars(); }
        void Show_(int line) { if (chart == null) return; foreach (FlowChart.Shape s in chart.Shapes) if (s.Node != null && line >= s.Node.Line && line <= s.Node.Last) { vs.Go((int)(s.R.Y * zoom - ViewH / 3)); hs.Go((int)((s.R.X + s.R.Width / 2) * zoom - ViewW / 2)); return; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Color.White); if (chart == null) return; g.SetClip(new Rectangle(0, 0, ViewW, ViewH)); g.TranslateTransform(OffX, OffY); g.ScaleTransform(zoom, zoom);
            chart.Paint(g, new RectangleF(-OffX / zoom, -OffY / zoom, ViewW / zoom, ViewH / zoom), sel, err, aim, aimName, true); g.ResetTransform();
        }
        FlowNode At(Point p)
        {
            if (chart == null) return null; float x = (p.X - OffX) / zoom, y = (p.Y - OffY) / zoom; foreach (FlowChart.Shape s in chart.Shapes) if (s.Node != null && s.R.Contains(x, y)) return s.Node;
            for (int i = chart.Frames.Count - 1; i >= 0; i--) { RectangleF r = chart.Frames[i].R; r.Height = chart.Frames[i].Head; if (r.Contains(x, y)) return chart.Frames[i].Node; } return null;
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle) { pan = true; moved = false; from = e.Location; fx = hs.Value; fy = vs.Value; } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (pan) { if (moved || Math.Abs(e.X - from.X) + Math.Abs(e.Y - from.Y) > Ui.S(5)) { moved = true; Cursor = Cursors.SizeAll; hs.Go(fx - e.X + from.X); vs.Go(fy - e.Y + from.Y); } return; } Cursor = At(e.Location) != null ? Cursors.Hand : Cursors.Default;
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pan = false; Cursor = Cursors.Default; if (moved || e.Button != MouseButtons.Left) return; FlowNode n = At(e.Location); if (n != null) { sel = n.Line; Invalidate(); if (Picked != null) Picked(n.Line); } }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); FlowNode n = At(e.Location); if (n != null && e.Button == MouseButtons.Left && Opened != null) Opened(n.Line); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if ((ModifierKeys & Keys.Control) != 0) Zoom(zoom * (e.Delta > 0 ? 1.1f : 1 / 1.1f), e.Location); else if ((ModifierKeys & Keys.Shift) != 0) hs.Go(hs.Value - Math.Sign(e.Delta) * Ui.S(80)); else vs.Go(vs.Value - Math.Sign(e.Delta) * Ui.S(80)); }
        /// <summary>運んでいる先に一番近い、線の上の入れ場所</summary>
        FlowChart.Spot Near(Point screen)
        {
            Point m = PointToClient(screen); if (chart == null || !new Rectangle(0, 0, ViewW, ViewH).Contains(m)) return null; if (m.Y < Ui.S(30)) vs.Go(vs.Value - Ui.S(12)); else if (m.Y > ViewH - Ui.S(30)) vs.Go(vs.Value + Ui.S(12));
            float x = (m.X - OffX) / zoom, y = (m.Y - OffY) / zoom, best = float.MaxValue; FlowChart.Spot r = null; foreach (FlowChart.Spot s in chart.Spots) { float d = Math.Abs(s.X - x) * 0.6f + Math.Abs(s.Y - y); if (d < best) { best = d; r = s; } } return r;
        }
        public void ShowDrop(Point screen, string name) { aim = Near(screen); aimName = name; Invalidate(); }
        public void HideDrop() { if (aim != null) { aim = null; Invalidate(); } }
        public FlowChart.Spot TakeDrop(Point screen) { FlowChart.Spot s = Near(screen); aim = null; Invalidate(); return s; }
    }

    /// <summary>「コード｜フロー」の切り替え</summary>
    internal sealed class Switch : Skin
    {
        readonly string[] names; int now; public event EventHandler Changed;
        public Switch(params string[] n) { names = n; int w = 0; foreach (string s in n) w += Ui.Wide(s, Ui.Bold) + Ui.S(30); Size = new Size(w + Ui.S(6), Ui.S(32)); Cursor = Cursors.Hand; TabStop = false; AccessibleName = string.Join("と", n) + "の切り替え"; }
        public int Index { get { return now; } set { if (now == value) return; now = value; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); } }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); int x = Ui.S(3); for (int i = 0; i < names.Length; i++) { x += Ui.Wide(names[i], Ui.Bold) + Ui.S(30); if (e.X < x) { Index = i; return; } } }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Ui.Box(g, new RectangleF(0, 0, Width, Height), Height / 2f, Ui.Soft, Color.Transparent, 0); int x = Ui.S(3);
            for (int i = 0; i < names.Length; i++) { int w = Ui.Wide(names[i], Ui.Bold) + Ui.S(30); Rectangle r = new Rectangle(x, Ui.S(3), w, Height - Ui.S(6)); if (i == now) Ui.Box(g, r, r.Height / 2f, Color.White, Ui.Line, 1); TextRenderer.DrawText(g, names[i], i == now ? Ui.Bold : Ui.Body, r, i == now ? Ui.Blue : Ui.Sub, Ui.Mid); x += w; }
        }
    }
}
