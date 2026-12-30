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
                if (i.Name.Length > 0) { if (first.Name.Length == 0) first.Name = i.Name; break; }
                e = TreeWalker.ControlViewWalker.GetParent(e);
            }
            return first;
        }

        /// <summary>相手が固まっていても待ちすぎないように、時間を区切って尋ねる</summary>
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
