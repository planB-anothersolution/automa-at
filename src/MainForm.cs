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
        readonly CodeEditor code = new CodeEditor(); readonly TextBox logBox = new TextBox();
        readonly FlowLayoutPanel images = new FlowLayoutPanel();
        readonly ToolStrip bar = new ToolStrip();
        readonly ToolTip tip = new ToolTip();
        readonly Dictionary<string, Point> offsets = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase); string file; bool dirty, running;

        public MainForm(string open)
        {
            AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Meiryo UI", 9.5f); ClientSize = new Size(980, 640); StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;

            Add("新規", delegate { NewFile(); }); Add("開く", delegate { OpenDialog(); }); Add("保存", delegate { Save(); });
            bar.Items.Add(new ToolStripSeparator());
            Add("● 画像を撮る", delegate { CaptureImage(); }); Add("◉ 記録", delegate { Record(); }); Add("▶ 実行 (F5)", delegate { RunScript(); });
            bar.Items.Add(new ToolStripSeparator());
            ToolStripButton pics = new ToolStripButton("画像表示"); pics.DisplayStyle = ToolStripItemDisplayStyle.Text; pics.CheckOnClick = true; pics.Checked = true;
            pics.ToolTipText = "コードの中の画像を、絵と文字で切り替えます"; pics.CheckedChanged += delegate { code.ShowImages = pics.Checked; }; bar.Items.Add(pics);
            Add("専用Chrome", delegate { OpenBrowser(); });
            Add("画像の整理", delegate { CleanImages(); });
            Add("自己診断", delegate { Diagnose(); });
            ToolStripLabel hint = new ToolStripLabel("実行中の停止： Shift+Alt+C"); hint.Alignment = ToolStripItemAlignment.Right; hint.ForeColor = Color.Firebrick; bar.Items.Add(hint);
            bar.GripStyle = ToolStripGripStyle.Hidden; bar.Padding = new Padding(6, 4, 6, 4);

            code.Font = CodeFont(); code.Dock = DockStyle.Fill;
            code.Edited += delegate { dirty = true; ShowTitle(); MarkUnused(); };
            code.ImageClicked += EditImage; code.OffsetOf = delegate(string n) { Point p; return offsets.TryGetValue(n, out p) ? p : (Point?)null; };
            logBox.Multiline = true; logBox.ReadOnly = true; logBox.ScrollBars = ScrollBars.Vertical; logBox.Dock = DockStyle.Bottom; logBox.Height = 170;
            logBox.BackColor = Color.FromArgb(32, 33, 36); logBox.ForeColor = Color.Gainsboro; logBox.Font = new Font(code.Font.FontFamily, 10.5f);
            images.Dock = DockStyle.Right; images.Width = 210; images.AutoScroll = true; images.FlowDirection = FlowDirection.TopDown; images.WrapContents = false; images.BackColor = Color.WhiteSmoke; images.Padding = new Padding(8);
            Splitter s1 = new Splitter(); s1.Dock = DockStyle.Bottom; Splitter s2 = new Splitter(); s2.Dock = DockStyle.Right;
            Controls.Add(code); Controls.Add(s2); Controls.Add(images); Controls.Add(s1); Controls.Add(logBox); Controls.Add(bar);

            FormClosing += delegate(object o, FormClosingEventArgs e) { if (running || !ConfirmDiscard()) e.Cancel = true; };
            if (open != null) Shown += delegate { Try(delegate { Load(Runner.ResolveScript(open)); }); }; else SetText("from at import *\n\n");
            Shown += delegate { BeginInvoke(new Action(FirstRun)); };
            Log("オートマ " + App.Version + "　まず「自己診断」、次に「開く」で .py を選んでください。");
            ShowTitle();
        }

        void Add(string text, EventHandler h) { ToolStripButton b = new ToolStripButton(text); b.DisplayStyle = ToolStripItemDisplayStyle.Text; b.Click += h; bar.Items.Add(b); }
        static Font CodeFont()
        {
            foreach (string n in new string[] { "BIZ UDゴシック", "BIZ UDGothic" }) { Font f = new Font(n, 12f); if (f.Name == n) return f; f.Dispose(); }
            return new Font("MS Gothic", 12f);
        }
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
        void SetText(string t) { code.SetCode(t); dirty = false; }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.F5) { RunScript(); return true; }
            if (k == (Keys.Control | Keys.S)) { Save(); return true; }
            if (k == (Keys.Control | Keys.O)) { OpenDialog(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }

        // ---- ファイル ----
        bool ConfirmDiscard()
        {
            if (!dirty) return true;
            DialogResult r = MessageBox.Show(this, "変更を保存しますか？", "オートマ", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            return r == DialogResult.No || (r == DialogResult.Yes && Save());
        }
        void NewFile() { if (running || !ConfirmDiscard()) return; file = null; SetText("from at import *\n\n"); ShowImages(); ShowTitle(); }
        void OpenDialog()
        {
            if (running || !ConfirmDiscard()) return;
            using (OpenFileDialog d = new OpenFileDialog()) { d.Filter = "スクリプト (*.py)|*.py"; if (d.ShowDialog(this) == DialogResult.OK) Try(delegate { Load(d.FileName); }); }
        }
        new void Load(string p)
        {
            string t = File.ReadAllText(p, Encoding.UTF8); file = p;
            SetText(t); ShowImages(); ShowTitle();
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
                File.WriteAllText(file, code.Code, new UTF8Encoding(false)); dirty = false; ShowTitle(); ok = true;
            });
            return ok;
        }

        // ---- 画像一覧 ----
        void ShowImages()
        {
            foreach (Control c in new List<Control>(Each(images))) c.Dispose();
            images.Controls.Clear(); offsets.Clear();
            Dictionary<string, Bitmap> d = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
            if (file == null) { code.SetImages(d); return; }
            string[] list = Directory.GetFiles(Path.GetDirectoryName(file), "*.png"); Array.Sort(list, StringComparer.OrdinalIgnoreCase);
            foreach (string p in list)
            {
                string name = Path.GetFileName(p); Bitmap b;
                try { using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(p))) using (Bitmap raw = new Bitmap(ms)) b = new Bitmap(raw); }
                catch (ArgumentException) { continue; }
                d[name] = b; try { Point? o = Clue.Offset(Clue.Load(p)); if (o != null) offsets[name] = o.Value; } catch (ScriptError e) { Log("[注意] " + e.Message); }
                PictureBox pic = new PictureBox(); pic.Image = b; pic.Width = images.Width - 45; pic.Height = Math.Min(90, Math.Max(30, b.Height + 6));
                pic.SizeMode = b.Width > pic.Width || b.Height > pic.Height ? PictureBoxSizeMode.Zoom : PictureBoxSizeMode.CenterImage;
                pic.BorderStyle = BorderStyle.FixedSingle; pic.BackColor = Color.White; pic.Cursor = Cursors.Hand; pic.Margin = new Padding(3, 3, 3, 0);
                tip.SetToolTip(pic, "ダブルクリックでコードに挿入\n" + b.Width + " x " + b.Height);
                pic.DoubleClick += delegate { Insert(name); };
                Label l = new Label(); l.Text = name; l.AutoSize = true; l.Margin = new Padding(3, 0, 3, 10);
                l.Tag = name; ContextMenuStrip m = new ContextMenuStrip(); m.Items.Add("名前を変える", null, delegate { RenameImage(name); }); m.Items.Add("ごみ箱へ", null, delegate { Recycle(new string[] { name }, true); }); pic.ContextMenuStrip = l.ContextMenuStrip = m;
                images.Controls.Add(pic); images.Controls.Add(l);
            }
            code.SetImages(d); MarkUnused();
        }
        // ---- 名前と整理 ----
        /// <summary>どのスクリプトからも使われていない画像。同じフォルダの他の .py も見る</summary>
        List<string> Unused()
        {
            List<string> r = new List<string>(); if (file == null) return r;
            StringBuilder all = new StringBuilder(code.Code);
            foreach (string p in Directory.GetFiles(Path.GetDirectoryName(file), "*.py")) if (!string.Equals(p, file, StringComparison.OrdinalIgnoreCase)) all.Append('\n').Append(File.ReadAllText(p, Encoding.UTF8));
            string s = all.ToString();
            foreach (string n in code.Images.Keys)
            {
                string stem = Path.GetFileNameWithoutExtension(n); // 拡張子を省いた "保存" という書き方もある
                if (!Regex.IsMatch(s, "[\"']" + Regex.Escape(stem) + "(\\.png)?[\"']", RegexOptions.IgnoreCase)) r.Add(n);
            }
            return r;
        }
        void MarkUnused()
        {
            List<string> u; try { u = Unused(); } catch (IOException) { return; }
            foreach (Control c in images.Controls) { string n = c.Tag as string; if (n == null) continue; bool no = u.Contains(n); string t = no ? n + "（未使用）" : n; if (c.Text != t) { c.Text = t; c.ForeColor = no ? Color.Gray : Color.Black; } }
        }
        void CleanImages()
        {
            if (running || file == null) return;
            Try(delegate
            {
                List<string> u = Unused(); u.Sort(StringComparer.OrdinalIgnoreCase);
                if (u.Count == 0) { MessageBox.Show(this, "使っていない画像はありません。", "画像の整理", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                using (Form f = new Form()) using (CheckedListBox l = new CheckedListBox()) using (PictureBox p = new PictureBox())
                {
                    f.Font = Font; f.AutoScaleDimensions = new SizeF(96F, 96F); f.AutoScaleMode = AutoScaleMode.Dpi; f.Text = "画像の整理"; f.ClientSize = new Size(460, 330); f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MinimizeBox = f.MaximizeBox = false; f.StartPosition = FormStartPosition.CenterParent;
                    Label t = new Label(); t.Text = "コードで使っていない画像です。チェックしたものをごみ箱へ移します。"; t.SetBounds(12, 12, 436, 22);
                    l.SetBounds(12, 38, 250, 240); l.CheckOnClick = true; foreach (string n in u) l.Items.Add(n, true);
                    p.SetBounds(272, 38, 176, 120); p.SizeMode = PictureBoxSizeMode.Zoom; p.BackColor = Color.WhiteSmoke; p.BorderStyle = BorderStyle.FixedSingle;
                    l.SelectedIndexChanged += delegate { if (l.SelectedIndex >= 0) p.Image = code.Images[(string)l.SelectedItem]; }; l.SelectedIndex = 0;
                    Button ok = new Button(); ok.Text = "ごみ箱へ"; ok.SetBounds(254, 288, 94, 30); ok.DialogResult = DialogResult.OK; Button no = new Button(); no.Text = "やめる"; no.SetBounds(354, 288, 94, 30); no.DialogResult = DialogResult.Cancel;
                    f.Controls.AddRange(new Control[] { t, l, p, ok, no }); f.AcceptButton = ok; f.CancelButton = no;
                    DialogResult r = f.ShowDialog(this); p.Image = null; if (r != DialogResult.OK) return;
                    List<string> pick = new List<string>(); foreach (object o in l.CheckedItems) pick.Add((string)o);
                    Recycle(pick, false);
                }
            });
        }
        void Recycle(IList<string> names, bool ask)
        {
            if (running || names.Count == 0) return;
            if (ask && MessageBox.Show(this, names[0] + " をごみ箱へ移しますか？" + (Unused().Contains(names[0]) ? "" : "\nこの画像はコードで使われています。"), "オートマ", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Try(delegate
            {
                foreach (string img in names) foreach (string n in new string[] { img, Path.GetFileName(Clue.PathOf(img)) }) if (File.Exists(Path.Combine(Path.GetDirectoryName(file), n))) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(Path.Combine(Path.GetDirectoryName(file), n), Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                Log(names.Count + " 個の画像をごみ箱へ移しました。");
            });
            ShowImages();
        }
        /// <summary>ファイル名と、コードの中の名前を同時に変える</summary>
        void RenameImage(string name)
        {
            if (running || file == null) return;
            string dir = Path.GetDirectoryName(file), to = AskName(new Bitmap(code.Images[name]), dir, name);
            if (to == null || to == name) return;
            Try(delegate
            {
                bool caseOnly = string.Equals(to, name, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly && File.Exists(Path.Combine(dir, to))) throw new ScriptError(to + " は既にあります。別の名前にしてください。");
                string j1 = Clue.PathOf(Path.Combine(dir, name)), j2 = Clue.PathOf(Path.Combine(dir, to)); if (!caseOnly && File.Exists(j2)) throw new ScriptError(Path.GetFileName(j2) + " は既にあります。別の名前にしてください。");
                File.Move(Path.Combine(dir, name), Path.Combine(dir, to)); if (File.Exists(j1)) File.Move(j1, j2);
                string stem = Path.GetFileNameWithoutExtension(name), after = Regex.Replace(code.Code, "([\"'])" + Regex.Escape(stem) + "\\.png\\1", delegate(Match m) { return m.Groups[1].Value + to + m.Groups[1].Value; }, RegexOptions.IgnoreCase);
                if (after != code.Code) { code.ReplaceRange(0, code.Code.Length, after); Save(); } // ファイル名とコードがずれないよう、すぐ保存する
                Log("名前を変えました: " + name + " → " + to);
            });
            ShowImages();
        }
        static IEnumerable<Control> Each(Control p) { foreach (Control c in p.Controls) yield return c; }
        void Insert(string name) { code.InsertText("\"" + name + "\""); code.Focus(); }

        /// <summary>自分の窓を隠して画面全体を撮る</summary>
        Bitmap Shoot(Rectangle vs, Func<Bitmap, bool> whileHidden)
        {
            Bitmap shot = null; Hide();
            try
            {
                for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(20); } // 窓が消えきるまで待つ
                shot = Host.Shot(vs);
                if (whileHidden != null && !whileHidden(shot)) { shot.Dispose(); shot = null; }
            }
            catch (ScriptError e) { Log("[エラー] " + e.Message); }
            finally { Show(); Activate(); }
            return shot;
        }

        void CaptureImage() { CaptureImage(null); }
        void CaptureImage(string fixedName)
        {
            if (running || (file == null && !Save())) return;
            Rectangle vs = SystemInformation.VirtualScreen, sel = Rectangle.Empty; UiaItem part = null;
            Bitmap shot = Shoot(vs, delegate(Bitmap b) { using (Picker p = new Picker(b, vs)) { if (p.ShowDialog() == DialogResult.OK) sel = p.Selected; }
                if (sel.Width < 4 || sel.Height < 4) return false;
                if (fixedName == null) { Application.DoEvents(); part = UiaItem.AtWithin(vs.X + sel.X + sel.Width / 2, vs.Y + sel.Y + sel.Height / 2, 1000); }
                return true; });
            if (shot == null) return;
            using (shot) using (Bitmap cut = shot.Clone(sel, PixelFormat.Format24bppRgb))
            {
                string dir = Path.GetDirectoryName(file), name = fixedName ?? AskName(cut, dir, null, part == null ? null : part.Name);
                if (name == null) return;
                Try(delegate
                {
                    string full = Path.Combine(dir, name); cut.Save(full, ImageFormat.Png);
                    if (fixedName == null) // 撮り直しなら、前の手がかりをそのまま使う
                    {
                        File.Delete(Clue.PathOf(full));
                        if (part != null && part.Clue != null) Clue.Save(full, new JObj().Set("ui", part.Clue).Set("image", Clue.Image(0.85, 0, 0)));
                    }
                    int n = Matcher.Find(Pixels.From(shot, 0, 0), Pixels.From(cut, 0, 0), 0.85).Count;
                    Log(name + " を保存しました（" + sel.Width + " x " + sel.Height + "）。" + (n > 1 ? "[注意] 似た場所が画面に " + n + " か所あります。押し間違いを防ぐため、周りの文字も含めて撮り直すのがおすすめです。" : "画面内で一意です。"));
                });
                ShowImages();
                if (code.Code.IndexOf("\"" + name + "\"", StringComparison.OrdinalIgnoreCase) < 0 && code.Code.IndexOf("'" + name + "'", StringComparison.OrdinalIgnoreCase) < 0) { if (code.OnBlankLine) { code.InsertLines(new string[] { "click(\"" + name + "\")" }); code.Focus(); } else Insert(name); } // 既にコードにある画像なら撮り直し扱い
            }
        }

        /// <summary>コード中の画像をクリック：未撮影なら撮る、あれば押す位置を編集</summary>
        void EditImage(int at)
        {
            if (running) return;
            PatternExpr p = PatternExpr.Parse(code.Code, at); if (p == null) return;
            if (!code.Images.ContainsKey(p.Name)) { CaptureImage(p.Name); return; }
            if (p.Problem != null) { MessageBox.Show(this, p.Problem, "オートマ", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string path = Path.Combine(Path.GetDirectoryName(file), p.Name), before = p.Build(); JObj clue = null; try { clue = Clue.Load(path); } catch (ScriptError e) { Log("[エラー] " + e.Message); }
            JObj im = clue == null ? null : clue.Obj("image"); bool viaFile = im != null && p.Similar == null && p.Dx == 0 && p.Dy == 0; // コードに条件が書かれていなければ、手がかりファイルのほうを直す
            if (viaFile) { p.Similar = im.ContainsKey("similar") ? (double)im["similar"] : 0.7; p.Dx = im.Int("dx"); p.Dy = im.Int("dy"); }
            int dx0 = p.Dx, dy0 = p.Dy;
            PatternDialog.State st = new PatternDialog.State(); st.Expr = p; st.HasClue = clue != null; st.Image = new Bitmap(code.Images[p.Name]);
            try
            {
                while (true)
                {
                    DialogResult r; using (PatternDialog d = new PatternDialog(st, Font)) r = d.ShowDialog(this);
                    // 押す位置をずらしたら、部品名で探すときも同じだけずらす
                    if (viaFile && r != DialogResult.Cancel)
                    {
                        JObj sh = clue.Obj("shift") ?? new JObj(); int a1 = sh.Int("dx") + p.Dx - im.Int("dx"), a2 = sh.Int("dy") + p.Dy - im.Int("dy");
                        if (a1 != 0 || a2 != 0) clue["shift"] = new JObj().Set("dx", a1).Set("dy", a2); else clue.Remove("shift");
                        im = Clue.Image(p.Similar ?? 0.7, p.Dx, p.Dy); clue["image"] = im; Clue.Save(path, clue); offsets[p.Name] = new Point(p.Dx, p.Dy); code.Invalidate();
                    }
                    if (r == DialogResult.Abort)
                    {
                        JObj copy = (JObj)Json.Parse(Json.Write(clue, -1)); using (ClueDialog d = new ClueDialog(p.Name, copy, new Host(Path.GetDirectoryName(file), Log), Font)) if (d.ShowDialog(this) == DialogResult.OK && d.Changed) { clue = copy; im = clue.Obj("image"); Clue.Save(path, clue); Log(Path.GetFileName(Clue.PathOf(path)) + " を直しました。"); }
                        continue;
                    }
                    if (!viaFile && r != DialogResult.Cancel) { p.UiDx += p.Dx - dx0; p.UiDy += p.Dy - dy0; dx0 = p.Dx; dy0 = p.Dy; }
                    if (r == DialogResult.Retry) { CaptureImage(p.Name); return; }
                    if (r == DialogResult.No) { string a = p.Build(); if (!viaFile && a != before) code.ReplaceRange(p.Start, p.End, a); RenameImage(p.Name); return; }
                    if (r == DialogResult.OK) { string after = p.Build(); if (viaFile) Log(Path.GetFileName(Clue.PathOf(path)) + " に保存しました。"); else if (after != before) { code.ReplaceRange(p.Start, p.End, after); Log("書き換え: " + after); } return; }
                    if (r != DialogResult.Yes) return;
                    Bitmap shot = Shoot(SystemInformation.VirtualScreen, null); if (shot == null) continue;
                    if (st.Screen != null) st.Screen.Dispose();
                    st.Screen = shot; st.Hits = new List<Hit>();
                    Try(delegate { st.Hits = Matcher.Find(Pixels.From(shot, 0, 0), Pixels.From(st.Image, 0, 0), 0.4); });
                }
            }
            finally { st.Image.Dispose(); if (st.Screen != null) st.Screen.Dispose(); code.Focus(); }
        }

        string AskName(Bitmap cut, string dir, string rename) { using (cut) return AskName(cut, dir, rename, null); }
        string AskName(Bitmap cut, string dir, string rename, string label)
        {
            using (Form f = new Form()) using (TextBox t = new TextBox()) using (PictureBox p = new PictureBox())
            {
                f.Font = Font; f.Text = "画像の名前"; f.ClientSize = new Size(360, 190); f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MinimizeBox = f.MaximizeBox = false; f.StartPosition = FormStartPosition.CenterParent;
                p.SetBounds(12, 12, 336, 90); p.Image = cut; p.BackColor = Color.WhiteSmoke; p.SizeMode = cut.Width > 336 || cut.Height > 90 ? PictureBoxSizeMode.Zoom : PictureBoxSizeMode.CenterImage;
                // コードに書いてあるのにまだ無い画像を、名前の候補にする
                string def = rename ?? Names.Free(dir, label, "image");
                if (rename == null)
                foreach (Match m in Regex.Matches(code.Code, "\"([^\"\\\\/:*?<>|]+\\.png)\"")) if (!File.Exists(Path.Combine(dir, m.Groups[1].Value))) { def = m.Groups[1].Value; break; }
                t.SetBounds(12, 114, 336, 26); t.Text = def;
                Button ok = new Button(); ok.Text = "保存"; ok.SetBounds(168, 150, 86, 30); ok.DialogResult = DialogResult.OK;
                Button no = new Button(); no.Text = "やめる"; no.SetBounds(262, 150, 86, 30); no.DialogResult = DialogResult.Cancel;
                f.Controls.Add(t); f.Controls.Add(p); f.Controls.Add(ok); f.Controls.Add(no); f.AcceptButton = ok; f.CancelButton = no;
                while (f.ShowDialog(this) == DialogResult.OK)
                {
                    string s = t.Text.Trim(); if (!s.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) s += ".png";
                    if (s.Length <= 4 || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { MessageBox.Show(f, "使えない名前です。"); continue; }
                    if (s.IndexOf('\'') >= 0) { MessageBox.Show(f, "名前に ' は使えません。"); continue; }
                    if (rename == null && File.Exists(Path.Combine(dir, s)) && MessageBox.Show(f, s + " を撮り直した画像で置き換えますか？", "確認", MessageBoxButtons.YesNo) != DialogResult.Yes) continue;
                    return s;
                }
                return null;
            }
        }

        // ---- 記録 ----
        void Record()
        {
            if (running || (file == null && !Save())) return;
            running = true; List<string> lines = new List<string>(); FormWindowState was = WindowState; Hide();
            try
            {
                for (int i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(20); }
                using (RecordPanel p = new RecordPanel(Path.GetDirectoryName(file), Font))
                {
                    p.Show(); while (p.Visible) { Application.DoEvents(); Thread.Sleep(10); }
                    foreach (Recorder.Step s in p.Recorder.Steps) lines.Add(s.Code);
                    if (p.Recorder.LastError != null) Log("[注意] 記録中に問題がありました: " + p.Recorder.LastError);
                    p.Recorder.Dispose();
                }
            }
            finally { running = false; Show(); WindowState = was; Activate(); }
            ShowImages();
            if (lines.Count == 0) { Log("記録された操作はありません。"); return; }
            int n = lines.Count; if (code.Code.IndexOf("setAutoWaitTimeout(", StringComparison.Ordinal) < 0) lines.Insert(0, "setAutoWaitTimeout(10)  # 画像が出るまで最大10秒待つ");
            code.InsertLines(lines); code.Focus();
            Log("◉ " + n + " 件の操作を記録しました。画像をクリックすると、押す位置を直せます。");
        }

        /// <summary>画像を書いただけで操作のない行を知らせる</summary>
        void WarnIdle()
        {
            string[] l = code.Code.Split('\n');
            for (int i = 0; i < l.Length; i++)
                if (Regex.IsMatch(l[i], "^\\s*(Pattern\\(\\s*)?[\"'][^\"']+\\.png[\"'][^=]*$")) Log("[注意] " + (i + 1) + "行目は画像を書いただけなので、何も起きません。押すなら click( ) で包んでください。");
        }

        // ---- 実行 ----
        void RunScript()
        {
            if (running || !Save()) return;
            code.ClearError();
            Log("▶ " + Path.GetFileName(file) + "  " + DateTime.Now.ToString("HH:mm:ss"));
            WarnIdle();
            string target = file;
            Background(delegate
            {
                RunResult r = new Runner(target, Log).Run();
                Log(r.Outcome == Outcome.Ok ? "■ 正常終了" : r.Outcome == Outcome.Stopped ? "■ 中断" : "■ 失敗");
                if (r.Line > 0) BeginInvoke(new Action(delegate { code.MarkError(r.Line); }));
            });
        }
        /// <summary>オートマ専用のChromeを開く。初めてならプロファイルを作る</summary>
        void OpenBrowser()
        {
            if (running) return; bool first = !Cdp.HasProfile;
            Thread t = new Thread(delegate()
            {
                try { Cdp.Get(true); Log(first ? "専用Chromeを用意しました。Chrome本体へのログイン（同期）は不要です。" : "専用Chromeにつながりました。"); }
                catch (Exception e) { Log("[エラー] " + e.Message); }
            });
            t.IsBackground = true; t.Start();
        }
        void FirstRun()
        {
            if (Cdp.HasProfile) return;
            if (MessageBox.Show(this, "ブラウザ操作用の「専用Chrome」を用意します。\n\n普段のChromeのログインやブックマークとは別になり、影響もありません。Chrome本体へのログイン（同期）は不要です。なお、Googleアカウントでのログインは、自動操作中のブラウザとして断られることがあります。\n\n今用意しますか？（後で「専用Chrome」ボタンからもできます）", "はじめに", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) OpenBrowser();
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
