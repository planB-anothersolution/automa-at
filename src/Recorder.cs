using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>
    /// 操作の記録。見ているのはマウスだけで、キーボードは監視しない（文字は記録パネルから入れる）。
    /// 画面を少し前から撮り続けておき、「押す前」の見た目を目印に使う。
    /// </summary>
    internal sealed class Recorder : IDisposable
    {
        sealed class Shot { public Pixels P; public Point Mouse; public long T; }
        enum Kind { Down, Up, Wheel, Code, Undo, End }
        sealed class Ev { public Kind K; public string Button; public Point P; public int Delta; public long T; public Shot[] Shots; public string Text; public UiaItem Item; public bool Web; }
        sealed class Said { public long T; public JObj M; } // ページから届いた知らせ
        public sealed class Step { public string Code, Mark = "", Key = "", Option; public bool Strip; public Bitmap Thumb; public List<string> Files = new List<string>(); }

        readonly string dir; readonly Action changed; readonly Func<Rectangle> ignore;
        readonly List<Shot> ring = new List<Shot>(); readonly Queue<Ev> queue = new Queue<Ev>();
        readonly Thread grab, work, ask; volatile UiaItem under; readonly Native.MouseHook hook; volatile bool ending; readonly Stopwatch clock = Stopwatch.StartNew();
        readonly List<Said> said = new List<Said>(); volatile Cdp chrome; bool opened; readonly Rectangle[] monitors; Rectangle vs;
        public readonly List<Step> Steps = new List<Step>();
        public bool HookOk { get { return hook.Installed; } }
        public string LastError;

        public Recorder(string bundleDir, Func<Rectangle> ignoreArea, Action onChanged)
        {
            dir = bundleDir; ignore = ignoreArea; changed = onChanged; vs = SystemInformation.VirtualScreen;
            Screen[] a = Screen.AllScreens; monitors = new Rectangle[a.Length]; for (int i = 0; i < a.Length; i++) monitors[i] = a[i].Bounds;
            grab = new Thread(Grab); grab.IsBackground = true; grab.Start();
            work = new Thread(Work); work.IsBackground = true; work.Start();
            ask = new Thread(AskUnder); ask.IsBackground = true; ask.SetApartmentState(ApartmentState.MTA); ask.Start();
            hook = new Native.MouseHook(OnMouse);
        }

        void Grab()
        {
            while (!ending)
            {
                Stopwatch w = Stopwatch.StartNew();
                try
                {
                    Shot s = new Shot(); s.T = clock.ElapsedMilliseconds; s.Mouse = Native.Cursor();
                    using (Bitmap b = Host.Shot(vs)) s.P = Pixels.From(b, vs.X, vs.Y);
                    lock (ring)
                    {
                        // マウスが同じ辺りにいる間は最新の1枚に置き換える。こうすると、どれだけ長く乗せていても「乗る前」が残る
                        if (ring.Count > 1 && Near(ring[ring.Count - 1].Mouse, s.Mouse, 40) && Near(ring[ring.Count - 2].Mouse, s.Mouse, 40)) ring.RemoveAt(ring.Count - 1);
                        ring.Add(s); if (ring.Count > 10) ring.RemoveAt(0);
                    }
                }
                catch (ScriptError) { }
                Thread.Sleep((int)Math.Max(30, 150 - w.ElapsedMilliseconds));
            }
        }

        /// <summary>専用Chromeにつないで、ページの中の操作も受け取る</summary>
        public bool Browser { get { return chrome != null; } }
        public void UseChrome(bool launch) { Cdp c = Cdp.Get(launch); if (c == null || c == chrome) return; c.Age(); c.Reported += OnPage; chrome = c; }
        void OnPage(JObj m) { Said s = new Said(); s.T = clock.ElapsedMilliseconds; s.M = m; lock (said) { said.Add(s); if (said.Count > 200) said.RemoveAt(0); } }
        /// <summary>その時刻のクリックに当たる知らせを取り出す。少し遅れて届くので、短い間だけ待つ</summary>
        JObj Page(Ev e, string kind, int before, int after)
        {
            Stopwatch w = Stopwatch.StartNew(); int b = e.Button == "right" ? 2 : 0;
            while (true)
            {
                lock (said) foreach (Said s in said) if (s.M.Str("k") == kind && s.T >= e.T - before && s.T <= e.T + after && (kind != "down" || s.M.Int("button") == b)) { said.Remove(s); return s.M; }
                if (clock.ElapsedMilliseconds > e.T + after || w.ElapsedMilliseconds > after) return null; Thread.Sleep(20);
            }
        }

        /// <summary>
        /// マウスの下の部品を先に尋ねておく。押してから尋ねると、画面が切り替わって別の部品の答えが返るため。
        /// </summary>
        void AskUnder()
        {
            Point last = new Point(int.MinValue / 2, 0); long at = -9999;
            while (!ending)
            {
                Thread.Sleep(40); Point p = Native.Cursor(); long now = clock.ElapsedMilliseconds;
                if ((p == last && now - at < 500) || ignore().Contains(p)) continue;
                last = p; UiaItem i = UiaItem.FromPoint(p.X, p.Y); at = clock.ElapsedMilliseconds; if (i != null) i.At = at; under = i;
            }
        }

        // Windowsから直接呼ばれる。ここで時間を使うとマウス全体が重くなるので、積むだけ
        void OnMouse(int msg, int x, int y, int delta)
        {
            Ev e = new Ev(); e.P = new Point(x, y); e.T = clock.ElapsedMilliseconds;
            switch (msg)
            {
                case 0x201: e.K = Kind.Down; e.Button = "left"; break;
                case 0x202: e.K = Kind.Up; e.Button = "left"; break;
                case 0x204: e.K = Kind.Down; e.Button = "right"; break;
                case 0x205: e.K = Kind.Up; e.Button = "right"; break;
                case 0x20A: e.K = Kind.Wheel; e.Delta = delta; break;
                default: return;
            }
            if (e.K != Kind.Up) { if (ignore().Contains(e.P)) return; lock (ring) e.Shots = ring.ToArray(); UiaItem i = under; if (i != null && i.Box.Contains(e.P) && e.T - i.At < 2000) e.Item = i; }
            Cdp c = chrome; if (c != null && e.K != Kind.Up) e.Web = Native.ProcessAt(e.P) == c.ProcessId;
            Put(e);
        }
        void Put(Ev e) { lock (queue) { queue.Enqueue(e); Monitor.Pulse(queue); } }
        public void AddCode(string code) { Ev e = new Ev(); e.K = Kind.Code; e.Text = code; Put(e); }
        public void UndoLast() { Ev e = new Ev(); e.K = Kind.Undo; Put(e); }

        void Work()
        {
            Ev down = null, click = null; int wheel = 0; Ev wheelAt = null; Point last = new Point(int.MinValue / 2, 0); int dbl = Native.DoubleClickMs();
            while (true)
            {
                Ev e = null;
                lock (queue) { if (queue.Count == 0) Monitor.Wait(queue, 100); if (queue.Count > 0) e = queue.Dequeue(); }
                long now = e != null && e.K <= Kind.Wheel ? e.T : clock.ElapsedMilliseconds;
                try
                {
                    // 2回目のクリックが来ないと分かってから「クリック」を確定する
                    bool second = e != null && e.K == Kind.Down && e.Button == "left" && click != null && Near(e.P, click.P, 5) && now - click.T <= dbl;
                    bool holding = down != null && down.Text == "second"; // 2回目を押している最中
                    if (click != null && !second && !holding && !(e == null && now - click.T <= dbl + 80)) { Ev c = click; click = null; last = c.P; Add("click", c); }
                    if (wheel != 0 && (e == null ? now - wheelAt.T > 500 : e.K != Kind.Wheel || Math.Sign(e.Delta) != Math.Sign(wheel)))
                    {
                        Ev w = wheelAt; int n = Math.Max(1, (int)Math.Round(Math.Abs(wheel) / 120.0)); string d = wheel > 0 ? "WHEEL_UP" : "WHEEL_DOWN"; wheel = 0;
                        if (!w.Web && !Near(w.P, last, 60)) { Add("hover", w); last = w.P; }
                        Step s = new Step(); s.Code = "wheel(" + d + ", " + n + ")"; Push(s);
                    }
                    if (e == null) continue;
                    switch (e.K)
                    {
                        case Kind.Down: down = e; if (second) e.Text = "second"; break;
                        case Kind.Up:
                            if (down == null || down.Button != e.Button) { down = null; break; }
                            Ev b = down; down = null; last = e.P;
                            if (!Near(b.P, e.P, 10) && b.Button == "left") { if (click != null) { Ev c = click; click = null; Add("click", c); } Drag(b, e.P); }
                            else if (b.Button == "right") Add("rightClick", b);
                            else if (b.Text == "second") { Ev c = click ?? b; click = null; Add("doubleClick", c); }
                            else click = b;
                            break;
                        case Kind.Wheel: if (wheel == 0) wheelAt = e; wheel += e.Delta; wheelAt.T = e.T; break;
                        case Kind.Code: { Step s = new Step(); s.Code = e.Text; Push(s); break; }
                        case Kind.Undo:
                            lock (Steps) if (Steps.Count > 0) { Step s = Steps[Steps.Count - 1]; Steps.RemoveAt(Steps.Count - 1); foreach (string f in s.Files) File.Delete(f); }
                            changed(); break;
                        case Kind.End: return;
                    }
                }
                catch (Exception x) { LastError = x.Message; down = click = null; wheel = 0; if (e != null && e.K == Kind.End) return; changed(); }
            }
        }
        static bool Near(Point a, Point b, int d) { return Math.Abs((long)a.X - b.X) <= d && Math.Abs((long)a.Y - b.Y) <= d; }

        void Add(string verb, Ev e)
        {
            Step s = new Step(); JObj m = e.Web ? Page(e, "down", 300, 700) : null; vague = false;
            if (e.Web && m == null && verb == "click")
            {
                // 選択欄の選択肢はページの外の窓に出る。「選んだ結果」の知らせに置き換える
                JObj c = Page(e, "select", 300, 900); Step before = null; lock (Steps) if (Steps.Count > 0) before = Steps[Steps.Count - 1];
                if (c == null && before != null && before.Option != null) { before.Code = "select(" + before.Mark + ", " + Quote(before.Option) + ")"; before.Option = null; changed(); return; } // 同じ選択肢を選び直した
                if (c != null)
                {
                    lock (Steps) if (Steps.Count > 0 && Steps[Steps.Count - 1].Key == Key(c.Obj("info"))) { Step p = Steps[Steps.Count - 1]; p.Code = "select(" + p.Mark + ", " + Quote(c.Str("text")) + ")"; p.Option = null; changed(); return; }
                }
            }
            JObj info = m == null ? null : m.Obj("info"); string mark = Mark(s, e.Shots, e.P, e.Item, info); s.Mark = mark; if (info != null) { s.Key = Key(info); if (m.Str("text").Length > 0) s.Option = m.Str("text"); }
            s.Code = verb + "(" + mark + ")" + Warn(s); s.Strip = e.Web && m == null && verb == "click" && e.Item != null && e.Item.Type == "TabItem";
            if (info != null && (tabs.Add(m.Str("tab")) && m.Bool("old") || !opened)) { opened = true; string u = info.Str("url"); if (info.Bool("top") && u.Length > 0 && !u.StartsWith("about:")) { Step o = new Step(); o.Code = "openChrome(" + Quote(u) + ")";
                // 直前がChromeのタブを押した操作なら、openChrome( ) が代わりになる
                lock (Steps) if (Steps.Count > 0 && Steps[Steps.Count - 1].Strip) { foreach (string f in Steps[Steps.Count - 1].Files) File.Delete(f); Steps.RemoveAt(Steps.Count - 1); }
                Push(o); } }
            Push(s); pressed = e.T;
        }
        long pressed; // 直前に記録したクリックの時刻
        readonly HashSet<string> tabs = new HashSet<string>(); // 記録に出てきたタブ。前から開いていたタブへ移ったら openChrome( ) を入れる
        static string Key(JObj info) { return info == null ? "" : info.Str("url") + "|" + Json.Write(info.List("find"), -1); }
        void Drag(Ev from, Point to) { Step s = new Step(); string a = Mark(s, from.Shots, from.P, from.Item, null); s.Code = "dragDrop(" + a + ", " + Mark(s, from.Shots, to, null, null) + ")" + Warn(s); Push(s); }
        bool vague; string Warn(Step s) { bool v = vague; vague = false; return v ? "  # 注意: 似た場所が複数あります" : ""; }
        void Push(Step s) { lock (Steps) Steps.Add(s); changed(); }

        /// <summary>その場所の目印を画像に保存し、コードでの書き方を返す</summary>
        string Mark(Step step, Shot[] shots, Point p, UiaItem item, JObj page)
        {
            if (shots.Length == 0) throw new ScriptError("画面を読み取れなかったため、1つ記録できませんでした。");
            Rectangle mon = vs; foreach (Rectangle r in monitors) if (r.Contains(p)) mon = r;
            mon.Offset(-vs.X, -vs.Y); int x = p.X - vs.X, y = p.Y - vs.Y;
            Pixels now = shots[shots.Length - 1].P; Rectangle? part = null;
            if (item != null && item.GoodBox) { Rectangle r = item.Box; r.Offset(-vs.X, -vs.Y); if (mon.Contains(r)) part = r; }
            Cropper.Result c = Cropper.Choose(now, mon, x, y, part);
            // マウスが乗ると色が変わる部品のために、乗る前の見た目があればそちらを使う
            Rectangle around = Rectangle.Inflate(c.Box, 25, 25);
            for (int i = shots.Length - 2; i >= 0; i--)
            {
                Point m = shots[i].Mouse; m.Offset(-vs.X, -vs.Y); if (around.Contains(m)) continue;
                if (shots[i].T < pressed) break; // 前のクリックより古い画面は、もう変わっているかもしれない
                try { if (Matcher.Find(Cropper.Cut(shots[i].P, c.Box), Cropper.Cut(now, c.Box), 0.55).Count > 0) now = shots[i].P; } catch (ScriptError) { }
                break;
            }
            Pixels cut = Cropper.Cut(now, c.Box); string name = Names.Free(dir, page != null && Names.Clean(page.Str("name")) != null ? page.Str("name") : item == null ? null : item.Name, "rec");
            Bitmap b = ToBitmap(cut); b.Save(Path.Combine(dir, name), ImageFormat.Png); step.Files.Add(Path.Combine(dir, name));
            if (step.Thumb == null) step.Thumb = b; else b.Dispose();
            JObj clue = new JObj(); bool web = page != null && page.List("find").Count > 0, ui = item != null && item.Clue != null;
            if (web) clue.Set("dom", new JObj().Set("url", page.Str("url")).Set("top", page.Bool("top")).Set("find", page.List("find")));
            if (ui) clue["ui"] = item.Clue;
            clue["image"] = Clue.Image(0.85, c.Dx, c.Dy); string full = Path.Combine(dir, name); Clue.Save(full, clue); step.Files.Add(Clue.PathOf(full));
            if (c.Count != 1 && !web && !ui) vague = true; // 画像しか手がかりがなく、しかも似た場所がある
            return Quote(name);
        }
        internal static Bitmap ToBitmap(Pixels p)
        {
            Bitmap b = new Bitmap(p.W, p.H, PixelFormat.Format24bppRgb); BitmapData d = b.LockBits(new Rectangle(0, 0, p.W, p.H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            for (int y = 0; y < p.H; y++) Marshal.Copy(p.D, y * p.W * 3, new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), p.W * 3);
            b.UnlockBits(d); return b;
        }

        /// <summary>止めて、残りを処理し終えるまで待つ</summary>
        public void Finish() { if (ending) return; hook.Dispose(); if (chrome != null) chrome.Reported -= OnPage; ending = true; Ev e = new Ev(); e.K = Kind.End; Put(e); work.Join(15000); grab.Join(2000); ask.Join(1000); }
        public void Dispose() { Finish(); lock (Steps) foreach (Step s in Steps) if (s.Thumb != null) s.Thumb.Dispose(); }

        public static string Quote(string s)
        {
            StringBuilder b = new StringBuilder("\"");
            foreach (char c in s.Replace("\r\n", "\n")) { if (c == '\\' || c == '"') b.Append('\\').Append(c); else if (c == '\n') b.Append("\\n"); else if (c == '\t') b.Append("\\t"); else b.Append(c); }
            return b.Append('"').ToString();
        }
    }

    /// <summary>記録中に右下へ出しておく小さな操作パネル</summary>
    internal sealed class RecordPanel : Sheet
    {
        readonly Recorder rec; readonly Label count, last, web; readonly Shot pic = new Shot(); readonly TextBox text;
        readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer(); readonly Native.StopKey stop; IntPtr target; Rectangle area; int shown = -1; string error;
        public Recorder Recorder { get { return rec; } }

        /// <summary>直前の操作の目印。未接続などの印も角丸で描く</summary>
        sealed class Shot : Skin { Image im; public Image Image { get { return im; } set { im = value; Invalidate(); } } protected override void OnPaint(PaintEventArgs e) { Ui.Box(e.Graphics, ClientRectangle, Ui.S(10), Ui.Back, Color.Transparent, 0); Bitmap b = im as Bitmap; if (b != null) Gallery.Fit(e.Graphics, b, Rectangle.Inflate(ClientRectangle, -Ui.S(6), -Ui.S(6))); else Ui.Icon(e.Graphics, "target", (Width - Ui.S(22)) / 2f, (Height - Ui.S(22)) / 2f, Ui.S(22), Ui.Faint); } }

        public RecordPanel(string dir) : base("記録中 - オートマ", 360, 318)
        {
            TopMost = true; StartPosition = FormStartPosition.Manual; int m = Ui.S(16), w = ClientSize.Width - m * 2;
            count = Say("●  記録中： 0 件", m, Ui.S(12), w, Ui.Red); count.Font = Ui.Bold; count.Height = Ui.S(24);
            pic.SetBounds(m, Ui.S(42), Ui.S(104), Ui.S(58)); last = Say("いつもどおりクリックしてください。", m + Ui.S(114), Ui.S(42), w - Ui.S(114), Ui.Ink); last.Height = Ui.S(58); last.AutoEllipsis = true;
            Say("文字の入力（パスワードは入れないこと）", m, Ui.S(110), w, Ui.Sub);
            Pill put = new Pill("入力", null, Look.Tonal, Ui.Blue); put.Location = new Point(m + w - put.Width, Ui.S(137)); Field f = new Field("", false); text = f.Box; f.SetBounds(m, Ui.S(136), w - put.Width - Ui.S(8), Ui.S(36));
            put.Click += delegate { if (text.Text.Length > 0) { string s = text.Text; if (Send(s, false)) text.Clear(); } };
            Pill en = new Pill("Enter", Look.Line), tab = new Pill("Tab", Look.Line), esc = new Pill("Esc", Look.Line); int x = m; foreach (Pill p in new Pill[] { en, tab, esc }) { p.Location = new Point(x, Ui.S(180)); x += p.Width + Ui.S(8); }
            en.Click += delegate { Send("\n", true); }; tab.Click += delegate { Send("\t", true); }; esc.Click += delegate { Send("\u001b", true); };
            Pill go = new Pill("開く", "web", Look.Plain, Ui.Blue); go.Location = new Point(m + w - go.Width, Ui.S(222)); go.Click += delegate { Link(true); }; web = Say("専用Chrome：未接続", m, Ui.S(230), w - go.Width - Ui.S(8), Ui.Sub);
            Pill un = new Pill("取り消す", "undo", Look.Plain, Ui.Blue), end = new Pill("記録を終わる", "stop", Look.Fill, Ui.Red); un.Click += delegate { rec.UndoLast(); }; end.Click += delegate { Close(); };
            Controls.AddRange(new Control[] { pic, f, put, en, tab, esc, go }); Foot(new Pill[] { un }, new Pill[] { end }); un.Left = Ui.S(8); end.Left = m + w - end.Width; AcceptButton = put; ActiveControl = text;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea; Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
            rec = new Recorder(dir, delegate { return area; }, delegate { if (IsHandleCreated) try { BeginInvoke(new Action(Fresh)); } catch (InvalidOperationException) { } });
            stop = new Native.StopKey(delegate { try { BeginInvoke(new Action(Close)); } catch (InvalidOperationException) { } });
            watch.Interval = 100; watch.Tick += delegate { IntPtr h = Native.Foreground(); if (h != IntPtr.Zero && !Native.IsMine(h)) target = h; }; watch.Start();
        }
        /// <summary>専用Chromeにつなぐ。時間がかかるので裏で行う</summary>
        void Link(bool launch)
        {
            if (rec.Browser) return; if (launch) web.Text = "専用Chrome：開いています…";
            Thread t = new Thread(delegate()
            {
                string e = null; try { rec.UseChrome(launch); } catch (Exception x) { e = x.Message; }
                try { BeginInvoke(new Action(delegate { web.Text = rec.Browser ? "専用Chrome：接続中" : "専用Chrome：未接続"; web.ForeColor = rec.Browser ? Ui.Green : Ui.Sub; if (e != null) last.Text = e; })); } catch (InvalidOperationException) { }
            });
            t.IsBackground = true; t.Start();
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e); Rectangle wa = Screen.PrimaryScreen.WorkingArea; Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12); area = Bounds;
            Native.HideFromCapture(Handle); Link(false);
            if (!rec.HookOk) { last.Text = "マウスの操作を読み取れません。セキュリティ設定で禁止されている可能性があります。"; last.ForeColor = Ui.Red; }
        }
        protected override void OnMove(EventArgs e) { base.OnMove(e); area = Bounds; }

        /// <summary>さっきまで操作していた窓へ実際に入力し、同じことをコードに残す</summary>
        bool Send(string s, bool key)
        {
            if (target == IntPtr.Zero) { last.Text = "先に、入力したい場所をクリックしてください。"; return false; }
            Enabled = false;
            try
            {
                Native.SetForeground(target); Stopwatch w = Stopwatch.StartNew();
                while (w.ElapsedMilliseconds < 1500 && Native.Foreground() != target) Pump(30);
                if (Native.Foreground() != target) { last.Text = "元の窓に戻れませんでした。入力していません。"; return false; }
                Pump(200); Host h = new Host(".", delegate { }); string code;
                bool ascii = true; foreach (char c in s) if (c > 126 || (c < 32 && !key)) ascii = false;
                if (key) { h.Type(s, ""); code = "type(Key." + (s == "\n" ? "ENTER" : s == "\t" ? "TAB" : "ESC") + ")"; }
                else if (ascii) { h.Type(s, ""); code = "type(" + Recorder.Quote(s) + ")"; }
                else { h.Paste(s); code = "paste(" + Recorder.Quote(s) + ")"; }
                rec.AddCode(code); return true;
            }
            catch (ScriptError e) { last.Text = e.Message; return false; }
            finally { Enabled = true; }
        }
        static void Pump(int ms) { Stopwatch w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(10); } }

        void Fresh()
        {
            if (IsDisposed) return;
            lock (rec.Steps)
            {
                int n = rec.Steps.Count; count.Text = "●  記録中： " + n + " 件";
                if (rec.LastError != error) { error = rec.LastError; last.Text = error; shown = n; return; }
                if (n == shown && n > 0) return; shown = n; Recorder.Step s = n > 0 ? rec.Steps[n - 1] : null;
                pic.Image = s == null ? null : s.Thumb; last.Text = s == null ? "いつもどおりクリックしてください。" : s.Code;
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e); watch.Stop(); stop.Dispose(); pic.Image = null; count.Text = "まとめています…"; Refresh(); rec.Finish();
        }
    }
}
