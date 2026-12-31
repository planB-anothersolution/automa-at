using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>画面の操作以外の命令：窓、ファイル、クリップボード、問いかけなど</summary>
    public sealed partial class Host
    {
        Host parent; int depth;
        internal string ExcelPath(string p) { return Full(p, true); }
        string Full(string p, bool make)
        {
            string f = Path.GetFullPath(Path.Combine(dir, p)); if (make) Directory.CreateDirectory(Path.GetDirectoryName(f)); return f;
        }

        // ---- ファイル（場所を省いたら、.at フォルダの中） ----
        static Encoding Guess(byte[] b)
        {
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return new UTF8Encoding(true);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode;
            try { new UTF8Encoding(false, true).GetCharCount(b); return new UTF8Encoding(false); } catch (ArgumentException) { return Encoding.GetEncoding(932); } // Excelの「CSV」はShift_JIS
        }
        static byte[] Bytes(string f)
        {
            using (FileStream s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); } // Excelで開いたままでも読む
        }
        public bool FileExists(string p) { return File.Exists(Full(p, false)); }
        public string ReadText(string p)
        {
            Check(); string f = Full(p, false); if (!File.Exists(f)) throw new ScriptError("ファイルがありません: " + f);
            byte[] b = Bytes(f); return Guess(b).GetString(b).TrimStart('\uFEFF').Replace("\r\n", "\n");
        }
        public void WriteText(string p, string text, bool append, bool bom)
        {
            Check(); string f = Full(p, true); text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            try
            {
                if (append && File.Exists(f) && new FileInfo(f).Length > 0)
                {
                    byte[] old = Bytes(f); Encoding e = Guess(old); byte[] add = e.GetBytes((old[old.Length - 1] == 10 || old[old.Length - 1] == 0 ? "" : "\r\n") + text);
                    using (FileStream s = new FileStream(f, FileMode.Append, FileAccess.Write)) s.Write(add, 0, add.Length);
                }
                else File.WriteAllText(f, text, new UTF8Encoding(bom));
            }
            catch (IOException e) { throw new ScriptError(Path.GetFileName(f) + " に書き込めません。Excelなどで開いていたら閉じてください。（" + e.Message + "）"); }
        }
        public string Screenshot(string p, int x, int y, int w, int h)
        {
            Check(); if (!p.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) p += ".png"; string f = Full(p, true); Rectangle r = w > 0 ? new Rectangle(x, y, w, h) : SystemInformation.VirtualScreen;
            using (Bitmap b = Shot(r)) b.Save(f, ImageFormat.Png); return f;
        }
        public string GetClip() { Check(); for (int i = 0; ; i++) try { return Clipboard.GetText().Replace("\r\n", "\n"); } catch (System.Runtime.InteropServices.ExternalException) { if (i >= 9) throw new ScriptError("クリップボードを読めません。ほかのアプリが使用中です。"); Sleep(0.1); } }
        public void SetClip(string s) { Check(); if (s.Length == 0) Clipboard.Clear(); else Clipboard.SetDataObject(s, true, 10, 50); }

        // ---- 問いかけ ----
        public bool Confirm(string msg, string title) { Check(); bool r = Ui.Ask(null, msg, title, "はい", "いいえ"); Check(); return r; }
        /// <summary>やめたら null</summary>
        public string AskText(string msg, string def, bool secret) { Check(); string r = Ui.AskText(msg, def, secret); Check(); return r; }
        public int Choose(string msg, string[] items) { Check(); int r = Ui.Choose(msg, items); Check(); return r; }

        // ---- アプリと窓 ----
        public void OpenApp(string path, string args)
        {
            Check(); dom = false; string near = path.IndexOf("://", StringComparison.Ordinal) < 0 ? Full(path, false) : path;
            try { ProcessStartInfo i = new ProcessStartInfo(File.Exists(near) || Directory.Exists(near) ? near : path, args); i.UseShellExecute = true; i.WorkingDirectory = dir; using (Process.Start(i)) { } }
            catch (Win32Exception e) { throw new ScriptError("開けません: " + path + "（" + e.Message + "）"); }
            catch (FileNotFoundException) { throw new ScriptError("見つかりません: " + path); }
        }
        /// <summary>題名に文字を含む窓。ぴったり同じものがあれば、それを選ぶ</summary>
        IntPtr Window(string title, double timeout)
        {
            Stopwatch w = Stopwatch.StartNew();
            while (true)
            {
                Check(); List<KeyValuePair<IntPtr, string>> hit = new List<KeyValuePair<IntPtr, string>>(), same = new List<KeyValuePair<IntPtr, string>>();
                foreach (KeyValuePair<IntPtr, string> k in Native.Windows()) if (!Native.IsMine(k.Key) && k.Value.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0) { hit.Add(k); if (k.Value == title) same.Add(k); }
                if (same.Count == 1) return same[0].Key; if (hit.Count == 1) return hit[0].Key;
                if (hit.Count > 1) { List<string> n = new List<string>(); foreach (KeyValuePair<IntPtr, string> k in hit) if (n.Count < 5) n.Add("「" + k.Value + "」"); throw new ScriptError("「" + title + "」に当てはまる窓が " + hit.Count + " 個あります。題名をもっと詳しく書いてください： " + string.Join(" ", n.ToArray())); }
                if (w.Elapsed.TotalSeconds >= timeout) return IntPtr.Zero; Sleep(0.2);
            }
        }
        public bool WindowExists(string title, double timeout)
        {
            Stopwatch w = Stopwatch.StartNew();
            while (true) { Check(); foreach (KeyValuePair<IntPtr, string> k in Native.Windows()) if (!Native.IsMine(k.Key) && k.Value.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0) return true; if (w.Elapsed.TotalSeconds >= timeout) return false; Sleep(0.2); }
        }
        public void FocusWindow(string title, double timeout)
        {
            IntPtr h = Window(title, timeout); if (h == IntPtr.Zero) throw new ScriptError("「" + title + "」という題名の窓が、" + timeout + " 秒以内に見つかりません。");
            dom = false; for (int i = 0; i < 10 && Native.Foreground() != h; i++) { Native.Raise(h); Sleep(0.1); }
            if (Native.Foreground() != h) throw new ScriptError("「" + title + "」を手前に出せませんでした。今手前にあるのは " + Native.Front());
        }
        public void CloseWindow(string title) { IntPtr h = Window(title, 0); if (h == IntPtr.Zero) throw new ScriptError("「" + title + "」という題名の窓がありません。"); Native.Close(h); Sleep(0.3); }

        // ---- 文字を取り出す ----
        public string DomText(Hit h) { Cdp c = Cdp.Get(false); if (c == null) throw new ScriptError("専用Chromeが閉じられました。"); c.Settle(Check); if (h.Dom == null) { string n; h.Dom = c.Find(h.Clue, out n); if (h.Dom == null) throw new ScriptError("要素が見つかりません: " + n); } return c.Text(h.Dom); }
        public string PartText(int x, int y) { Check(); string s = null; Thread t = new Thread(delegate() { s = UiaItem.ValueAt(x, y); }); t.IsBackground = true; t.Start(); if (!t.Join(3000)) throw new ScriptError("アプリが返事をしないため、文字を取り出せません。"); if (s == null) throw new ScriptError("この場所からは文字を取り出せません（アプリが文字を公開していません）。"); return s; }
        Cdp Page() { Check(); Cdp c = Cdp.Get(false); if (c == null) throw new ScriptError("専用Chromeが開いていません。先に openChrome( ) で開いてください。"); c.Settle(Check); return c; }
        /// <summary>今のページでJavaScriptを動かし、結果をJSONで返す</summary>
        public string Js(string code) { try { return Page().Js(code); } catch (Cdp.CdpError e) { throw new ScriptError("ページで実行できません: " + e.Message); } }

        // ---- 別のものを呼ぶ ----
        public int RunAt(string name)
        {
            Check(); if (depth >= 10) throw new ScriptError("呼び出しが深すぎます（10段まで）。自分自身を呼んでいないか確かめてください。");
            string at = name.EndsWith(".at", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".py", StringComparison.OrdinalIgnoreCase) ? name : name + ".at", up = Path.GetDirectoryName(dir.TrimEnd('\\', '/')) ?? dir;
            string path = Path.Combine(up, at); if (!File.Exists(path) && !Directory.Exists(path)) path = Full(at, false);
            log("→ " + name + " を呼びます。"); Runner r = new Runner(path, log); r.Under(this); RunResult x = r.Run(); Check(); log("← " + name + " から戻りました。"); return x.ExitCode;
        }
        internal void Under(Host p) { parent = p; depth = p.depth + 1; }
        internal bool Nested { get { return parent != null; } }
    }
}
