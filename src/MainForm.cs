using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace AutomaAt
{
    internal sealed class MainForm : Form
    {
        readonly TextBox code = new TextBox(), logBox = new TextBox();
        readonly FlowLayoutPanel images = new FlowLayoutPanel();
        readonly ToolStrip bar = new ToolStrip();
        readonly ToolTip tip = new ToolTip();
        string file; bool dirty, running, loading;

        public MainForm(string open)
        {
            AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Meiryo UI", 9.5f); ClientSize = new Size(980, 640); StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;

            Add("新規", delegate { NewFile(); }); Add("開く", delegate { OpenDialog(); }); Add("保存", delegate { Save(); });
            bar.Items.Add(new ToolStripSeparator());
            Add("● 画像を撮る", delegate { CaptureImage(); }); Add("▶ 実行 (F5)", delegate { RunScript(); });
            bar.Items.Add(new ToolStripSeparator());
            Add("自己診断", delegate { Diagnose(); });
            ToolStripLabel hint = new ToolStripLabel("実行中の停止： Shift+Alt+C"); hint.Alignment = ToolStripItemAlignment.Right; hint.ForeColor = Color.Firebrick; bar.Items.Add(hint);
            bar.GripStyle = ToolStripGripStyle.Hidden; bar.Padding = new Padding(6, 4, 6, 4);

            code.Multiline = true; code.AcceptsTab = false; code.AcceptsReturn = true; code.ScrollBars = ScrollBars.Both; code.WordWrap = false; code.HideSelection = false;
            code.Font = new Font("MS Gothic", 12f); code.Dock = DockStyle.Fill; code.MaxLength = 0;
            code.TextChanged += delegate { if (!loading) { dirty = true; ShowTitle(); } };
            logBox.Multiline = true; logBox.ReadOnly = true; logBox.ScrollBars = ScrollBars.Vertical; logBox.Dock = DockStyle.Bottom; logBox.Height = 170;
            logBox.BackColor = Color.FromArgb(32, 33, 36); logBox.ForeColor = Color.Gainsboro; logBox.Font = new Font("MS Gothic", 10.5f);
            images.Dock = DockStyle.Right; images.Width = 210; images.AutoScroll = true; images.FlowDirection = FlowDirection.TopDown; images.WrapContents = false; images.BackColor = Color.WhiteSmoke; images.Padding = new Padding(8);
            Splitter s1 = new Splitter(); s1.Dock = DockStyle.Bottom; Splitter s2 = new Splitter(); s2.Dock = DockStyle.Right;
            Controls.Add(code); Controls.Add(s2); Controls.Add(images); Controls.Add(s1); Controls.Add(logBox); Controls.Add(bar);

            FormClosing += delegate(object o, FormClosingEventArgs e) { if (running || !ConfirmDiscard()) e.Cancel = true; };
            if (open != null) Shown += delegate { Try(delegate { Load(Runner.ResolveScript(open)); }); }; else SetText("from at import *\r\n\r\n");
            Log("オートマ " + App.Version + "　まず「自己診断」、次に「開く」で .py を選んでください。");
            ShowTitle();
        }

        void Add(string text, EventHandler h) { ToolStripButton b = new ToolStripButton(text); b.DisplayStyle = ToolStripItemDisplayStyle.Text; b.Click += h; bar.Items.Add(b); }
        void Log(string s)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Log), s); return; }
            logBox.AppendText(s + "\r\n");
        }
        void Try(Action a)
        {
            try { a(); }
            catch (Exception e) { if (e is ScriptError || e is IOException || e is UnauthorizedAccessException) { Log("[エラー] " + e.Message); MessageBox.Show(this, e.Message, "オートマ", MessageBoxButtons.OK, MessageBoxIcon.Warning); } else throw; }
        }
        void ShowTitle() { Text = (dirty ? "* " : "") + (file == null ? "無題" : Path.GetFileName(file)) + " - オートマ " + App.Version; }
        void SetText(string t) { loading = true; code.Text = t; code.SelectionStart = t.Length; code.SelectionLength = 0; loading = false; dirty = false; }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.F5) { RunScript(); return true; }
            if (k == (Keys.Control | Keys.S)) { Save(); return true; }
            if (k == (Keys.Control | Keys.O)) { OpenDialog(); return true; }
            if (k == (Keys.Control | Keys.A) && code.Focused) { code.SelectAll(); return true; }
            if (k == Keys.Tab && code.Focused) { code.SelectedText = "    "; return true; }
            return base.ProcessCmdKey(ref m, k);
        }

        // ---- ファイル ----
        bool ConfirmDiscard()
        {
            if (!dirty) return true;
            DialogResult r = MessageBox.Show(this, "変更を保存しますか？", "オートマ", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            return r == DialogResult.No || (r == DialogResult.Yes && Save());
        }
        void NewFile() { if (running || !ConfirmDiscard()) return; file = null; SetText("from at import *\r\n\r\n"); ShowImages(); ShowTitle(); }
        void OpenDialog()
        {
            if (running || !ConfirmDiscard()) return;
            using (OpenFileDialog d = new OpenFileDialog()) { d.Filter = "スクリプト (*.py)|*.py"; if (d.ShowDialog(this) == DialogResult.OK) Try(delegate { Load(d.FileName); }); }
        }
        new void Load(string p)
        {
            string t = File.ReadAllText(p, Encoding.UTF8); file = p;
            SetText(Regex.Replace(t, "\r?\n", "\r\n")); code.SelectionStart = 0; ShowImages(); ShowTitle();
        }
        bool Save()
        {
            bool ok = false;
            Try(delegate
            {
                if (file == null)
                    using (SaveFileDialog d = new SaveFileDialog())
                    {
                        d.Title = "シナリオ名を決める（同じ名前の .at フォルダを作ります）"; d.FileName = "scenario"; d.Filter = "シナリオ|*"; d.OverwritePrompt = false;
                        if (d.ShowDialog(this) != DialogResult.OK) return;
                        string name = Path.GetFileNameWithoutExtension(d.FileName), dir = Path.Combine(Path.GetDirectoryName(d.FileName), name + ".at");
                        if (Directory.Exists(dir)) throw new ScriptError("同じ名前のシナリオがあります: " + dir);
                        Directory.CreateDirectory(dir); file = Path.Combine(dir, name + ".py");
                    }
                File.WriteAllText(file, code.Text.Replace("\r\n", "\n"), new UTF8Encoding(false)); dirty = false; ShowTitle(); ok = true;
            });
            return ok;
        }

        // ---- 画像一覧 ----
        void ShowImages()
        {
            foreach (Control c in new List<Control>(Each(images))) c.Dispose();
            images.Controls.Clear();
            if (file == null) return;
            foreach (string p in Directory.GetFiles(Path.GetDirectoryName(file), "*.png"))
            {
                string name = Path.GetFileName(p); Bitmap b;
                try { using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(p))) using (Bitmap raw = new Bitmap(ms)) b = new Bitmap(raw); }
                catch (ArgumentException) { continue; }
                PictureBox pic = new PictureBox(); pic.Image = b; pic.Width = images.Width - 45; pic.Height = Math.Min(90, Math.Max(30, b.Height + 6));
                pic.SizeMode = b.Width > pic.Width || b.Height > pic.Height ? PictureBoxSizeMode.Zoom : PictureBoxSizeMode.CenterImage;
                pic.BorderStyle = BorderStyle.FixedSingle; pic.BackColor = Color.White; pic.Cursor = Cursors.Hand; pic.Margin = new Padding(3, 3, 3, 0);
                tip.SetToolTip(pic, "ダブルクリックでコードに挿入\n" + b.Width + " x " + b.Height);
                pic.DoubleClick += delegate { Insert(name); };
                Label l = new Label(); l.Text = name; l.AutoSize = true; l.Margin = new Padding(3, 0, 3, 10);
                images.Controls.Add(pic); images.Controls.Add(l);
            }
        }
        static IEnumerable<Control> Each(Control p) { foreach (Control c in p.Controls) yield return c; }
        void Insert(string name) { code.SelectedText = "\"" + name + "\""; code.Focus(); }

        void CaptureImage()
        {
            if (running || (file == null && !Save())) return;
            Rectangle vs = SystemInformation.VirtualScreen; Bitmap shot = null; Rectangle sel = Rectangle.Empty;
            Hide();
            try { for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(20); } shot = Host.Shot(vs); using (Picker p = new Picker(shot, vs)) if (p.ShowDialog() == DialogResult.OK) sel = p.Selected; }
            catch (ScriptError e) { Log("[エラー] " + e.Message); }
            finally { Show(); Activate(); }
            if (shot == null) return;
            using (shot)
            {
                if (sel.Width < 4 || sel.Height < 4) return;
                using (Bitmap cut = shot.Clone(sel, PixelFormat.Format24bppRgb))
                {
                    string dir = Path.GetDirectoryName(file), name = AskName(cut, dir);
                    if (name == null) return;
                    Try(delegate
                    {
                        cut.Save(Path.Combine(dir, name), ImageFormat.Png);
                        int n = Matcher.Find(Pixels.From(shot, 0, 0), Pixels.From(cut, 0, 0), 0.85).Count;
                        Log(name + " を保存しました（" + sel.Width + " x " + sel.Height + "）。" + (n > 1 ? "[注意] 似た場所が画面に " + n + " か所あります。押し間違いを防ぐため、周りの文字も含めて撮り直すのがおすすめです。" : "画面内で一意です。"));
                    });
                    ShowImages();
                    if (code.Text.IndexOf("\"" + name + "\"", StringComparison.Ordinal) < 0) Insert(name); // 既にコードにある画像なら撮り直し扱い
                }
            }
        }

        string AskName(Bitmap cut, string dir)
        {
            using (Form f = new Form()) using (TextBox t = new TextBox()) using (PictureBox p = new PictureBox())
            {
                f.Font = Font; f.Text = "画像の名前"; f.ClientSize = new Size(360, 190); f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MinimizeBox = f.MaximizeBox = false; f.StartPosition = FormStartPosition.CenterParent;
                p.SetBounds(12, 12, 336, 90); p.Image = cut; p.BackColor = Color.WhiteSmoke; p.SizeMode = cut.Width > 336 || cut.Height > 90 ? PictureBoxSizeMode.Zoom : PictureBoxSizeMode.CenterImage;
                // コードに書いてあるのにまだ無い画像を、名前の候補にする
                string def = "image1.png"; int n = 1; while (File.Exists(Path.Combine(dir, def))) def = "image" + (++n) + ".png";
                foreach (Match m in Regex.Matches(code.Text, "\"([^\"\\\\/:*?<>|]+\\.png)\"")) if (!File.Exists(Path.Combine(dir, m.Groups[1].Value))) { def = m.Groups[1].Value; break; }
                t.SetBounds(12, 114, 336, 26); t.Text = def;
                Button ok = new Button(); ok.Text = "保存"; ok.SetBounds(168, 150, 86, 30); ok.DialogResult = DialogResult.OK;
                Button no = new Button(); no.Text = "やめる"; no.SetBounds(262, 150, 86, 30); no.DialogResult = DialogResult.Cancel;
                f.Controls.Add(t); f.Controls.Add(p); f.Controls.Add(ok); f.Controls.Add(no); f.AcceptButton = ok; f.CancelButton = no;
                while (f.ShowDialog(this) == DialogResult.OK)
                {
                    string s = t.Text.Trim(); if (!s.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) s += ".png";
                    if (s.Length <= 4 || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { MessageBox.Show(f, "使えない名前です。"); continue; }
                    if (File.Exists(Path.Combine(dir, s)) && MessageBox.Show(f, s + " を撮り直した画像で置き換えますか？", "確認", MessageBoxButtons.YesNo) != DialogResult.Yes) continue;
                    return s;
                }
                return null;
            }
        }

        // ---- 実行 ----
        void RunScript()
        {
            if (running || !Save()) return;
            Log("▶ " + Path.GetFileName(file) + "  " + DateTime.Now.ToString("HH:mm:ss"));
            string target = file;
            Background(delegate
            {
                RunResult r = new Runner(target, Log).Run();
                Log(r.Outcome == Outcome.Ok ? "■ 正常終了" : r.Outcome == Outcome.Stopped ? "■ 中断" : "■ 失敗");
                if (r.Line > 0) BeginInvoke(new Action(delegate { MarkLine(r.Line); }));
            });
        }
        void Diagnose() { if (!running) Background(delegate { SelfTest.Run(Log); }); }

        void Background(Action work)
        {
            running = true; bar.Enabled = false; code.ReadOnly = true;
            WindowState = FormWindowState.Minimized; // 自分の画像一覧を見つけてしまわないように隠す
            Thread t = new Thread(delegate()
            {
                try { Thread.Sleep(500); work(); }
                catch (Exception e) { Log("[内部エラー] " + e); }
                finally { BeginInvoke(new Action(delegate { running = false; bar.Enabled = true; code.ReadOnly = false; WindowState = FormWindowState.Normal; Activate(); })); }
            });
            t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start();
        }
        void MarkLine(int line)
        {
            int a = code.GetFirstCharIndexFromLine(line - 1); if (a < 0) return;
            int b = code.Text.IndexOf("\r\n", a, StringComparison.Ordinal); if (b < 0) b = code.TextLength;
            code.Select(a, b - a); code.ScrollToCaret(); code.Focus();
        }
    }

    /// <summary>静止させた画面の上で範囲を選ぶ</summary>
    internal sealed class Picker : Form
    {
        readonly Bitmap shot, dim; Point from; bool drag; public Rectangle Selected;
        public Picker(Bitmap s, Rectangle vs)
        {
            shot = s; dim = new Bitmap(s);
            using (Graphics g = Graphics.FromImage(dim)) using (Brush b = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
            {
                g.FillRectangle(b, 0, 0, dim.Width, dim.Height);
            }
            AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Bounds = vs;
            TopMost = true; ShowInTaskbar = false; DoubleBuffered = true; Cursor = Cursors.Cross; KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.DrawImage(dim, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
            if (Selected.Width > 0 && Selected.Height > 0) { e.Graphics.DrawImage(shot, Selected, Selected, GraphicsUnit.Pixel); using (Pen p = new Pen(Color.Red, 2)) e.Graphics.DrawRectangle(p, Rectangle.Inflate(Selected, 1, 1)); }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; }
            from = e.Location; drag = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!drag) return;
            Rectangle old = Selected;
            Selected = Rectangle.Intersect(ClientRectangle, Rectangle.FromLTRB(Math.Min(from.X, e.X), Math.Min(from.Y, e.Y), Math.Max(from.X, e.X), Math.Max(from.Y, e.Y)));
            Invalidate(Rectangle.Inflate(Rectangle.Union(old, Selected), 4, 4));
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!drag) return;
            drag = false;
            if (Selected.Width >= 4 && Selected.Height >= 4) DialogResult = DialogResult.OK;
        }
        protected override void Dispose(bool d) { if (d) dim.Dispose(); base.Dispose(d); }
    }
}
