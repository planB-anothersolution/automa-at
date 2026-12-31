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
        readonly CodeEditor code = new CodeEditor(); readonly LogView logBox = new LogView(); readonly Gallery images = new Gallery(); readonly StatusBar status = new StatusBar(); readonly FlowView flow = new FlowView(); readonly Switch view = new Switch("コード", "フロー"); readonly List<Pill> flowTools = new List<Pill>(); readonly Palette cmds; int imageNo;
        readonly Panel bar = new Panel(); readonly Card pics; readonly ToolTip tip = new ToolTip(); readonly List<Control> left = new List<Control>(), right = new List<Control>();
        readonly Dictionary<string, Point> offsets = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase); string file; bool dirty, running; ContextMenuStrip menu;

        public MainForm(string open)
        {
            AutoScaleMode = AutoScaleMode.None; Font = Ui.Body; BackColor = Ui.Back; if (Ui.AppIcon != null) Icon = Ui.AppIcon; Rectangle wa = Screen.PrimaryScreen.WorkingArea; MinimumSize = new Size(Math.Min(wa.Width, Ui.S(900)), Math.Min(wa.Height, Ui.S(480)));
            ClientSize = new Size(Math.Min(wa.Width - Ui.S(20), Ui.S(1240)), Math.Min(wa.Height - Ui.S(60), Ui.S(760))); StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;

            // 上の帯：左にファイル → 編集 → 作る・動かす、右に表示と道具
            Icon_(left, "new", "新規 (Ctrl+N)", NewFile); Icon_(left, "open", "開く (Ctrl+O)", OpenDialog); Icon_(left, "save", "保存 (Ctrl+S)", delegate { Save(); }); Gap(left);
            Icon_(left, "undo", "元に戻す (Ctrl+Z)", code.Undo); Icon_(left, "redo", "やり直し (Ctrl+Y)", code.Redo); Gap(left);
            Main_("撮る", "capture", Look.Line, Ui.Blue, "画面の一部を画像にして、コードに入れる", CaptureImage); Main_("記録", "record", Look.Line, Ui.Red4, "いつもの操作を、そのままコードにする", Record); Main_("実行", "play", Look.Fill, Ui.Blue, "コードを実行する (F5)", RunScript);
            Pill side = Icon_(right, "blocks", "コマンドの一覧を出す・隠す", null); side.Checked = true;
            Pill eye = Icon_(right, "image", "コードの中の画像を、絵と文字で切り替える", null); eye.Checked = true; eye.Click += delegate { eye.Checked = !eye.Checked; code.ShowImages = eye.Checked; };
            Icon_(right, "web", "専用Chromeを開く", OpenBrowser); Icon_(right, "pulse", "自己診断", Diagnose); Icon_(right, "ask", "使い方 (F1)", Manual);
            bar.Height = Ui.S(54); bar.BackColor = Ui.Back; bar.Dock = DockStyle.Top; bar.Resize += delegate { PlaceBar(); };

            code.Font = CodeFont(); code.Edited += delegate { if (Flowing) flow.Reload(); dirty = true; ShowTitle(); MarkUnused(); }; code.Moved += delegate { status.Place = code.Place; };
            code.ImageClicked += EditImage; code.OffsetOf = delegate(string n) { Point p; return offsets.TryGetValue(n, out p) ? p : (Point?)null; };
            images.Empty = "まだ画像はありません。\n「撮る」か「記録」で追加できます。"; images.Opened += Insert;
            images.Moving += delegate(string n, Point p) { Carry(p, "click " + n); }; images.Dropped += delegate(string n, Point p) { Land(p, new string[] { "click(\"" + n + "\")" }); };
            cmds = new Palette(tip); cmds.Moving += delegate(Cmd c, Point p) { Carry(p, c.Name); }; cmds.Canceled += delegate { code.HideDrop(); flow.HideDrop(); }; cmds.Voice += delegate { try { Native.Type("h", "\ue023", delegate { }); } catch (ScriptError e) { Log("[エラー] " + e.Message); } };
            cmds.Dropped += delegate(Cmd c, Point p) { Land(p, NewLines(c, null)); }; cmds.Chosen += AddCommand;
            images.MenuWanted += delegate(string n) { ContextMenuStrip m = Ui.Menu(); Ui.Item(m, "コードに入れる", delegate { Insert(n); }); Ui.Item(m, "名前を変える", delegate { RenameImage(n); }); m.Items.Add(new ToolStripSeparator()); Ui.Item(m, "ごみ箱へ", delegate { Recycle(new string[] { n }, true); }); if (menu != null) menu.Dispose(); menu = m; m.Show(Cursor.Position); };

            Panel both = new Panel(); both.BackColor = Color.White; code.Dock = flow.Dock = DockStyle.Fill; flow.Visible = false; both.Controls.Add(code); both.Controls.Add(flow);
            flow.Source = delegate { return code.Code; }; flow.Pictures = delegate { return code.Images; }; flow.Picked += delegate(int n) { code.GoLine(n); }; flow.Opened += delegate(int n) { view.Index = 0; code.GoLine(n); code.Focus(); };
            Card edit = new Card("", both), log = new Card("ログ", logBox); pics = new Card("画像", images);
            edit.Dock = DockStyle.Fill; pics.Dock = DockStyle.Right; pics.Width = Ui.S(230); log.Dock = DockStyle.Bottom; log.Height = Ui.S(220); status.Dock = DockStyle.Bottom;
            Card pal = new Card("コマンド", cmds); pal.Dock = DockStyle.Left; pal.Width = Ui.S(250); Splitter s3 = new Splitter(); s3.Dock = DockStyle.Left; s3.Width = Ui.S(10); s3.BackColor = Ui.Back; s3.MinSize = Ui.S(180); s3.MinExtra = Ui.S(200); side.Click += delegate { side.Checked = !side.Checked; pal.Visible = s3.Visible = side.Checked; };
            edit.Head(view); view.Changed += delegate { ShowView(); }; tip.SetToolTip(view, "コードとフローを切り替える (Ctrl+E)");
            Tool(edit, "minus", "小さく (Ctrl+ホイール)", delegate { flow.Step(-1); }); Tool(edit, "plus", "大きく (Ctrl+ホイール)", delegate { flow.Step(1); }); Tool(edit, "fit", "幅に合わせる", flow.FitWidth); Tool(edit, "share", "確認用のページを書き出す（画像と手順の一覧つき）", ExportFlow);
            Hint(pics.Tool("clean"), "使っていない画像の整理", CleanImages); Hint(log.Tool("copy"), "ログをすべてコピー", logBox.CopyAll); Hint(log.Tool("trash"), "ログを消去", logBox.Clear);
            Panel mid = new Panel(); mid.Dock = DockStyle.Fill; mid.BackColor = Ui.Back; mid.Padding = new Padding(Ui.S(12), 0, Ui.S(12), 0);
            Splitter s1 = new Splitter(), s2 = new Splitter(); s1.Dock = DockStyle.Bottom; s2.Dock = DockStyle.Right; s1.Height = s2.Width = Ui.S(10); s1.BackColor = s2.BackColor = Ui.Back; s1.MinSize = s2.MinSize = Ui.S(110); s1.MinExtra = s2.MinExtra = Ui.S(120);
            mid.Controls.Add(edit); mid.Controls.Add(s2); mid.Controls.Add(pics); mid.Controls.Add(s1); mid.Controls.Add(log); mid.Controls.Add(s3); mid.Controls.Add(pal); Controls.Add(mid); Controls.Add(status); Controls.Add(bar); PlaceBar();

            FormClosing += delegate(object o, FormClosingEventArgs e) { if (running || !ConfirmDiscard()) e.Cancel = true; };
            if (open != null) Shown += delegate { Try(delegate { Load(Runner.ResolveScript(open)); }); }; else SetText("from at import *\n\n");
            Shown += delegate { code.Focus(); BeginInvoke(new Action(FirstRun)); };
            Log("オートマ " + App.Version + "　「記録」で操作をコードにするか、左のコマンドをコードへ運んでください。");
            ShowTitle(); status.Place = code.Place;
        }

        // ---- フロー ----
        bool Flowing { get { return view.Index == 1; } }
        void Tool(Card c, string icon, string text, Action a) { Pill p = c.Tool(icon); Hint(p, text, a); p.Visible = false; flowTools.Add(p); }
        void ShowView()
        {
            bool f = Flowing; if (f) { flow.Selected = code.Line; } flow.Visible = f; code.Visible = !f; if (f) flow.Reload(); foreach (Pill p in flowTools) p.Visible = f; if (f) flow.Focus(); else code.Focus();
        }
        void Carry(Point p, string name) { if (Flowing) flow.ShowDrop(p, name); else code.ShowDrop(p, name); }
        void Land(Point p, string[] lines)
        {
            if (running) { flow.HideDrop(); code.HideDrop(); return; } if (!Flowing) { if (!code.Drop(p, lines)) code.HideDrop(); return; }
            FlowChart.Spot s = flow.TakeDrop(p); if (s == null) return; code.InsertAt(s.Line, s.Indent, s.Pass, lines); flow.Selected = code.Line;
        }
        /// <summary>業務を知っている人に見てもらうための、1枚のHTML</summary>
        void ExportFlow()
        {
            if (running) return; string name = file == null ? "無題" : Path.GetFileNameWithoutExtension(file);
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = "確認用のページを書き出す"; d.FileName = name + "_フロー.html"; d.Filter = "Webページ (*.html)|*.html"; d.InitialDirectory = Home(); if (d.ShowDialog(this) != DialogResult.OK) return;
                Try(delegate { File.WriteAllText(d.FileName, flow.Chart.Html(name), new UTF8Encoding(false)); Log("確認用のページを書き出しました: " + d.FileName); Log("[注意] 画像やコードの中の文字も入っています。渡す前に、見せてよい内容か確かめてください。"); });
            }
        }

        /// <summary>コマンドの行を作る。画像の所には、まだ使っていない名前を入れる（クリックすると撮れる）</summary>
        string[] NewLines(Cmd c, Phrase p)
        {
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return c.Lines(delegate { for (imageNo = 1; ; imageNo++) { string n = "目印" + imageNo + ".png"; if (used.Contains(n) || code.Images.ContainsKey(n) || code.Code.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) continue; used.Add(n); return n; } }, p);
        }
        void AddCommand(Cmd c, Phrase p)
        {
            if (running) return; bool first = p != null && p.First; int line = p == null ? 0 : p.Line, max = code.Code.Split('\n').Length;
            if (line > max) { Log("[注意] " + line + "行目はありません（" + max + "行まで）。最後に入れます。"); p.Last = true; line = 0; }
            if (first) { line = 1; string[] l = code.Code.Split('\n'); for (int i = 0; i < l.Length; i++) if (l[i].StartsWith("from ") || l[i].StartsWith("import ") || l[i].StartsWith("setAutoWaitTimeout")) line = i + 1; }
            code.InsertCommand(NewLines(c, p), line, p != null && p.Above, p != null && p.Last);
        }

        void Hint(Pill p, string text, Action a) { p.AccessibleName = text; p.TabStop = false; tip.SetToolTip(p, text); if (a != null) p.Click += delegate { a(); }; }
        Pill Icon_(List<Control> side, string icon, string text, Action a) { Pill p = new Pill("", icon, Look.Plain, Ui.Blue); Hint(p, text, a); side.Add(p); bar.Controls.Add(p); return p; }
        void Main_(string label, string icon, Look look, Color hue, string text, Action a) { Pill p = new Pill(label, icon, look, hue); Hint(p, text, a); p.AccessibleName = label; left.Add(p); bar.Controls.Add(p); }
        void Gap(List<Control> side) { Panel p = new Panel(); p.Size = new Size(1, Ui.S(22)); p.BackColor = Ui.Line; side.Add(p); bar.Controls.Add(p); }
        void PlaceBar()
        {
            int x = Ui.S(14); foreach (Control c in left) { bool line = c is Panel; if (line) x += Ui.S(6); c.Location = new Point(x, (bar.Height - c.Height) / 2); x += c.Width + Ui.S(line ? 10 : c.Text.Length > 0 ? 8 : 2); }
            x = bar.Width - Ui.S(14); for (int i = right.Count - 1; i >= 0; i--) { x -= right[i].Width; right[i].Location = new Point(x, (bar.Height - right[i].Height) / 2); x -= Ui.S(2); }
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.Caption(this, Ui.Back); }
        static Font CodeFont() { return Ui.Mono(16f); }
        void Log(string s)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Log), s); return; }
            logBox.Append(s);
            if (s.StartsWith("▶")) status.State("実行中", Ui.Blue4); else if (s.StartsWith("---")) status.State("自己診断中", Ui.Blue4);
            else if (s.StartsWith("■")) status.State(s.EndsWith("（正常終了）") ? "完走しました" : s.Substring(2), s.EndsWith("（正常終了）") ? Ui.Green4 : s.EndsWith("中断") ? Ui.Yellow4 : Ui.Red4);
            else if (s.StartsWith("すべてOK")) status.State("自己診断：すべてOK", Ui.Green4); else if (s.StartsWith("NGの行")) status.State("自己診断：NGあり", Ui.Red4);
        }
        void Try(Action a)
        {
            try { a(); }
            catch (Exception e) { if (e is ScriptError || e is IOException || e is UnauthorizedAccessException) { Log("[エラー] " + e.Message); Ui.Tell(this, e.Message, "うまくいきませんでした", true); } else throw; }
        }
        void ShowTitle() { Text = (dirty ? "* " : "") + (file == null ? "無題" : Path.GetFileName(file)) + " - オートマ " + App.Version; }
        void SetText(string t) { code.SetCode(t); dirty = false; flow.Forget(); }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.F1) { Manual(); return true; }
            if (k == Keys.F5) { RunScript(); return true; }
            if (k == (Keys.Control | Keys.E)) { view.Index = 1 - view.Index; return true; }
            if (Flowing && k == (Keys.Control | Keys.Z)) { code.Undo(); return true; }
            if (Flowing && k == (Keys.Control | Keys.Y)) { code.Redo(); return true; }
            if (k == (Keys.Control | Keys.K)) { cmds.FocusBox(); return true; }
            if (k == (Keys.Control | Keys.S)) { Save(); return true; }
            if (k == (Keys.Control | Keys.N)) { NewFile(); return true; }
            if (k == (Keys.Control | Keys.O)) { OpenDialog(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }

        // ---- ファイル ----
        bool ConfirmDiscard()
        {
            if (!dirty) return true;
            DialogResult r = Ui.Ask3(this, "保存しないと、変更した内容は失われます。", "変更を保存しますか？", "保存", "保存しない", "キャンセル");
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
            string t = File.ReadAllText(p, Encoding.UTF8); file = p; lastDir = Outside(Path.GetDirectoryName(Path.GetFullPath(p)));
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
                        d.Title = "シナリオ名を決める（同じ名前の .at フォルダを作ります）"; string home = Home(); d.InitialDirectory = home; string def = "シナリオ"; for (int i = 2; Directory.Exists(Path.Combine(home, def + ".at")); i++) def = "シナリオ" + i;
                        d.FileName = def; d.Filter = "シナリオ|*"; d.OverwritePrompt = false;
                        if (d.ShowDialog(this) != DialogResult.OK) return;
                        // 別のシナリオのフォルダの中を選んだときは、その隣に作る
                        string name = Path.GetFileNameWithoutExtension(d.FileName), at = Outside(Path.GetDirectoryName(d.FileName)), dir = Path.Combine(at, name + ".at");
                        if (Directory.Exists(dir)) throw new ScriptError("同じ名前のシナリオがあります: " + dir);
                        Directory.CreateDirectory(dir); file = Path.Combine(dir, name + ".py"); lastDir = at;
                    }
                File.WriteAllText(file, code.Code, new UTF8Encoding(false)); dirty = false; ShowTitle(); ok = true;
            });
            return ok;
        }

        static string Outside(string dir) { while (dir.EndsWith(".at", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(dir) != null) dir = Path.GetDirectoryName(dir); return dir; }
        string lastDir; string Home() { return lastDir != null && Directory.Exists(lastDir) ? lastDir : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); }

        // ---- 画像一覧 ----
        void ShowImages()
        {
            images.Items.Clear(); offsets.Clear();
            Dictionary<string, Bitmap> d = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
            if (file == null) { code.SetImages(d); pics.Note = ""; images.Refill(); if (Flowing) flow.Reload(); return; }
            string[] list = Directory.GetFiles(Path.GetDirectoryName(file), "*.png"); Array.Sort(list, StringComparer.OrdinalIgnoreCase);
            foreach (string p in list)
            {
                string name = Path.GetFileName(p); Bitmap b;
                try { using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(p))) using (Bitmap raw = new Bitmap(ms)) b = new Bitmap(raw); }
                catch (ArgumentException) { continue; }
                d[name] = b; try { Point? o = Clue.Offset(Clue.Load(p)); if (o != null) offsets[name] = o.Value; } catch (ScriptError e) { Log("[注意] " + e.Message); }
                Gallery.Item g = new Gallery.Item(); g.Name = name; g.Image = b; images.Items.Add(g);
            }
            code.SetImages(d); pics.Note = list.Length > 0 ? images.Items.Count + " 個" : ""; images.Refill(); MarkUnused(); if (Flowing) flow.Reload();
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
            foreach (Gallery.Item g in images.Items) g.Unused = u.Contains(g.Name); images.Invalidate();
        }
        void CleanImages()
        {
            if (running || file == null) return;
            Try(delegate
            {
                List<string> u = Unused(); u.Sort(StringComparer.OrdinalIgnoreCase);
                if (u.Count == 0) { Ui.Tell(this, "使っていない画像はありません。", "画像の整理", false); return; }
                using (Sheet f = new Sheet("画像の整理", 520, 420)) using (Gallery l = new Gallery())
                {
                    Label t = new Label(); t.Text = "コードで使っていない画像です。チェックしたものをごみ箱へ移します。"; t.SetBounds(Ui.S(20), Ui.S(16), Ui.S(480), Ui.S(24)); t.ForeColor = Ui.Sub;
                    l.Picking = true; foreach (string n in u) { Gallery.Item g = new Gallery.Item(); g.Name = n; g.Image = code.Images[n]; l.Items.Add(g); } l.SetBounds(Ui.S(16), Ui.S(46), Ui.S(490), Ui.S(304)); l.Refill();
                    Pill ok = Sheet.Act("ごみ箱へ", "trash", Look.Fill, DialogResult.OK), no = Sheet.Act("キャンセル", null, Look.Line, DialogResult.Cancel); f.Controls.Add(t); f.Controls.Add(l); f.Foot(new Pill[0], new Pill[] { no, ok }); f.AcceptButton = ok; f.CancelButton = no;
                    if (f.ShowDialog(this) != DialogResult.OK) return;
                    List<string> pick = new List<string>(); foreach (Gallery.Item g in l.Items) if (g.On) pick.Add(g.Name);
                    Recycle(pick, false);
                }
            });
        }
        void Recycle(IList<string> names, bool ask)
        {
            if (running || names.Count == 0) return;
            if (ask && !Ui.Ask(this, names[0] + (Unused().Contains(names[0]) ? "" : "\nこの画像はコードで使われています。"), "ごみ箱へ移しますか？", "ごみ箱へ", "キャンセル")) return;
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
            if (p.Problem != null) { Ui.Tell(this, p.Problem, "ここでは編集できません", false); return; }
            string path = Path.Combine(Path.GetDirectoryName(file), p.Name), before = p.Build(); JObj clue = null; try { clue = Clue.Load(path); } catch (ScriptError e) { Log("[エラー] " + e.Message); }
            JObj im = clue == null ? null : clue.Obj("image"); bool viaFile = im != null && p.Similar == null && p.Dx == 0 && p.Dy == 0; // コードに条件が書かれていなければ、手がかりファイルのほうを直す
            if (viaFile) { p.Similar = im.ContainsKey("similar") ? (double)im["similar"] : 0.7; p.Dx = im.Int("dx"); p.Dy = im.Int("dy"); }
            int dx0 = p.Dx, dy0 = p.Dy;
            PatternDialog.State st = new PatternDialog.State(); st.Expr = p; st.HasClue = clue != null; st.Image = new Bitmap(code.Images[p.Name]);
            try
            {
                while (true)
                {
                    DialogResult r; using (PatternDialog d = new PatternDialog(st)) r = d.ShowDialog(this);
                    // 押す位置をずらしたら、部品名で探すときも同じだけずらす
                    if (viaFile && r != DialogResult.Cancel)
                    {
                        JObj sh = clue.Obj("shift") ?? new JObj(); int a1 = sh.Int("dx") + p.Dx - im.Int("dx"), a2 = sh.Int("dy") + p.Dy - im.Int("dy");
                        if (a1 != 0 || a2 != 0) clue["shift"] = new JObj().Set("dx", a1).Set("dy", a2); else clue.Remove("shift");
                        im = Clue.Image(p.Similar ?? 0.7, p.Dx, p.Dy); clue["image"] = im; Clue.Save(path, clue); offsets[p.Name] = new Point(p.Dx, p.Dy); code.Invalidate();
                    }
                    if (r == DialogResult.Abort)
                    {
                        JObj copy = (JObj)Json.Parse(Json.Write(clue, -1)); using (ClueDialog d = new ClueDialog(p.Name, copy, new Host(Path.GetDirectoryName(file), Log))) if (d.ShowDialog(this) == DialogResult.OK && d.Changed) { clue = copy; im = clue.Obj("image"); Clue.Save(path, clue); Log(Path.GetFileName(Clue.PathOf(path)) + " を直しました。"); }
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
            using (Sheet f = new Sheet("画像の名前", 420, 260))
            {
                // コードに書いてあるのにまだ無い画像を、名前の候補にする
                string def = rename ?? Names.Free(dir, label, "image");
                if (rename == null)
                foreach (Match m in Regex.Matches(code.Code, "\"([^\"\\\\/:*?<>|]+\\.png)\"")) if (!File.Exists(Path.Combine(dir, m.Groups[1].Value))) { def = m.Groups[1].Value; break; }
                Panel p = new Panel(); p.SetBounds(Ui.S(20), Ui.S(16), Ui.S(380), Ui.S(116)); p.Paint += delegate(object o, PaintEventArgs e) { Ui.Box(e.Graphics, p.ClientRectangle, Ui.S(12), Ui.Back, Color.Transparent, 0); Gallery.Fit(e.Graphics, cut, Rectangle.Inflate(p.ClientRectangle, -Ui.S(12), -Ui.S(10))); };
                Field box = new Field(def, false); box.SetBounds(Ui.S(20), Ui.S(144), Ui.S(380), Ui.S(36)); TextBox t = box.Box;
                Pill ok = Sheet.Act("保存", null, Look.Fill, DialogResult.OK), no = Sheet.Act("キャンセル", null, Look.Line, DialogResult.Cancel);
                f.Controls.Add(box); f.Controls.Add(p); f.Foot(new Pill[0], new Pill[] { no, ok }); f.AcceptButton = ok; f.CancelButton = no; f.ActiveControl = t; f.Shown += delegate { t.Focus(); t.Select(0, Math.Max(0, t.Text.Length - 4)); };
                while (f.ShowDialog(this) == DialogResult.OK)
                {
                    string s = t.Text.Trim(); if (!s.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) s += ".png";
                    if (s.Length <= 4 || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Ui.Tell(f, "\\ / : * ? \" < > | は使えません。空の名前にもできません。", "使えない名前です", true); continue; }
                    if (s.IndexOf('\'') >= 0) { Ui.Tell(f, "名前に ' は使えません。", "使えない名前です", true); continue; }
                    if (rename == null && File.Exists(Path.Combine(dir, s)) && !Ui.Ask(f, s + " は既にあります。今の画像で置き換えますか？", "置き換えの確認", "置き換える", "キャンセル")) continue;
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
                using (RecordPanel p = new RecordPanel(Path.GetDirectoryName(file)))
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
            code.ClearError(); flow.Error = -1;
            Log("▶ " + Path.GetFileName(file) + "  " + DateTime.Now.ToString("HH:mm:ss"));
            WarnIdle();
            string target = file;
            Background(delegate
            {
                RunResult r = new Runner(target, Log).Run();
                Log(r.Outcome == Outcome.Ok ? "■ 完走しました（正常終了）" : r.Outcome == Outcome.Stopped ? "■ 中断" : "■ 失敗");
                if (r.Line > 0) BeginInvoke(new Action(delegate { code.MarkError(r.Line); flow.Error = r.Line - 1; }));
            });
        }
        /// <summary>オートマ専用のChromeを開く。初めてならプロファイルを作る</summary>
        void OpenBrowser()
        {
            if (running) return; bool first = !Cdp.HasProfile;
            Thread t = new Thread(delegate()
            {
                try { Cdp c = Cdp.Get(true); Host.RaiseChrome(c); Log(first ? "専用Chromeを用意しました。Chrome本体へのログイン（同期）は不要です。" : "専用Chromeを前に出しました。"); }
                catch (Exception e) { Log("[エラー] " + e.Message); }
            });
            t.IsBackground = true; t.Start();
        }
        void FirstRun()
        {
            if (Cdp.HasProfile) return;
            if (Ui.Ask(this, "ブラウザ操作用の「専用Chrome」を用意します。\n\n普段のChromeのログインやブックマークとは別になり、影響もありません。Chrome本体へのログイン（同期）は不要です。Googleアカウントでのログインは、自動操作中のブラウザとして断られることがあります。\n\n後から、右上の地球のボタンでも用意できます。", "専用Chromeを用意しますか？", "用意する", "後で")) OpenBrowser();
        }
        /// <summary>使い方のページを、いつものブラウザで開く（ネットにはつながらない）</summary>
        void Manual()
        {
            string b = AppDomain.CurrentDomain.BaseDirectory;
            foreach (string p in new string[] { Path.Combine(b, "manual.html"), Path.GetFullPath(Path.Combine(b, "..", "manual.html")) }) if (File.Exists(p)) { try { using (System.Diagnostics.Process.Start(p)) { } } catch (System.ComponentModel.Win32Exception e) { Log("[エラー] 使い方を開けません: " + e.Message); } return; }
            Ui.Tell(this, "manual.html が見つかりません。オートマのフォルダに入れてください。", "使い方を開けません", true);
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
            Rectangle ps = Screen.PrimaryScreen.Bounds; string say = "撮りたい範囲をドラッグ　（Esc か 右クリックでやめる）"; int w = Ui.Wide(say, Ui.Bold) + Ui.S(48), h = Ui.S(40);
            using (Graphics g = Graphics.FromImage(dim)) { Rectangle q = new Rectangle(ps.X - vs.X + (ps.Width - w) / 2, ps.Y - vs.Y + Ui.S(24), w, h); Ui.Box(g, q, h / 2f, Color.White, Color.Transparent, 0); TextRenderer.DrawText(g, say, Ui.Bold, q, Ui.Ink, Ui.Mid); }
            AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Bounds = vs;
            TopMost = true; ShowInTaskbar = false; DoubleBuffered = true; Cursor = Cursors.Cross; KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.DrawImage(dim, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
            if (Selected.Width > 0 && Selected.Height > 0) { e.Graphics.DrawImage(shot, Selected, Selected, GraphicsUnit.Pixel); using (Pen p = new Pen(Ui.Blue4, 2)) e.Graphics.DrawRectangle(p, Rectangle.Inflate(Selected, 1, 1)); }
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
