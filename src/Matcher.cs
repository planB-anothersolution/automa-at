using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace AutomaAt
{
    /// <summary>BGR 24bit の生画素。X0,Y0 は画面上の左上座標。</summary>
    internal sealed class Pixels
    {
        public int W, H, X0, Y0;
        public byte[] D; // W*H*3、詰め物なし

        public static Pixels From(Bitmap src, int x0, int y0)
        {
            Pixels p = new Pixels(); p.W = src.Width; p.H = src.Height; p.X0 = x0; p.Y0 = y0;
            p.D = new byte[p.W * p.H * 3];
            BitmapData b = src.LockBits(new Rectangle(0, 0, p.W, p.H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try { for (int y = 0; y < p.H; y++) Marshal.Copy(new IntPtr(b.Scan0.ToInt64() + (long)y * b.Stride), p.D, y * p.W * 3, p.W * 3); }
            finally { src.UnlockBits(b); }
            return p;
        }

        public static Pixels Load(string path)
        {
            using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(path)))
            using (Bitmap raw = new Bitmap(ms))
            using (Bitmap b = new Bitmap(raw.Width, raw.Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.White); g.DrawImage(raw, new Rectangle(0, 0, b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel); }
                return From(b, 0, 0);
            }
        }
    }

    public sealed class Hit
    {
        public int X, Y, W, H; public double Score;
        public string By = "image"; public Cdp.Found Dom; public JObj Clue; public int Dx, Dy; // どの方法で見つけたか、中心からどれだけずらして押すか
        public Hit(int x, int y, int w, int h, double s) { X = x; Y = y; W = w; H = h; Score = s; }
    }

    /// <summary>
    /// 画像検索。外部ライブラリなし。
    /// 1. 画面を f×f 画素の升目に縮め、テンプレートは「升目のずれ」全通りを用意して粗く探す
    ///    （ずれを全部持つので、縮小しても完全一致は完全一致のまま残る）
    /// 2. 残った候補だけを元の解像度・カラーで採点する
    /// 点数 = 模様の一致度（正規化相互相関）×（1 - 平均色の差）。後者で「形が同じで色違い」を落とす。
    /// </summary>
    internal static class Matcher
    {
        sealed class Phase { public int W, H; public float[] T; public double Var; }

        public static List<Hit> Find(Pixels s, Pixels t, double minScore)
        {
            List<Hit> result = new List<Hit>();
            if (t.W < 4 || t.H < 4) throw new ScriptError("画像が小さすぎます（縦横4画素以上にしてください）。");
            int nx = s.W - t.W + 1, ny = s.H - t.H + 1;
            if (nx <= 0 || ny <= 0) return result;

            double[] tm; double tv = Stats(t, out tm);
            if (tv < 4.0) throw new ScriptError("模様のない無地の画像は探せません。文字や枠を含めて撮り直してください。");

            // 縮小率。縮めて模様が消えてしまう画像（余白が多く端に線があるだけ等）は縮小を弱める
            int f = Math.Max(1, Math.Min(32, Math.Min(t.W, t.H) / 6));
            int least = Math.Max(1, (int)Math.Sqrt(t.W * (double)t.H / 600));
            Phase[] ph;
            while (true)
            {
                ph = new Phase[f * f]; double lo = double.MaxValue, hi = 0;
                for (int py = 0; py < f; py++) for (int px = 0; px < f; px++)
                    {
                        Phase p = MakePhase(t, f, px, py); ph[py * f + px] = p;
                        double v = p.Var / (p.W * p.H); lo = Math.Min(lo, v); hi = Math.Max(hi, v);
                    }
                if (f <= least || (lo >= hi * 0.5 && lo >= tv / 3 * 0.1)) break;
                f = Math.Max(least, f * 2 / 3);
            }

            int gw = s.W / f, gh = s.H / f;
            float[] g = Shrink(s, f, 0, 0, gw, gh);
            double[] i1 = new double[(gw + 1) * (gh + 1)], i2 = new double[(gw + 1) * (gh + 1)];
            for (int y = 0; y < gh; y++)
            {
                double a = 0, b = 0;
                for (int x = 0; x < gw; x++)
                {
                    double v = g[y * gw + x]; a += v; b += v * v;
                    int o = (y + 1) * (gw + 1) + x + 1;
                    i1[o] = i1[o - gw - 1] + a; i2[o] = i2[o - gw - 1] + b;
                }
            }

            float coarse = (float)Math.Max(0.25, minScore - 0.15);
            List<Hit>[] rows = new List<Hit>[ny];
            Parallel.For(0, ny, delegate(int y) { rows[y] = ScanRow(y, nx, f, ph, g, gw, i1, i2, coarse, t.W, t.H); });

            List<Hit> cand = new List<Hit>();
            foreach (List<Hit> r in rows) if (r != null) cand.AddRange(r);
            cand.Sort(ByScore);
            int max = (int)Math.Max(20, Math.Min(400, 400000000L / (t.W * (long)t.H * 60)));
            cand = Suppress(cand, Math.Max(2, f), Math.Max(2, f), max);

            Hit[] fine = new Hit[cand.Count];
            Parallel.For(0, cand.Count, delegate(int i) { fine[i] = Refine(s, t, tm, tv, cand[i], minScore, i < 12 ? Math.Min(8, Math.Max(2, f)) : 2); });
            foreach (Hit h in fine) if (h.Score >= minScore) result.Add(h);
            result.Sort(ByScore);
            result = Suppress(result, Math.Max(1, t.W / 2), Math.Max(1, t.H / 2), 1000);
            foreach (Hit h in result) { h.X += s.X0; h.Y += s.Y0; }
            return result;
        }

        static int ByScore(Hit a, Hit b)
        {
            int c = b.Score.CompareTo(a.Score);
            if (c != 0) return c;
            c = a.Y.CompareTo(b.Y);
            return c != 0 ? c : a.X.CompareTo(b.X);
        }

        /// <summary>近すぎる候補は点の高いほうだけ残す</summary>
        static List<Hit> Suppress(List<Hit> sorted, int rx, int ry, int max)
        {
            List<Hit> keep = new List<Hit>();
            foreach (Hit h in sorted)
            {
                bool near = false;
                foreach (Hit k in keep) if (Math.Abs(k.X - h.X) < rx && Math.Abs(k.Y - h.Y) < ry) { near = true; break; }
                if (!near) { keep.Add(h); if (keep.Count >= max) break; }
            }
            return keep;
        }

        static float[] Shrink(Pixels p, int f, int ox, int oy, int w, int h)
        {
            float[] r = new float[w * h]; float k = 1f / (f * f);
            Parallel.For(0, h, delegate(int y)
            {
                for (int x = 0; x < w; x++)
                {
                    int sum = 0;
                    for (int yy = 0; yy < f; yy++)
                    {
                        int o = ((oy + y * f + yy) * p.W + ox + x * f) * 3;
                        for (int xx = 0; xx < f; xx++, o += 3) sum += p.D[o] * 29 + p.D[o + 1] * 150 + p.D[o + 2] * 77;
                    }
                    r[y * w + x] = sum / 256f * k;
                }
            });
            return r;
        }

        static Phase MakePhase(Pixels t, int f, int px, int py)
        {
            Phase p = new Phase(); p.W = (t.W - px) / f; p.H = (t.H - py) / f;
            p.T = Shrink(t, f, px, py, p.W, p.H);
            double m = 0; foreach (float v in p.T) m += v; m /= p.T.Length;
            double q = 0;
            for (int i = 0; i < p.T.Length; i++) { p.T[i] -= (float)m; q += p.T[i] * p.T[i]; }
            p.Var = q;
            float n = q > 1e-6 ? (float)(1 / Math.Sqrt(q)) : 0f;
            for (int i = 0; i < p.T.Length; i++) p.T[i] *= n;
            return p;
        }

        static unsafe List<Hit> ScanRow(int y, int nx, int f, Phase[] ph, float[] g, int gw, double[] i1, double[] i2, float min, int tw, int th)
        {
            List<Hit> r = null;
            int gy = (y + f - 1) / f, py = gy * f - y, iw = gw + 1;
            fixed (float* gp = g)
                for (int x = 0; x < nx; x++)
                {
                    int gx = (x + f - 1) / f; Phase p = ph[py * f + gx * f - x];
                    int a = gy * iw + gx, b = a + p.W, c = a + p.H * iw, d = c + p.W;
                    double sum = i1[d] - i1[b] - i1[c] + i1[a];
                    double var = i2[d] - i2[b] - i2[c] + i2[a] - sum * sum / (p.W * p.H);
                    // 無地に近い場所は計算せず飛ばす（画面の大半がこれ）
                    if (var < p.Var * 0.2 || var < 1e-3) continue;
                    float cross = 0;
                    fixed (float* tp0 = p.T)
                    {
                        float* tp = tp0;
                        for (int v = 0; v < p.H; v++)
                        {
                            float* sp = gp + (gy + v) * gw + gx;
                            for (int u = 0; u < p.W; u++) cross += *tp++ * *sp++;
                        }
                    }
                    float score = (float)(cross / Math.Sqrt(var));
                    if (score >= min) { if (r == null) r = new List<Hit>(); r.Add(new Hit(x, y, tw, th, score)); }
                }
            return r;
        }

        static double Stats(Pixels t, out double[] mean)
        {
            mean = new double[3]; double sq = 0; int n = t.W * t.H;
            for (int i = 0; i < t.D.Length; i++) { mean[i % 3] += t.D[i]; sq += t.D[i] * (double)t.D[i]; }
            double v = sq; for (int c = 0; c < 3; c++) { v -= mean[c] * mean[c] / n; mean[c] /= n; }
            return v / n;
        }

        static Hit Refine(Pixels s, Pixels t, double[] tm, double tv, Hit c, double min, int reach)
        {
            int bx = c.X, by = c.Y; double best = Score(s, t, tm, tv, bx, by);
            if ((reach > 2 || best > min - 0.2) && best < 0.9999)
                for (int dy = -reach; dy <= reach; dy++) for (int dx = -reach; dx <= reach; dx++)
                    {
                        int x = c.X + dx, y = c.Y + dy;
                        if (x < 0 || y < 0 || x + t.W > s.W || y + t.H > s.H || (dx == 0 && dy == 0)) continue;
                        double v = Score(s, t, tm, tv, x, y);
                        if (v > best) { best = v; bx = x; by = y; }
                    }
            return new Hit(bx, by, t.W, t.H, best);
        }

        static unsafe double Score(Pixels s, Pixels t, double[] tm, double tv, int x, int y)
        {
            long n = t.W * (long)t.H; double cross = 0, sq = 0; long s0 = 0, s1 = 0, s2 = 0;
            fixed (byte* sb = s.D) fixed (byte* tb = t.D)
                for (int v = 0; v < t.H; v++)
                {
                    byte* a = sb + ((y + v) * (long)s.W + x) * 3; byte* b = tb + v * (long)t.W * 3;
                    long cr = 0, q = 0;
                    for (int u = 0; u < t.W; u++, a += 3, b += 3)
                    {
                        int p0 = a[0], p1 = a[1], p2 = a[2];
                        cr += p0 * b[0] + p1 * b[1] + p2 * b[2]; q += p0 * p0 + p1 * p1 + p2 * p2;
                        s0 += p0; s1 += p1; s2 += p2;
                    }
                    cross += cr; sq += q;
                }
            double sv = sq - (s0 * (double)s0 + s1 * (double)s1 + s2 * (double)s2) / n;
            if (sv <= 1e-6) return 0;
            double ncc = (cross - (s0 * tm[0] + s1 * tm[1] + s2 * tm[2])) / Math.Sqrt(sv * tv * n);
            double diff = Math.Max(Math.Abs(s0 / (double)n - tm[0]), Math.Max(Math.Abs(s1 / (double)n - tm[1]), Math.Abs(s2 / (double)n - tm[2])));
            return Math.Max(0, Math.Min(1, ncc * (1 - diff / 255)));
        }
    }
}
