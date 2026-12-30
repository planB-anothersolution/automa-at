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
        sealed class Shot { public Pixels P; public Point Mouse; }
        enum Kind { Down, Up, Wheel, Code, Undo, End }
        sealed class Ev { public Kind K; public string Button; public Point P; public int Delta; public long T; public Shot[] Shots; public string Text; public UiaItem Item; }
        public sealed class Step { public string Code; public Bitmap Thumb; public List<string> Files = new List<string>(); }

        readonly string dir; readonly Action changed; readonly Func<Rectangle> ignore;
        readonly List<Shot> ring = new List<Shot>(); readonly Queue<Ev> queue = new Queue<Ev>();
        readonly Thread grab, work, ask; volatile UiaItem under; readonly Native.MouseHook hook; volatile bool ending; readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Rectangle[] monitors; Rectangle vs;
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
                    Shot s = new Shot(); s.Mouse = Native.Cursor();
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
                        if (!Near(w.P, last, 60)) { Add("hover", w); last = w.P; }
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

        void Add(string verb, Ev e) { Step s = new Step(); s.Code = verb + "(" + Mark(s, e.Shots, e.P, e.Item) + ")" + Warn(s); Push(s); }
        void Drag(Ev from, Point to) { Step s = new Step(); string a = Mark(s, from.Shots, from.P, from.Item); s.Code = "dragDrop(" + a + ", " + Mark(s, from.Shots, to, null) + ")" + Warn(s); Push(s); }
        bool vague; string Warn(Step s) { bool v = vague; vague = false; return v ? "  # 注意: 似た場所が複数あります" : ""; }
        void Push(Step s) { lock (Steps) Steps.Add(s); changed(); }

        /// <summary>その場所の目印を画像に保存し、コードでの書き方を返す</summary>
        string Mark(Step step, Shot[] shots, Point p, UiaItem item)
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
                try { if (Matcher.Find(Cropper.Cut(shots[i].P, c.Box), Cropper.Cut(now, c.Box), 0.55).Count > 0) now = shots[i].P; } catch (ScriptError) { }
                break;
            }
            Pixels cut = Cropper.Cut(now, c.Box); string name = Names.Free(dir, item == null ? null : item.Name, "rec");
            Bitmap b = ToBitmap(cut); b.Save(Path.Combine(dir, name), ImageFormat.Png); step.Files.Add(Path.Combine(dir, name));
            if (step.Thumb == null) step.Thumb = b; else b.Dispose();
            if (c.Count != 1) vague = true;
            return "Pattern(\"" + name + "\").similar(0.85)" + (c.Dx != 0 || c.Dy != 0 ? ".targetOffset(" + c.Dx + ", " + c.Dy + ")" : "");
        }
        internal static Bitmap ToBitmap(Pixels p)
        {
            Bitmap b = new Bitmap(p.W, p.H, PixelFormat.Format24bppRgb); BitmapData d = b.LockBits(new Rectangle(0, 0, p.W, p.H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            for (int y = 0; y < p.H; y++) Marshal.Copy(p.D, y * p.W * 3, new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), p.W * 3);
            b.UnlockBits(d); return b;
        }

        /// <summary>止めて、残りを処理し終えるまで待つ</summary>
        public void Finish() { if (ending) return; hook.Dispose(); ending = true; Ev e = new Ev(); e.K = Kind.End; Put(e); work.Join(15000); grab.Join(2000); ask.Join(1000); }
        public void Dispose() { Finish(); lock (Steps) foreach (Step s in Steps) if (s.Thumb != null) s.Thumb.Dispose(); }

        public static string Quote(string s)
        {
            StringBuilder b = new StringBuilder("\"");
            foreach (char c in s.Replace("\r\n", "\n")) { if (c == '\\' || c == '"') b.Append('\\').Append(c); else if (c == '\n') b.Append("\\n"); else if (c == '\t') b.Append("\\t"); else b.Append(c); }
            return b.Append('"').ToString();
        }
    }

    /// <summary>記録中に右下へ出しておく小さな操作パネル</summary>
    internal sealed class RecordPanel : Form
    {
        readonly Recorder rec; readonly Label count = new Label(), last = new Label(); readonly PictureBox pic = new PictureBox(); readonly TextBox text = new TextBox();
        readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer(); readonly Native.StopKey stop; IntPtr target; Rectangle area; int shown = -1; string error;
        public Recorder Recorder { get { return rec; } }

        public RecordPanel(string dir, Font font)
        {
            Font = font; Text = "記録中 - オートマ"; AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(340, 236);
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = MinimizeBox = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            count.SetBounds(12, 10, 220, 22); count.Text = "● 記録中： 0 件"; count.ForeColor = Color.Firebrick;
            pic.SetBounds(12, 36, 96, 48); pic.SizeMode = PictureBoxSizeMode.Zoom; pic.BackColor = Color.White; pic.BorderStyle = BorderStyle.FixedSingle;
            last.SetBounds(116, 36, 212, 50); last.Text = "いつもどおりクリックしてください。";
            Label l = new Label(); l.Text = "文字の入力（パスワードは入れないこと）"; l.SetBounds(12, 94, 320, 20); l.ForeColor = Color.DimGray;
            text.SetBounds(12, 116, 226, 26);
            Button put = Btn("入力", 244, 114, 84); put.Click += delegate { if (text.Text.Length > 0) { string s = text.Text; if (Send(s, false)) text.Clear(); } };
            Button en = Btn("Enter", 12, 150, 74), tab = Btn("Tab", 92, 150, 74), esc = Btn("Esc", 172, 150, 74);
            en.Click += delegate { Send("\n", true); }; tab.Click += delegate { Send("\t", true); }; esc.Click += delegate { Send("\u001b", true); };
            Button un = Btn("1つ取り消す", 12, 194, 110); un.Click += delegate { rec.UndoLast(); };
            Button end = Btn("■ 記録を終わる", 188, 194, 140); end.Click += delegate { Close(); };
            Controls.AddRange(new Control[] { count, pic, last, l, text, put, en, tab, esc, un, end }); AcceptButton = put;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea; Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
            rec = new Recorder(dir, delegate { return area; }, delegate { if (IsHandleCreated) try { BeginInvoke(new Action(Fresh)); } catch (InvalidOperationException) { } });
            stop = new Native.StopKey(delegate { try { BeginInvoke(new Action(Close)); } catch (InvalidOperationException) { } });
            watch.Interval = 100; watch.Tick += delegate { IntPtr w = Native.Foreground(); if (w != IntPtr.Zero && !Native.IsMine(w)) target = w; }; watch.Start();
        }
        Button Btn(string t, int x, int y, int w) { Button b = new Button(); b.Text = t; b.SetBounds(x, y, w, 30); return b; }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e); Rectangle wa = Screen.PrimaryScreen.WorkingArea; Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12); area = Bounds;
            Native.HideFromCapture(Handle);
            if (!rec.HookOk) { last.Text = "マウスの操作を読み取れません。セキュリティ設定で禁止されている可能性があります。"; last.ForeColor = Color.Firebrick; }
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
                int n = rec.Steps.Count; count.Text = "● 記録中： " + n + " 件";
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
