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
        /// <summary>表の見出しで見分けている目印か。同じ見た目のボタンが行ごとに並ぶので、画像では探さない</summary>
        public static bool InTable(JObj c) { JObj d = c == null ? null : c.Obj("dom"); if (d != null) foreach (object o in d.List("find")) if (((JObj)o).Str("why").StartsWith("表の「")) return true; return false; }
        public static Point? Offset(JObj c) { JObj i = c == null ? null : c.Obj("image"); return i == null ? (Point?)null : new Point(i.Int("dx"), i.Int("dy")); }
    }

    /// <summary>手がかりを上から順に見て、試し、直す画面</summary>
    internal sealed class ClueDialog : Sheet
    {
        readonly JObj clue; readonly List<object> dom; readonly RowList list = new RowList(); readonly Field full = new Field("", true); readonly Host host;
        public bool Changed; bool table;
        public ClueDialog(string name, JObj c, Host h) : base(name + " の手がかり", 780, 480)
        {
            clue = c; host = h; JObj d = c.Obj("dom"); dom = d == null ? null : d.List("find"); if (d != null) d["find"] = dom; int w = ClientSize.Width - M * 2;
            Say("上から順に試します。1つに決まらない手がかりは使わず、次へ進みます。", M, Ui.S(16), w, Ui.Sub);
            int x = M; Btn("今の画面で試す", "target", Look.Tonal, ref x, Test); Btn("追加", "plus", Look.Line, ref x, Add); Btn("直す", "edit", Look.Line, ref x, Edit); Btn("消す", "trash", Look.Line, ref x, Del); Btn("上へ", "up", Look.Line, ref x, delegate { MoveBy(-1); }); Btn("下へ", "down", Look.Line, ref x, delegate { MoveBy(1); });
            list.SetBounds(M, Ui.S(96), w, Ui.S(222)); list.DoubleClick += delegate { Edit(); }; list.Changed += delegate { RowList.Item c1 = list.Current; JObj f1 = c1 == null ? null : c1.Tag as JObj; full.Box.Text = c1 == null ? "" : f1 != null && f1.Str("why").Length > 0 ? "【" + f1.Str("why") + "】\r\n" + c1.Text : c1.Text; };
            full.Box.ReadOnly = true; full.SetBounds(M, Ui.S(328), w, Ui.S(76)); Controls.Add(list); Controls.Add(full);
            Pill ok = Act("OK", null, Look.Fill, DialogResult.OK), no = Act("キャンセル", null, Look.Line, DialogResult.Cancel); Foot(new Pill[0], new Pill[] { no, ok }); CancelButton = no; ActiveControl = list; Fill();
        }
        void Btn(string t, string icon, Look k, ref int x, Action a) { Pill b = new Pill(t, icon, k, Ui.Blue); b.Location = new Point(x, Ui.S(50)); b.Click += delegate { a(); }; Controls.Add(b); x += b.Width + Ui.S(8); }
        void Row(string how, string what, object tag) { RowList.Item i = new RowList.Item(); i.Kind = how; i.Text = what; i.Tag = tag; list.Items.Add(i); }
        void Fill()
        {
            int at = Math.Max(0, list.Index); list.Items.Clear();
            if (dom != null) foreach (object o in dom) { JObj f = (JObj)o; Row(f.Str("by") == "css" ? "CSS" : "XPath", f.Str("value"), f); }
            JObj u = clue.Obj("ui"); if (u != null) { string p = ""; foreach (object o in u.List("parents")) p += " ＜ " + ((JObj)o).Str("name"); Row("UI Automation", u.Str("type") + "「" + u.Str("name") + "」" + (u.Str("id").Length > 0 ? " id=" + u.Str("id") : "") + p + (u.Str("app").Length > 0 ? "（" + u.Str("app") + "）" : ""), "ui"); }
            table = Clue.InTable(clue); Row("画像", table ? "表の中なので使わない（同じ見た目が並ぶため）" : "見た目で探す（最後の手段）", "image"); list.Index = at;
        }
        JObj Sel { get { return list.Current == null ? null : list.Current.Tag as JObj; } }
        void Test()
        {
            UseWaitCursor = true; Application.DoEvents();
            foreach (RowList.Item i in list.Items)
            {
                JObj f = i.Tag as JObj; string r = f != null ? Try(f) : (string)i.Tag == "ui" ? host.TestPart(clue.Obj("ui")) : table ? "使いません" : "「押す位置」の画面で確認"; i.Result = r; i.Hue = r == "1つに決まる" ? Ui.Green : f == null && (string)i.Tag == "image" ? Ui.Sub : Ui.Red; list.Invalidate(); Application.DoEvents();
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
            using (Sheet f = new Sheet("XPath または CSSセレクター", 620, 184))
            {
                Field b = new Field(v, true); TextBox t = b.Box; b.SetBounds(Ui.S(20), Ui.S(18), Ui.S(580), Ui.S(92)); f.Controls.Add(b); Pill ok = Act("OK", null, Look.Fill, DialogResult.OK), no = Act("キャンセル", null, Look.Line, DialogResult.Cancel); f.Foot(new Pill[0], new Pill[] { no, ok }); f.CancelButton = no; f.ActiveControl = t;
                if (f.ShowDialog(this) != DialogResult.OK) return null; string s = t.Text.Replace("\r", "").Replace("\n", " ").Trim(); return s.Length == 0 || s == v ? null : s;
            }
        }
        bool Put(JObj f, string v)
        {
            JObj n = new JObj().Set("by", v.StartsWith("/") || v.StartsWith("(") ? "xpath" : "css").Set("value", v).Set("why", "手で書いた"); string r = Try(n);
            if (r != "1つに決まる" && !Ui.Ask(this, "（" + r + "）\n\nこのまま入れますか？", "今の画面では1つに決まりません", "このまま入れる", "キャンセル")) return false;
            foreach (KeyValuePair<string, object> k in n) f[k.Key] = k.Value; Changed = true; return true;
        }
        void Edit() { JObj f = Sel; if (f == null) return; string v = Ask(f.Str("value")); if (v != null && Put(f, v)) Fill(); }
        void Add()
        {
            if (dom == null) { Ui.Tell(this, "ブラウザの手がかりは、専用Chromeで記録した画像にだけ追加できます。", "追加できません", false); return; }
            string v = Ask(""); JObj f = new JObj(); if (v != null && Put(f, v)) { dom.Insert(0, f); Fill(); }
        }
        void Del() { if (list.Current == null) return; if (Sel != null) dom.Remove(Sel); else if ((string)list.Current.Tag == "ui") clue.Remove("ui"); else return; Changed = true; Fill(); }
        void MoveBy(int d) { JObj f = Sel; if (f == null) return; int i = dom.IndexOf(f), j = i + d; if (j < 0 || j >= dom.Count) return; dom.RemoveAt(i); dom.Insert(j, f); Changed = true; Fill(); list.Index = j; }
    }
}
