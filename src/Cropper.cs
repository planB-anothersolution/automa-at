using System;
using System.Collections.Generic;
using System.Drawing;

namespace AutomaAt
{
    /// <summary>クリックした場所から、目印になる文字やアイコンのまとまりを自動で切り抜く</summary>
    internal static class Cropper
    {
        public sealed class Result { public Rectangle Box; public int Dx, Dy; public int Count; }

        /// <summary>座標はすべて画像 s の中の位置。area はそのモニターの範囲。</summary>
        public static Result Choose(Pixels s, Rectangle area, int x, int y, Rectangle? part)
        {
            // 部品の枠が分かっていればそれを、分からなければ見た目から推定する
            Rectangle core = part != null ? Rectangle.Intersect(part.Value, area) : Mark(s, area, x, y), box = part != null ? core : Pad(core, 5, 5, area);
            Point aim = core.Contains(x, y) ? new Point(box.X + box.Width / 2, box.Y + box.Height / 2) : new Point(x, y);
            int n = 0;
            for (int i = 0; i < 7; i++) // 画面に1か所だけになるまで、周りを含めて広げる
            {
                try { n = Matcher.Find(s, Cut(s, box), 0.85).Count; } catch (ScriptError) { n = 0; }
                if (n == 1) break;
                Rectangle wider = Pad(box, 30, 14, area); if (wider == box) break; box = wider;
            }
            Result r = new Result(); r.Box = box; r.Count = n; r.Dx = aim.X - (box.X + box.Width / 2); r.Dy = aim.Y - (box.Y + box.Height / 2);
            return r;
        }

        static Rectangle Pad(Rectangle r, int w, int h, Rectangle area) { r.Inflate(w, h); return Rectangle.Intersect(r, area); }

        public static Pixels Cut(Pixels s, Rectangle r)
        {
            Pixels p = new Pixels(); p.W = r.Width; p.H = r.Height; p.D = new byte[p.W * p.H * 3];
            for (int y = 0; y < p.H; y++) Buffer.BlockCopy(s.D, ((r.Y + y) * s.W + r.X) * 3, p.D, y * p.W * 3, p.W * 3);
            return p;
        }

        static Rectangle Mark(Pixels s, Rectangle area, int px, int py)
        {
            Rectangle win = Rectangle.Intersect(new Rectangle(px - 180, py - 80, 360, 160), area); int w = win.Width, h = win.Height;
            Rectangle plain = Rectangle.Intersect(new Rectangle(px - 50, py - 20, 100, 40), area);
            if (w < 20 || h < 20) return plain;
            int[] g = new int[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int o = ((win.Y + y) * s.W + win.X + x) * 3; g[y * w + x] = (s.D[o] * 29 + s.D[o + 1] * 150 + s.D[o + 2] * 77) >> 8; }
            // 明るさが急に変わる所＝文字やアイコンの輪郭。横と縦で分けて調べ、長い直線（枠線）は除く
            bool[] eh = new bool[w * h], ev = new bool[w * h];
            for (int y = 0; y < h - 1; y++) for (int x = 0; x < w - 1; x++) { int i = y * w + x; eh[i] = Math.Abs(g[i] - g[i + w]) > 22; ev[i] = Math.Abs(g[i] - g[i + 1]) > 22; }
            DropLong(eh, w, h, true, 45); DropLong(ev, w, h, false, 32);
            bool[] m = new bool[w * h], fat = new bool[w * h];
            for (int i = 0; i < m.Length; i++) m[i] = eh[i] || ev[i];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (m[y * w + x])
                        for (int v = Math.Max(0, y - 2); v <= Math.Min(h - 1, y + 2); v++) for (int u = Math.Max(0, x - 5); u <= Math.Min(w - 1, x + 5); u++) fat[v * w + u] = true;
            Rectangle best = Rectangle.Empty; double bestD = 70; int cx = px - win.X, cy = py - win.Y;
            Stack<int> st = new Stack<int>();
            for (int i = 0; i < fat.Length; i++)
            {
                if (!fat[i]) continue;
                int x0 = w, y0 = h, x1 = -1, y1 = -1, n = 0; fat[i] = false; st.Push(i);
                while (st.Count > 0)
                {
                    int k = st.Pop(), x = k % w, y = k / w;
                    if (m[k]) { n++; if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                    if (x > 0 && fat[k - 1]) { fat[k - 1] = false; st.Push(k - 1); } if (x < w - 1 && fat[k + 1]) { fat[k + 1] = false; st.Push(k + 1); }
                    if (y > 0 && fat[k - w]) { fat[k - w] = false; st.Push(k - w); } if (y < h - 1 && fat[k + w]) { fat[k + w] = false; st.Push(k + w); }
                }
                if (n < 12 || x1 - x0 < 5 || y1 - y0 < 5) continue;
                double dx = Math.Max(0, Math.Max(x0 - cx, cx - x1)), dy = Math.Max(0, Math.Max(y0 - cy, cy - y1)), d = Math.Sqrt(dx * dx + dy * dy);
                if (d < bestD) { bestD = d; best = Rectangle.FromLTRB(x0, y0, x1 + 2, y1 + 2); }
            }
            if (best.IsEmpty) return plain;
            best = Rectangle.Intersect(best, new Rectangle(Math.Min(cx, best.Right) - 130, 0, 260, h)); // 長い文は押した所の近くだけ
            best.Offset(win.Location);
            if (best.Width < 20) best.Inflate((21 - best.Width) / 2, 0); if (best.Height < 12) best.Inflate(0, (13 - best.Height) / 2);
            return Rectangle.Intersect(best, area);
        }

        static void DropLong(bool[] m, int w, int h, bool horizontal, int max)
        {
            int outer = horizontal ? h : w, inner = horizontal ? w : h, step = horizontal ? 1 : w, line = horizontal ? w : 1;
            for (int a = 0; a < outer; a++)
            {
                int run = 0;
                for (int b = 0; b <= inner; b++)
                {
                    if (b < inner && m[a * line + b * step]) { run++; continue; }
                    if (run > max) for (int k = b - run; k < b; k++) m[a * line + k * step] = false;
                    run = 0;
                }
            }
        }
    }
}
