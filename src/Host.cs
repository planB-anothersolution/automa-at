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
    public sealed partial class Host
    {
        readonly string dir; readonly Action<string> log;
        volatile bool stop, frozen;
        internal void Freeze() { frozen = true; }
        readonly Dictionary<string, KeyValuePair<DateTime, Pixels>> cache = new Dictionary<string, KeyValuePair<DateTime, Pixels>>();

        public Host(string bundleDir, Action<string> logger) { dir = bundleDir; log = logger; }

        public void RequestStop() { stop = true; }
        public bool Stopping { get { return stop; } }
        public void Check() { while (frozen) Thread.Sleep(500); if (stop) throw new StopException(); if (parent != null) parent.Check(); }
        /// <summary>オートマ自身の窓にだけ、入力もクリックもする（自己診断用）</summary>
        internal bool OnlyMine;
        void Guard() { if (OnlyMine && !Native.IsMine(Native.Foreground())) throw new ScriptError("別の窓（" + Native.Front() + "）が手前にあるため、入力せずに止めました。"); }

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

        void GuardAt(int x, int y) { if (OnlyMine && Native.ProcessAt(new Point(x, y)) != Process.GetCurrentProcess().Id) throw new ScriptError("押す場所に別の窓（" + Native.WhoIsAt(new Point(x, y)) + "）があるため、クリックせずに止めました。"); }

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
                if (!moved && sw.Elapsed.TotalSeconds >= Math.Min(1.0, timeout / 3)) { moved = true; Nudge(name, s, t, sim); }
                Sleep(0.1);
            }
        }

        // ---- 手がかりで探す（優先順位はここ） ----
        /// <summary>見つからなかった理由。方法ごとに1つ</summary>
        public string Why = "";
        bool chosen; // openChrome( ) でページを選んだか。選んだら、前から開いていたタブは使わない
        bool dom; // 直前の操作が専用Chromeのタブ相手か。文字の送り先を決める

        public bool HasClue(string name) { string p = File_(name); return p != null && File.Exists(Clue.PathOf(p)); }
        string File_(string name) { string p = Path.Combine(dir, name); return File.Exists(p) ? p : File.Exists(p + ".png") ? p + ".png" : null; }

        /// <summary>
        /// order の順（ふつうは dom,ui,image）に試す。先の方法に見つける時間を与えてから、次の方法も加えていく。
        /// どの方法も「1つに決まったとき」だけ採用する。
        /// </summary>
        public Hit Locate(string name, double sim, bool hasOff, int ox, int oy, string uiName, string uiKind, int ax, int ay, int aw, int ah, bool whole, double timeout, string order)
        {
            string path = File_(name); JObj clue = path == null ? null : Clue.Load(path); if (clue == null) clue = new JObj();
            JObj di = clue.Obj("dom"), ui = clue.Obj("ui"), im = clue.Obj("image"), sh = clue.Obj("shift") ?? new JObj();
            if (uiName.Length > 0) ui = new JObj().Set("name", uiName).Set("type", uiKind);
            int bx = im == null ? 0 : im.Int("dx"), by = im == null ? 0 : im.Int("dy"); if (sim < 0) sim = im != null && im.ContainsKey("similar") ? (double)im["similar"] : 0.7; if (!hasOff) { ox = bx; oy = by; }
            int sx = sh.Int("dx") + ox - bx, sy = sh.Int("dy") + oy - by; // コードで位置を動かしたら、部品で見つけたときも同じだけ動かす
            Rectangle rc = Rectangle.Intersect(new Rectangle(ax, ay, aw, ah), SystemInformation.VirtualScreen);
            Dictionary<string, string> why = new Dictionary<string, string>(); List<string> plan = new List<string>();
            foreach (string k in order.Split(',')) { if (k == "dom" && di != null && di.List("find").Count > 0 && whole) plan.Add(k); if (k == "ui" && ui != null) plan.Add(k); if (k == "image" && path != null) plan.Add(k); }
            if (plan.Contains("dom") && plan.Remove("image")) { if (Clue.InTable(clue)) why["表"] = "表の中のボタンは同じ見た目が並ぶので、画像では探しません"; else plan.Add("image"); }
            if (path == null && plan.Count == 0) throw new ScriptError("画像ファイルがありません: " + name + "（フォルダ: " + dir + "）");
            Stopwatch sw = Stopwatch.StartNew(); bool nudged = false; Hit hit = null; double step = Math.Min(2.5, timeout / Math.Max(1, plan.Count)); int tried = 0;
            while (true)
            {
                Check(); double t = sw.Elapsed.TotalSeconds; int skip = 0;
                for (int i = 0; i < plan.Count && hit == null; i++)
                {
                    string note = "";
                    if (t < timeout && t < (i - skip) * step) break;
                    tried = Math.Max(tried, i + 1);
                    if (plan[i] == "dom")
                    {
                        Cdp c = Cdp.Get(false); if (c == null) { note = "専用Chromeが開いていません"; skip++; }
                        else { c.Settle(Check); Cdp.Found f = c.Find(di, chosen, out note); if (f != null) { hit = new Hit(0, 0, 0, 0, 1); hit.By = "dom"; hit.Dom = f; hit.Clue = di; hit.Dx = sx; hit.Dy = sy; log("[" + Path.GetFileNameWithoutExtension(name) + "] XPath/CSS: " + f.Used); } }
                    }
                    else if (plan[i] == "ui")
                    {
                        UiaItem u = Part(ui, rc, false, out note); if (u != null) { hit = new Hit(u.Box.X, u.Box.Y, u.Box.Width, u.Box.Height, 1); hit.By = "ui"; hit.Dx = sx; hit.Dy = sy; log("[" + Path.GetFileNameWithoutExtension(name) + "] UI Automation: " + u.Type + "「" + u.Name + "」"); }
                    }
                    else
                    {
                        Hit[] h = Search(name, sim, rc.X, rc.Y, rc.Width, rc.Height, 0);
                        if (h.Length == 0 && !nudged) { nudged = true; Pixels p; using (Bitmap bm = Shot(rc)) p = Pixels.From(bm, rc.X, rc.Y); if (Nudge(name, p, Image(name), sim)) { Sleep(0.25); h = Search(name, sim, rc.X, rc.Y, rc.Width, rc.Height, 0); } }
                        if (h.Length == 1) { hit = h[0]; hit.Dx = ox; hit.Dy = oy; log("[" + Path.GetFileNameWithoutExtension(name) + "] 画像: 一致 " + hit.Score.ToString("0.000")); }
                        else note = h.Length == 0 ? "見つかりません（必要 " + sim.ToString("0.00") + "）" : "似た場所が " + h.Length + " か所あり、どれか決められません";
                    }
                    if (note.Length > 0) why[plan[i]] = note;
                }
                if (hit != null) return hit;
                if (t >= timeout) break;
                Sleep(0.15);
            }
            string s = ""; foreach (string k in plan) { string n; if (why.TryGetValue(k, out n)) s += "\r\n  ・" + (k == "dom" ? "XPath/CSS" : k == "ui" ? "UI Automation" : "画像") + ": " + n; } if (why.ContainsKey("表")) s += "\r\n  ・画像: " + why["表"]; Why = s; return null;
        }

        UiaItem Part(JObj ui, Rectangle area, bool test, out string note)
        {
            Check(); IntPtr front = Native.Foreground(); int me = Native.IsMine(front) && !test ? -2 : Process.GetCurrentProcess().Id;
            Stopwatch sw = Stopwatch.StartNew(); UiaItem r = null; string why = "Windowsから部品の情報を取れませんでした"; bool late = false;
            Thread t = new Thread(delegate() { try { string s; UiaItem f = UiaItem.Find(ui, area, front, me, test, delegate { return late; }, out s); r = f; why = s; } catch (Exception) { } });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.MTA); t.Start();
            while (!t.Join(30)) { if (stop || sw.ElapsedMilliseconds > 8000) { late = true; break; } if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) Application.DoEvents(); }
            Check(); note = late ? "部品を探すのに時間がかかりすぎました" : why; return late ? null : r;
        }
        public string TestPart(JObj ui) { string n; return Part(ui, SystemInformation.VirtualScreen, true, out n) != null ? "1つに決まる" : n; }

        // ---- 専用Chromeのタブへの操作（マウスは動かさない。窓が隠れていてもよい） ----
        static int CdpMods(string m) { int r = 0; foreach (char c in m) r |= c == '\ue022' ? 1 : c == '\ue021' ? 2 : c == '\ue023' ? 4 : c == '\ue020' ? 8 : 0; return r; }
        /// <summary>button が空なら、マウスを乗せるだけ</summary>
        public void DomClick(Hit h, string button, int count, string mods)
        {
            Stopwatch sw = Stopwatch.StartNew(); string why = "";
            while (true)
            {
                Check(); Cdp c = Cdp.Get(false); if (c == null) throw new ScriptError("専用Chromeが閉じられました。");
                try
                {
                    c.Settle(Check);
                    if (h.Dom == null) h.Dom = c.Find(h.Clue, out why);
                    if (h.Dom != null) { double[] at = c.Aim(h.Dom, h.Dx, h.Dy, out why); if (at != null) { c.Mouse(h.Dom, at, button, count, CdpMods(mods), button.Length > 0); dom = true; return; } }
                }
                catch (Cdp.CdpError e) { h.Dom = null; why = e.Message; } // ページが描き直された。もう一度探す
                if (sw.Elapsed.TotalSeconds > 8) throw new ScriptError("要素を押せません: " + why);
                Sleep(0.15);
            }
        }
        public void DomSelect(Hit h, string text)
        {
            Cdp c = Cdp.Get(false); if (c == null || h.By != "dom") throw new ScriptError("select( ) は、専用Chromeで記録した選択欄にだけ使えます。");
            string e = c.Select(h.Dom, text); if (e.Length > 0) throw new ScriptError(e); dom = true;
        }
        public void DomMark(Hit h, double sec) { Cdp c = Cdp.Get(false); if (c != null) { c.Mark(h.Dom, (int)(sec * 1000)); Sleep(sec); } }
        public void OpenChrome(string url)
        {
            Cdp c = Cdp.Get(true); if (!chosen) { c.Age(); chosen = true; } c.Open(url, Check); dom = true;
            RaiseChrome(c);
        }
        public static void RaiseChrome(Cdp c)
        {
            foreach (Process p in Process.GetProcesses()) using (p) { try { if (p.Id == c.ProcessId && p.MainWindowHandle != IntPtr.Zero) Native.Raise(p.MainWindowHandle); } catch (InvalidOperationException) { } }
        }

        bool Nudge(string name, Pixels s, Pixels t, double sim)
        {
            Point c = Native.Remote && last.HasValue ? last.Value : Native.Cursor(); // リモートでは引き戻されても「乗ったまま」の見た目が残ることがある
            foreach (Hit n in Matcher.Find(s, t, Math.Max(0.4, sim - 0.3)))
            {
                if (!Rectangle.Inflate(new Rectangle(n.X, n.Y, n.W, n.H), 12, 12).Contains(c)) continue;
                Rectangle v = SystemInformation.VirtualScreen; int ny = n.Y + n.H + 60 < v.Bottom ? n.Y + n.H + 60 : n.Y - 60;
                aim = new Point(c.X, Math.Max(v.Y, ny)); Native.Move(aim.Value.X, aim.Value.Y); log("マウスが " + name + " に乗っていたので、脇へどけて探し直します。"); return true;
            }
            return false;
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
            Check(); dom = false; GuardAt(x, y);
            Native.Move(x, y); aim = new Point(x, y); Sleep(0.08);
            try
            {
                if (mods.Length > 0) Native.KeyDown(mods);
                for (int i = 0; i < count; i++)
                {
                    GuardAt(x, y); Native.Press(button, x, y); Thread.Sleep(40);
                }
            }
            finally { if (mods.Length > 0) Native.KeyUp(mods); }
        }
        public void Wheel(int notches) { Check(); Cdp c = dom ? Cdp.Get(false) : null; if (c != null) c.Wheel(notches); else Native.Wheel(notches, Native.Remote ? aim : null); }
        static Point? last; Point? at; Point? aim { get { return at; } set { at = value; last = value; } } bool told; // 最後にマウスを動かした場所／引き戻しを知らせたか
        public void Move(int x, int y)
        {
            Check(); dom = false; Native.Move(x, y); aim = new Point(x, y); if (!Native.Remote) return;
            Sleep(0.08); Point p = Native.Cursor(); if (told || (Math.Abs(p.X - x) <= 1 && Math.Abs(p.Y - y) <= 1)) return;
            told = true; log("リモート接続のため、マウスが手元の位置へ引き戻されました。乗せるだけの操作（hover）は効かないことがあります。");
        }
        public void Drag(int x1, int y1, int x2, int y2)
        {
            Check(); dom = false; GuardAt(x1, y1); GuardAt(x2, y2); Native.Move(x1, y1); aim = new Point(x2, y2); Sleep(0.1);
            Native.Button("left", true, x1, y1);
            try
            {
                Sleep(0.15);
                for (int i = 1; i <= 15; i++) { Native.Move(x1 + (x2 - x1) * i / 15, y1 + (y2 - y1) * i / 15); Sleep(0.015); }
                Sleep(0.15);
            }
            finally { Native.Button("left", false, x2, y2); }
        }
        public void Type(string text, string mods)
        {
            Check(); Cdp c = dom ? Cdp.Get(false) : null;
            if (c != null) try { c.Type(text, CdpMods(mods), Check); } catch (Cdp.CdpError e) { throw new ScriptError("ブラウザに入力できませんでした: " + e.Message); }
            else { Guard(); Native.Type(text, mods, delegate { Check(); Guard(); }); }
        }
        public void KeyDown(string keys) { Check(); Native.KeyDown(keys); }
        public void KeyUp(string keys) { Native.KeyUp(keys); }
        public void Paste(string text)
        {
            Check();
            if (text.Length == 0) return;
            Cdp c = dom ? Cdp.Get(false) : null; if (c != null) { c.Insert(text); return; }
            Guard(); IntPtr to = Native.Foreground(); Clipboard.SetDataObject(text, true, 10, 50);
            Sleep(0.1); Guard(); if (Native.Foreground() != to) throw new ScriptError("別の窓が手前に出たため、貼り付けずに止めました。");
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
        public void Popup(string msg, string title) { Check(); Ui.Tell(null, msg, title, false); }
        public void Log(string s) { log(s); }

        /// <summary>クリックを邪魔しない赤枠</summary>
        sealed class Frame : Form
        {
            public Frame(Rectangle r)
            {
                AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
                TopMost = true; StartPosition = FormStartPosition.Manual; r.Inflate(4, 4); Bounds = r;
                BackColor = Ui.Red4;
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
