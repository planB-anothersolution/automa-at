using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>Python側（at.py）から呼ばれる操作の本体</summary>
    public sealed class Host
    {
        readonly string dir; readonly Action<string> log;
        volatile bool stop;
        readonly Dictionary<string, KeyValuePair<DateTime, Pixels>> cache = new Dictionary<string, KeyValuePair<DateTime, Pixels>>();

        public Host(string bundleDir, Action<string> logger) { dir = bundleDir; log = logger; }

        public void RequestStop() { stop = true; }
        public bool Stopping { get { return stop; } }
        public void Check() { if (stop) throw new StopException(); }

        public void Sleep(double sec)
        {
            Stopwatch w = Stopwatch.StartNew();
            while (true)
            {
                Check();
                double left = sec * 1000 - w.ElapsedMilliseconds;
                if (left <= 0) return;
                Thread.Sleep((int)Math.Max(1, Math.Min(50, left)));
            }
        }

        // ---- 画面 ----
        public int ScreenCount { get { return Screen.AllScreens.Length; } }
        public int[] ScreenRect(int n) // -1 = 全モニター
        {
            Rectangle r = n < 0 ? SystemInformation.VirtualScreen : n == 0 ? Screen.PrimaryScreen.Bounds : Others()[n - 1].Bounds;
            return new int[] { r.X, r.Y, r.Width, r.Height };
        }
        static List<Screen> Others()
        {
            List<Screen> l = new List<Screen>();
            foreach (Screen s in Screen.AllScreens) if (!s.Primary) l.Add(s);
            return l;
        }

        internal static Bitmap Shot(Rectangle r)
        {
            Bitmap b = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
            try { using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size); }
            catch (Win32Exception) { b.Dispose(); throw new ScriptError("画面を読み取れません。ロック中か、リモート接続が切れている可能性があります。"); }
            return b;
        }

        Pixels Image(string name)
        {
            string p = Path.Combine(dir, name);
            if (!File.Exists(p) && File.Exists(p + ".png")) p += ".png";
            if (!File.Exists(p)) throw new ScriptError("画像ファイルがありません: " + name + "（フォルダ: " + dir + "）");
            DateTime m = File.GetLastWriteTimeUtc(p);
            KeyValuePair<DateTime, Pixels> e;
            if (cache.TryGetValue(p, out e) && e.Key == m) return e.Value;
            Pixels px = Pixels.Load(p);
            cache[p] = new KeyValuePair<DateTime, Pixels>(m, px);
            return px;
        }

        /// <summary>見つかるまで最大 timeout 秒さがす。無ければ空配列。</summary>
        public Hit[] Search(string name, double sim, int x, int y, int w, int h, double timeout)
        {
            Pixels t = Image(name);
            Rectangle r = Rectangle.Intersect(new Rectangle(x, y, w, h), SystemInformation.VirtualScreen);
            if (r.Width <= 0 || r.Height <= 0) throw new ScriptError("探す範囲が画面の外です。");
            Stopwatch sw = Stopwatch.StartNew(); bool moved = false;
            while (true)
            {
                Check();
                Pixels s; using (Bitmap b = Shot(r)) s = Pixels.From(b, r.X, r.Y);
                List<Hit> hits = Matcher.Find(s, t, sim);
                if (hits.Count > 0) return hits.ToArray();
                if (sw.Elapsed.TotalSeconds >= timeout) return new Hit[0];
                // マウスが乗って見た目が変わっているだけかもしれない。惜しい候補の上にいるなら、一度だけ脇へどける
                if (!moved && sw.Elapsed.TotalSeconds >= Math.Min(1.0, timeout / 3))
                {
                    moved = true; Point c = Native.Cursor();
                    foreach (Hit n in Matcher.Find(s, t, Math.Max(0.4, sim - 0.3)))
                    {
                        if (!Rectangle.Inflate(new Rectangle(n.X, n.Y, n.W, n.H), 12, 12).Contains(c)) continue;
                        Rectangle v = SystemInformation.VirtualScreen; int ny = n.Y + n.H + 60 < v.Bottom ? n.Y + n.H + 60 : n.Y - 60;
                        Native.Move(c.X, Math.Max(v.Y, ny)); log("マウスが " + name + " に乗っていたので、脇へどけて探し直します。"); break;
                    }
                }
                Sleep(0.1);
            }
        }

        /// <summary>見つからなかったときの説明用に、一番近い候補の点数を返す</summary>
        public double Nearest(string name, int x, int y, int w, int h)
        {
            Hit[] n = Search(name, 0.3, x, y, w, h, 0);
            return n.Length == 0 ? 0 : n[0].Score;
        }

        // ---- 操作 ----
        public void Click(int x, int y, string button, int count, string mods)
        {
            Check();
            Native.Move(x, y); Sleep(0.08);
            try
            {
                if (mods.Length > 0) Native.KeyDown(mods);
                for (int i = 0; i < count; i++)
                {
                    Native.Button(button, true);
                    try { Thread.Sleep(30); } finally { Native.Button(button, false); }
                    Thread.Sleep(40);
                }
            }
            finally { if (mods.Length > 0) Native.KeyUp(mods); }
        }
        public void Wheel(int notches) { Check(); Native.Wheel(notches); }
        public void Move(int x, int y) { Check(); Native.Move(x, y); }
        public void Drag(int x1, int y1, int x2, int y2)
        {
            Check(); Native.Move(x1, y1); Sleep(0.1);
            Native.Button("left", true);
            try
            {
                Sleep(0.15);
                for (int i = 1; i <= 15; i++) { Native.Move(x1 + (x2 - x1) * i / 15, y1 + (y2 - y1) * i / 15); Sleep(0.015); }
                Sleep(0.15);
            }
            finally { Native.Button("left", false); }
        }
        public void Type(string text, string mods) { Check(); Native.Type(text, mods, Check); }
        public void KeyDown(string keys) { Check(); Native.KeyDown(keys); }
        public void KeyUp(string keys) { Native.KeyUp(keys); }
        public void Paste(string text)
        {
            Check();
            if (text.Length == 0) return;
            Clipboard.SetDataObject(text, true, 10, 50);
            Sleep(0.1);
            Native.Type("v", "\ue021", Check);
            Sleep(0.15);
        }

        public void Highlight(int x, int y, int w, int h, double sec)
        {
            using (Frame f = new Frame(new Rectangle(x, y, w, h)))
            {
                f.Show();
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < sec) { Check(); Application.DoEvents(); Thread.Sleep(15); }
            }
            Application.DoEvents(); Thread.Sleep(60); // 枠が消えてから次の検索へ
        }
        public void Popup(string msg, string title) { Check(); MessageBox.Show(msg, title, MessageBoxButtons.OK, MessageBoxIcon.Information); }
        public void Log(string s) { log(s); }

        /// <summary>クリックを邪魔しない赤枠</summary>
        sealed class Frame : Form
        {
            public Frame(Rectangle r)
            {
                AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
                TopMost = true; StartPosition = FormStartPosition.Manual; r.Inflate(4, 4); Bounds = r;
                BackColor = Color.Red;
                Region rg = new Region(new Rectangle(0, 0, r.Width, r.Height));
                rg.Exclude(new Rectangle(4, 4, r.Width - 8, r.Height - 8)); Region = rg;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x20; return p; }
            }
        }
    }
}
