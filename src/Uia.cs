using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace AutomaAt
{
    /// <summary>
    /// UI Automation：Windowsに「ここにあるのは何という部品か」を尋ねる。
    /// 答えない画面もあるので、使えなければ null を返して画像だけで進める。入力欄の中身は読まない。
    /// </summary>
    internal sealed class UiaItem
    {
        public string Name = "", Type = ""; public Rectangle Box; public long At;
        public JObj Clue; // 再生時に探すための手がかり（名前を持っている部品そのもののもの）

        static readonly HashSet<string> CutTypes = new HashSet<string> { "Button", "Hyperlink", "MenuItem", "TabItem", "ListItem", "TreeItem", "Text", "Image", "SplitButton", "HeaderItem" };
        /// <summary>この部品の枠を、そのまま目印の切り抜きに使ってよいか</summary>
        public bool GoodBox { get { return CutTypes.Contains(Type) && Box.Width >= 14 && Box.Height >= 10 && Box.Width <= 320 && Box.Height <= 90; } }

        public static UiaItem FromPoint(int x, int y)
        {
            try { return Ask(x, y); }
            catch (Exception) { return null; } // 部品が消えた、相手が応答しない、UI Automationが無い等。記録は止めない
        }

        static UiaItem Ask(int x, int y)
        {
            AutomationElement e = AutomationElement.FromPoint(new System.Windows.Point(x, y)); UiaItem first = null;
            for (int up = 0; up < 4 && e != null; up++) // 名前のない部品なら、包んでいる部品の名前を見る
            {
                AutomationElement.AutomationElementInformation c = e.Current; System.Windows.Rect r = c.BoundingRectangle;
                if (r.IsEmpty || r.Width > 700 || r.Height > 200) break; // 画面全体や大きな枠の名前は役に立たない
                UiaItem i = new UiaItem(); i.Name = (c.Name ?? "").Trim(); i.Type = c.ControlType.ProgrammaticName.Replace("ControlType.", "");
                i.Box = Rectangle.FromLTRB((int)Math.Round(r.Left), (int)Math.Round(r.Top), (int)Math.Round(r.Right), (int)Math.Round(r.Bottom));
                if (!i.Box.Contains(x, y)) break;
                if (first == null) first = i;
                if (i.Name.Length > 0) { if (first.Name.Length == 0) first.Name = i.Name; first.Clue = Describe(e, c, i.Type); break; }
                e = TreeWalker.ControlViewWalker.GetParent(e);
            }
            return first;
        }

        static bool Stable(string id) { return id.Length > 0 && id.Length <= 60 && !System.Text.RegularExpressions.Regex.IsMatch(id, @"^\d+$|\d{4,}|[0-9a-f]{8}|:|^(ember|react|radix|mui)"); }
        static JObj Describe(AutomationElement e, AutomationElement.AutomationElementInformation c, string type)
        {
            if (c.Name.Length > 80) return null;
            string id = c.AutomationId ?? "", app = ""; try { using (System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById(c.ProcessId)) app = p.ProcessName; } catch (Exception) { }
            List<object> up = new List<object>(); AutomationElement a = e;
            for (int i = 0; i < 12 && up.Count < 3; i++)
            {
                a = TreeWalker.ControlViewWalker.GetParent(a); if (a == null) break; string t = a.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""), n = a.Current.Name ?? "";
                if (t == "Window" || t == "Document") break; if (n.Length > 0 && n.Length <= 60 && n != c.Name) up.Add(new JObj().Set("name", n).Set("type", t));
            }
            return new JObj().Set("app", app).Set("id", Stable(id) ? id : "").Set("name", c.Name).Set("type", type).Set("parents", up);
        }

        /// <summary>
        /// 部品を探す。idがあればidで、無ければ名前で。複数あれば親の名前で絞り、それでも決まらなければ返さない。
        /// 隠れていたら、スクロールと窓の前面化をしてから確かめる（test のときは画面を動かさず、個数だけ見る）。
        /// </summary>
        public static UiaItem Find(JObj ui, Rectangle area, IntPtr front, int me, bool test, Func<bool> cancel, out string note)
        {
            string name = ui.Str("name"), type = ui.Str("type"), id = ui.Str("id"), app = ui.Str("app"); note = "同じ名前の部品はありません"; int pid = -1;
            List<AutomationElement> near = new List<AutomationElement>(), far = new List<AutomationElement>(); Dictionary<int, string> names = new Dictionary<int, string>();
            try { if (front != IntPtr.Zero) pid = AutomationElement.FromHandle(front).Current.ProcessId; } catch (Exception) { }
            foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition))
            {
                try
                {
                    int p = w.Current.ProcessId; if (p == me) continue; string n;
                    if (app.Length > 0) { if (!names.TryGetValue(p, out n)) { using (System.Diagnostics.Process q = System.Diagnostics.Process.GetProcessById(p)) names[p] = n = q.ProcessName; } if (!string.Equals(n, app, StringComparison.OrdinalIgnoreCase)) continue; }
                    else if (w.Current.IsOffscreen) continue;
                    if (p == pid) near.Add(w); else far.Add(w);
                }
                catch (Exception) { }
            }
            if (app.Length > 0 && near.Count + far.Count == 0) { note = app + " の窓が開いていません"; return null; }
            foreach (List<AutomationElement> group in new List<AutomationElement>[] { near, far })
                for (int pass = id.Length > 0 ? 0 : 1; pass < 2; pass++)
                {
                    List<AutomationElement[]> hit = new List<AutomationElement[]>();
                    foreach (AutomationElement w in group)
                    {
                        if (cancel()) { note = "部品を探すのに時間がかかりすぎました"; return null; }
                        try
                        {
                            foreach (AutomationElement e in w.FindAll(TreeScope.Descendants, pass == 0 ? new PropertyCondition(AutomationElement.AutomationIdProperty, id) : new PropertyCondition(AutomationElement.NameProperty, name)))
                                if (type.Length == 0 || e.Current.ControlType.ProgrammaticName == "ControlType." + type) if (!e.Current.BoundingRectangle.IsEmpty) hit.Add(new AutomationElement[] { e, w });
                        }
                        catch (Exception) { } // 探している間に消えた窓など
                    }
                    if (hit.Count > 1) hit = Narrow(hit, ui.List("parents"));
                    if (hit.Count > 1) { note = "当てはまる部品が " + hit.Count + " 個あり、どれか決められません"; return null; }
                    if (hit.Count == 0) continue;
                    AutomationElement f = hit[0][0]; UiaItem r = Place(f, name, type); if (test) { note = ""; return r; }
                    if (!Ready(f, r, area))
                    {
                        object sc; try { if (f.TryGetCurrentPattern(ScrollItemPattern.Pattern, out sc)) ((ScrollItemPattern)sc).ScrollIntoView(); } catch (Exception) { }
                        try { int h = hit[0][1].Current.NativeWindowHandle; if (h != 0) Native.Raise(new IntPtr(h)); } catch (Exception) { }
                        Thread.Sleep(350); r = Place(f, name, type);
                        if (!Ready(f, r, area)) { note = "部品はありますが、前に出しても見えません（ほかの窓に隠れているか、探す範囲の外です）"; return null; }
                    }
                    note = ""; return r;
                }
            return null;
        }
        static UiaItem Place(AutomationElement e, string name, string type)
        {
            System.Windows.Rect r = e.Current.BoundingRectangle; UiaItem i = new UiaItem(); i.Name = name; i.Type = type;
            if (!r.IsEmpty) i.Box = Rectangle.FromLTRB((int)Math.Round(r.Left), (int)Math.Round(r.Top), (int)Math.Round(r.Right), (int)Math.Round(r.Bottom)); return i;
        }
        static bool Ready(AutomationElement e, UiaItem i, Rectangle area)
        {
            int x = i.Box.X + i.Box.Width / 2, y = i.Box.Y + i.Box.Height / 2; if (i.Box.Width <= 0 || !area.Contains(x, y)) return false;
            try { return Shown(e, x, y); } catch (Exception) { return false; }
        }
        /// <summary>記録したときの親の名前と、いちばん多く一致するものだけ残す</summary>
        static List<AutomationElement[]> Narrow(List<AutomationElement[]> hit, List<object> parents)
        {
            if (parents.Count == 0) return hit; int best = 0; List<AutomationElement[]> keep = hit;
            foreach (AutomationElement[] h in hit)
            {
                int n = 0; HashSet<string> up = new HashSet<string>(); AutomationElement a = h[0];
                try { for (int i = 0; i < 12; i++) { a = TreeWalker.ControlViewWalker.GetParent(a); if (a == null) break; up.Add(a.Current.Name ?? ""); } } catch (Exception) { }
                foreach (object o in parents) if (up.Contains(((JObj)o).Str("name"))) n++;
                if (n > best) { best = n; keep = new List<AutomationElement[]>(); } if (n == best && best > 0) keep.Add(h);
            }
            return keep;
        }
        /// <summary>その点にいま見えているのが、本当にその部品か（別の窓に隠れていないか）</summary>
        static bool Shown(AutomationElement e, int x, int y)
        {
            AutomationElement p = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            for (int up = 0; up < 6 && p != null; up++) { if (Automation.Compare(p, e)) return true; p = TreeWalker.ControlViewWalker.GetParent(p); }
            return false;
        }

        /// <summary>相手が固まっていても待ちすぎないように、時間を区切って尋ねる</summary>
        /// <summary>その場所の部品が公開している文字。入力欄なら中身、それ以外は名前</summary>
        public static string ValueAt(int x, int y)
        {
            try
            {
                AutomationElement e = AutomationElement.FromPoint(new System.Windows.Point(x, y)); object o; if (e == null) return null;
                if (e.TryGetCurrentPattern(ValuePattern.Pattern, out o)) return ((ValuePattern)o).Current.Value ?? "";
                return string.IsNullOrEmpty(e.Current.Name) ? null : e.Current.Name;
            }
            catch (Exception) { return null; }
        }
        public static UiaItem AtWithin(int x, int y, int ms)
        {
            UiaItem r = null; Thread t = new Thread(delegate() { r = FromPoint(x, y); }); t.IsBackground = true; t.SetApartmentState(ApartmentState.MTA); t.Start();
            return t.Join(ms) ? r : null;
        }
    }

    /// <summary>画像ファイルの名前付け</summary>
    internal static class Names
    {
        /// <summary>部品の名前を、ファイル名とコードの両方で安全な形にする。使えなければ null</summary>
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            StringBuilder b = new StringBuilder();
            foreach (char c in s)
            {
                if (b.Length >= 24) break;
                bool ok = char.IsLetterOrDigit(c) || c == '-' || c == '(' || c == ')' || c == '（' || c == '）' || c == '・' || c == 'ー' || c == '.' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark;
                if (ok) b.Append(c); else if (b.Length > 0 && b[b.Length - 1] != '_') b.Append('_');
            }
            string r = b.ToString().Trim('_', '.', ' ');
            if (r.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) r = r.Substring(0, r.Length - 4);
            if (r.Length == 0) return null;
            string head = r.Split('.')[0].ToUpperInvariant();
            if (head == "CON" || head == "PRN" || head == "AUX" || head == "NUL" || (head.Length == 4 && (head.StartsWith("COM") || head.StartsWith("LPT")) && char.IsDigit(head[3]))) r = "_" + r; // Windowsの予約名
            return r;
        }
        /// <summary>重ならないファイル名。名前があれば「保存.png」「保存_2.png」、無ければ「rec01.png」</summary>
        public static string Free(string dir, string label, string serial)
        {
            string c = Clean(label);
            for (int n = 1; ; n++)
            {
                string s = (c == null ? serial + n.ToString("00") : n == 1 ? c : c + "_" + n) + ".png";
                if (!File.Exists(Path.Combine(dir, s))) return s;
            }
        }
    }
}
