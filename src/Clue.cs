using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>
    /// 手がかりファイル（保存.png の隣の 保存.json）。
    /// dom=XPath/CSS、ui=UI Automation、image=画像の一致条件と押す位置、shift=部品の中心からのずれ。
    /// どれを先に使うかはここではなく、実行側の優先順位で決まる。
    /// </summary>
    internal static class Clue
    {
        public static string PathOf(string image) { return Path.ChangeExtension(image, ".json"); }
        public static JObj Load(string image)
        {
            string p = PathOf(image); if (!File.Exists(p)) return null;
            try { return Json.Parse(File.ReadAllText(p, Encoding.UTF8)) as JObj; } catch (FormatException e) { throw new ScriptError(Path.GetFileName(p) + ": " + e.Message); }
        }
        public static void Save(string image, JObj c) { File.WriteAllText(PathOf(image), Json.Write(c, 0) + "\n", new UTF8Encoding(false)); }
        public static JObj Image(double similar, int dx, int dy) { return new JObj().Set("similar", similar).Set("dx", dx).Set("dy", dy); }
        public static Point? Offset(JObj c) { JObj i = c == null ? null : c.Obj("image"); return i == null ? (Point?)null : new Point(i.Int("dx"), i.Int("dy")); }
    }

    /// <summary>手がかりを上から順に見て、試し、直す画面</summary>
    internal sealed class ClueDialog : Form
    {
        readonly JObj clue; readonly List<object> dom; readonly ListView list = new ListView(); readonly TextBox full = new TextBox(); readonly Host host;
        public bool Changed;
        public ClueDialog(string name, JObj c, Host h, Font font)
        {
            clue = c; host = h; JObj d = c.Obj("dom"); dom = d == null ? null : d.List("find"); if (d != null) d["find"] = dom;
            Font = font; Text = name + " の手がかり"; AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(760, 420); StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.FixedDialog;
            Label t = new Label(); t.Text = "上から順に試します。1つに決まらない手がかりは使わず、次へ進みます。"; t.SetBounds(12, 10, 736, 22);
            list.View = View.Details; list.FullRowSelect = true; list.HideSelection = false; list.MultiSelect = false; list.SetBounds(12, 36, 736, 230);
            list.Columns.Add("順", 36); list.Columns.Add("方法", 110); list.Columns.Add("内容", 380); list.Columns.Add("今の画面で", 190); list.DoubleClick += delegate { Edit(); }; list.SelectedIndexChanged += delegate { full.Text = list.SelectedItems.Count > 0 ? list.SelectedItems[0].SubItems[2].Text : ""; };
            full.Multiline = true; full.ReadOnly = true; full.ScrollBars = ScrollBars.Vertical; full.SetBounds(12, 272, 736, 60);
            int x = 12; Btn("試す", ref x, 338, 84, Test); Btn("直す", ref x, 338, 74, Edit); Btn("追加", ref x, 338, 74, Add); Btn("消す", ref x, 338, 74, Del); Btn("上へ", ref x, 338, 74, delegate { MoveBy(-1); }); Btn("下へ", ref x, 338, 74, delegate { MoveBy(1); });
            x = 560; Btn("OK", ref x, 380, 90, delegate { DialogResult = DialogResult.OK; }); Btn("やめる", ref x, 380, 90, delegate { DialogResult = DialogResult.Cancel; });
            Controls.Add(t); Controls.Add(list); Controls.Add(full); Fill();
        }
        void Btn(string t, ref int x, int y, int w, Action a) { Button b = new Button(); b.Text = t; b.SetBounds(x, y, w, 30); b.Click += delegate { a(); }; Controls.Add(b); x += w + 8; }
        void Row(string how, string what, object tag) { ListViewItem i = new ListViewItem(new string[] { (list.Items.Count + 1).ToString(), how, what, "" }); i.Tag = tag; list.Items.Add(i); }
        void Fill()
        {
            int at = list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : 0; list.Items.Clear();
            if (dom != null) foreach (object o in dom) { JObj f = (JObj)o; Row(f.Str("by") == "css" ? "CSS" : "XPath", f.Str("value"), f); }
            JObj u = clue.Obj("ui"); if (u != null) { string p = ""; foreach (object o in u.List("parents")) p += " ＜ " + ((JObj)o).Str("name"); Row("UI Automation", u.Str("type") + "「" + u.Str("name") + "」" + (u.Str("id").Length > 0 ? " id=" + u.Str("id") : "") + p + (u.Str("app").Length > 0 ? "（" + u.Str("app") + "）" : ""), "ui"); }
            Row("画像", "見た目で探す（最後の手段）", "image"); if (at < list.Items.Count) list.Items[at].Selected = true;
        }
        JObj Sel { get { return list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as JObj : null; } }
        void Test()
        {
            UseWaitCursor = true; Application.DoEvents();
            foreach (ListViewItem i in list.Items)
            {
                JObj f = i.Tag as JObj; string r = f != null ? Try(f) : (string)i.Tag == "ui" ? host.TestPart(clue.Obj("ui")) : "前の画面の「今の画面で試す」で確認"; i.SubItems[3].Text = r; i.UseItemStyleForSubItems = true; i.ForeColor = r == "1つに決まる" ? Color.SeaGreen : f == null && r.StartsWith("前の") ? Color.DimGray : Color.Firebrick; Application.DoEvents();
            }
            UseWaitCursor = false;
        }
        string Try(JObj f)
        {
            try
            {
                Cdp c = Cdp.Get(false); if (c == null) return "専用Chromeが開いていません"; JObj d = clue.Obj("dom"); string n;
                return c.Find(new JObj().Set("url", d.Str("url")).Set("top", d.Bool("top")).Set("find", new List<object> { f }), out n) != null ? "1つに決まる" : n;
            }
            catch (ScriptError e) { return e.Message; } catch (Cdp.CdpError e) { return e.Message; }
        }
        string Ask(string v)
        {
            using (Form f = new Form()) using (TextBox t = new TextBox())
            {
                f.Font = Font; f.Text = "XPath または CSSセレクター"; f.ClientSize = new Size(620, 150); f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MinimizeBox = f.MaximizeBox = false; f.StartPosition = FormStartPosition.CenterParent; t.Multiline = true; t.SetBounds(12, 12, 596, 84); t.Text = v;
                Button ok = new Button(); ok.Text = "OK"; ok.SetBounds(418, 106, 90, 30); ok.DialogResult = DialogResult.OK; Button no = new Button(); no.Text = "やめる"; no.SetBounds(518, 106, 90, 30); no.DialogResult = DialogResult.Cancel; f.Controls.Add(t); f.Controls.Add(ok); f.Controls.Add(no); f.CancelButton = no;
                if (f.ShowDialog(this) != DialogResult.OK) return null; string s = t.Text.Replace("\r", "").Replace("\n", " ").Trim(); return s.Length == 0 || s == v ? null : s;
            }
        }
        bool Put(JObj f, string v)
        {
            JObj n = new JObj().Set("by", v.StartsWith("/") || v.StartsWith("(") ? "xpath" : "css").Set("value", v).Set("why", "手で書いた"); string r = Try(n);
            if (r != "1つに決まる" && MessageBox.Show(this, "今の画面では1つに決まりません。\n（" + r + "）\n\nこのまま入れますか？", "確認", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
            foreach (KeyValuePair<string, object> k in n) f[k.Key] = k.Value; Changed = true; return true;
        }
        void Edit() { JObj f = Sel; if (f == null) return; string v = Ask(f.Str("value")); if (v != null && Put(f, v)) Fill(); }
        void Add()
        {
            if (dom == null) { MessageBox.Show(this, "ブラウザの手がかりは、専用Chromeで記録した画像にだけ追加できます。", "オートマ"); return; }
            string v = Ask(""); JObj f = new JObj(); if (v != null && Put(f, v)) { dom.Insert(0, f); Fill(); }
        }
        void Del() { if (list.SelectedItems.Count == 0) return; if (Sel != null) dom.Remove(Sel); else if ((string)list.SelectedItems[0].Tag == "ui") clue.Remove("ui"); else return; Changed = true; Fill(); }
        void MoveBy(int d) { JObj f = Sel; if (f == null) return; int i = dom.IndexOf(f), j = i + d; if (j < 0 || j >= dom.Count) return; dom.RemoveAt(i); dom.Insert(j, f); Changed = true; Fill(); list.SelectedItems.Clear(); list.Items[j].Selected = true; }
    }
}
