using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;
using System.Threading;

namespace AutomaAt
{
    /// <summary>
    /// Excelの操作。COMという窓口に、名前で頼む（Excelの版ごとの参照ファイルが要らない）。
    /// 自分で起動したExcelだけを閉じ、もとから開いていたブックは閉じない。
    /// </summary>
    public sealed partial class Host
    {
        /// <summary>Excel本体を1つ起動する。試験では模型に差し替える</summary>
        internal static Func<object> StartExcel = delegate { Type t = ExcelType(); return t == null ? null : Activator.CreateInstance(t); };
        static Type ExcelType() { return Environment.OSVersion.Platform == PlatformID.Win32NT ? System.Type.GetTypeFromProgID("Excel.Application") : null; }
        internal static bool HasExcel { get { return ExcelType() != null; } }

        internal sealed class App_ { public object App; public Process Id; public bool Shown; }
        readonly List<App_> apps = new List<App_>(); readonly List<ExcelBook> books = new List<ExcelBook>();
        bool closing; // 後始末の途中。停止キーが押されていても、最後まで閉じる

        public ExcelBook OpenExcel(string path, bool show, bool readOnly, string password, bool macro, bool create)
        {
            Check(); string f = Full(path, false);
            foreach (ExcelBook b in books) if (b.Alive && string.Equals(b.File, f, StringComparison.OrdinalIgnoreCase)) return b;
            bool there = File.Exists(f); if (!there && !create) throw new ScriptError("ファイルがありません: " + f + "（新しく作るなら openExcel(\"…\", create=True) と書きます）");
            object open = there ? Running(f) : null; ExcelBook k;
            if (open != null) { log("[Excel] もとから開いているブックを使います: " + Path.GetFileName(f) + "（終わっても閉じません）"); k = new ExcelBook(this, null, open, f, false); }
            else
            {
                App_ a = null; foreach (App_ x in apps) if (x.Shown == show) a = x; if (a == null) a = Launch(show);
                object all = Xl(a.App, "Workbooks"), book;
                if (there)
                {
                    XlSet(a.App, "AutomationSecurity", macro ? 2 : 3); // 3=マクロを動かさない、2=Excelの設定に従う
                    // パスワードを渡しておくと、かかっていたときに入力の窓で固まらず、エラーになる
                    string pass = password.Length > 0 ? password : "-"; object no = System.Type.Missing;
                    try { book = Xl(all, "Open", f, 0, readOnly, no, pass, pass, true, no, no, no, false); }
                    catch (ScriptError e) { if (Regex.IsMatch(e.Message, "パスワード|password", RegexOptions.IgnoreCase)) throw new ScriptError(Path.GetFileName(f) + " はパスワードで保護されています。" + (password.Length > 0 ? "書いたパスワードでは開けませんでした。" : "openExcel(\"…\", password=ask(\"パスワード\", secret=True)) と書くと、実行のたびに聞けます。")); throw new ScriptError(Path.GetFileName(f) + " をExcelで開けません。（" + e.Message + "）"); }
                    if (book == null) throw new ScriptError(Path.GetFileName(f) + " をExcelで開けません。");
                }
                else book = Xl(all, "Add", -4167); // シート1枚の新しいブック
                k = new ExcelBook(this, a, book, f, !there);
                if (there && !readOnly && k.ReadOnly) log("[注意] " + Path.GetFileName(f) + " は読み取り専用で開きました。ほかの人か別のExcelが使っているため、保存できません。");
            }
            if (k.Owner != null) log("[Excel] " + Path.GetFileName(f) + (there ? " を開きました" : " を新しく作りました（保存するまでファイルはできません）") + (show ? "。" : "。画面には出していません（見るなら openExcel(\"…\", show=True)）。"));
            books.Add(k); return k;
        }
        App_ Launch(bool show)
        {
            object o; try { o = StartExcel(); } catch (COMException e) { throw new ScriptError("Excelを起動できません。（" + e.Message.Trim() + "）"); }
            if (o == null) throw new ScriptError("このPCにはExcelが入っていないため、使えません。CSVなら readCsv( ) で読めます。");
            App_ a = new App_(); a.App = o; a.Shown = show; apps.Add(a);
            try { int id = Native.ProcessOf(new IntPtr(Convert.ToInt64(Xl(o, "Hwnd")))); if (id > 0) a.Id = Process.GetProcessById(id); } catch (Exception e) { if (e is StopException) throw; }
            XlSet(o, "DisplayAlerts", false); XlSet(o, "AskToUpdateLinks", false); if (show) XlSet(o, "Visible", true); return a;
        }

        // ---- 後始末 ----
        internal void Forget(ExcelBook b) { books.Remove(b); }
        /// <summary>シナリオが終わったら必ず呼ぶ。見せるために開いたものと、もとから開いていたものは残す</summary>
        internal void CloseExcel()
        {
            if (apps.Count == 0 && books.Count == 0) return; closing = true;
            foreach (ExcelBook b in books.ToArray())
            {
                if (b.Owner != null && !b.Owner.Shown && b.Dirty) log("[注意] " + Path.GetFileName(b.File) + " に書いた内容は保存されていません。残すときは book.save() を入れてください。");
                if (b.Owner != null && !b.Owner.Shown) try { b.Shut(); } catch (Exception) { }
            }
            books.Clear();
            foreach (App_ a in apps.ToArray())
            {
                if (a.Shown) { try { XlSet(a.App, "DisplayAlerts", true); XlSet(a.App, "UserControl", true); } catch (Exception) { } }
                else try { Xl(a.App, "Quit"); } catch (Exception) { }
                try { if (Marshal.IsComObject(a.App)) Marshal.FinalReleaseComObject(a.App); } catch (Exception) { } a.App = null;
            }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); GC.WaitForPendingFinalizers();
            foreach (App_ a in apps.ToArray()) if (!a.Shown && a.Id != null) try { if (!a.Id.WaitForExit(5000)) a.Id.Kill(); } catch (Exception) { }
            apps.Clear(); closing = false;
        }
        /// <summary>シナリオを切り離すとき、返事を待たずに、自分で起動した見えないExcelを終わらせる</summary>
        internal void KillExcel() { foreach (App_ a in apps.ToArray()) if (!a.Shown && a.Id != null) try { a.Id.Kill(); } catch (Exception) { } }
        internal bool ExcelLeft(int id) { try { using (Process p = Process.GetProcessById(id)) return !p.HasExited; } catch (ArgumentException) { return false; } }
        internal static int LastExcel; // 自己診断用。最後に起動したExcelの番号

        // ---- もとから開いているブックを探す ----
        [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int r, out IRunningObjectTable t);
        [DllImport("ole32.dll")] static extern int CreateBindCtx(int r, out IBindCtx c);
        object Running(string file)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            IRunningObjectTable t; IBindCtx c; if (GetRunningObjectTable(0, out t) != 0 || CreateBindCtx(0, out c) != 0) return null;
            IEnumMoniker e; t.EnumRunning(out e); IMoniker[] m = new IMoniker[1];
            while (e.Next(1, m, IntPtr.Zero) == 0)
            {
                try
                {
                    string n; m[0].GetDisplayName(c, null, out n); if (!string.Equals(n, file, StringComparison.OrdinalIgnoreCase)) continue;
                    object o; if (t.GetObject(m[0], out o) != 0 || o == null) continue;
                    if (Convert.ToString(Xl(Xl(o, "Application"), "Name")).IndexOf("Excel", StringComparison.OrdinalIgnoreCase) >= 0) return o;
                }
                catch (COMException) { } catch (UnauthorizedAccessException) { } catch (ScriptError) { }
            }
            return null;
        }

        // ---- 窓口への頼みごと ----
        static readonly CultureInfo En = new CultureInfo("en-US"); // Excelとの受け渡しは、PCの言語によらず英語の形で行う
        internal object Xl(object o, string name, params object[] a) { return Xl_(o, name, BindingFlags.GetProperty | BindingFlags.InvokeMethod, a); }
        internal void XlSet(object o, string name, object v) { Xl_(o, name, BindingFlags.SetProperty, new object[] { v }); }
        object Xl_(object o, string name, BindingFlags f, object[] a)
        {
            Stopwatch w = null; bool told = false;
            while (true)
            {
                if (!closing) Check(); Exception x;
                try { return o.GetType().InvokeMember(name, f, null, o, a, En); }
                catch (TargetInvocationException e) { x = e.InnerException ?? e; } catch (COMException e) { x = e; } catch (InvalidComObjectException e) { x = e; } catch (MissingMethodException e) { x = e; }
                if (x is StopException || x is ScriptError) throw x;
                COMException c = x as COMException; uint code = c == null ? 0 : unchecked((uint)c.ErrorCode);
                if (code == 0x80010001 || code == 0x8001010A || code == 0x800AC472) // 忙しい、または人がセルに入力中
                {
                    if (w == null) w = Stopwatch.StartNew(); if (w.ElapsedMilliseconds > (closing ? 3000 : 30000)) throw new ScriptError("Excelが30秒以上返事をしません。セルに入力中か、確認の窓が開いていないか見てください。");
                    if (!told && !closing && w.ElapsedMilliseconds > 2000) { told = true; log("[Excel] Excelが手を離せないようです。入力中のセルや確認の窓があれば、閉じてください。"); }
                    if (closing) Thread.Sleep(100); else Sleep(0.1); continue;
                }
                if (code == 0x80010108 || code == 0x800706BA || code == 0x800706BE || code == 0x80010007 || x is InvalidComObjectException) throw new ScriptError("Excelが途中で閉じられました。");
                throw new ScriptError(x.Message.Trim().Length == 0 ? "Excelがエラーを返しました（" + code.ToString("x8") + "）" : x.Message.Trim());
            }
        }
    }

    /// <summary>表の一部。中の値は、そのままシナリオで使える形にしてある</summary>
    public sealed class ExcelBlock { public object[][] Rows; public bool HasDate; }

    /// <summary>開いているブック1冊。シナリオからは at.py の Book を通して使う</summary>
    public sealed class ExcelBook
    {
        readonly Host h; object book; bool fresh;
        internal readonly Host.App_ Owner; public string File; bool dirty, touched; // touched: 本体に直接触った。変わったかどうかはExcelに聞く
        internal bool Dirty { get { if (dirty || !touched) return dirty; try { return !Convert.ToBoolean(h.Xl(Book, "Saved")); } catch (ScriptError) { return false; } } }
        internal ExcelBook(Host host, Host.App_ a, object b, string file, bool isNew) { h = host; Owner = a; book = b; File = file; fresh = isNew; dirty = isNew; if (a != null && a.Id != null) Host.LastExcel = a.Id.Id; }
        internal bool Alive { get { return book != null; } }
        object Book { get { if (book == null) throw new ScriptError(Path.GetFileName(File) + " はもう閉じています。もう一度 openExcel( ) で開いてください。"); return book; } }
        /// <summary>Excel本体と、ブックそのもの。ここにない機能を使いたいとき用</summary>
        public object App { get { touched = true; return h.Xl(Book, "Application"); } }
        public object Raw { get { touched = true; return Book; } }
        internal bool ReadOnly { get { return Convert.ToBoolean(h.Xl(Book, "ReadOnly")); } }

        // ---- シートと場所 ----
        public string[] Sheets()
        {
            object s = h.Xl(Book, "Worksheets"); int n = Convert.ToInt32(h.Xl(s, "Count")); string[] r = new string[n]; for (int i = 0; i < n; i++) r[i] = Convert.ToString(h.Xl(h.Xl(s, "Item", i + 1), "Name")); return r;
        }
        /// <summary>空なら先頭のシート</summary>
        object Sheet(string name)
        {
            object s = h.Xl(Book, "Worksheets"); if (name.Length == 0) return h.Xl(s, "Item", 1);
            int n = Convert.ToInt32(h.Xl(s, "Count")); for (int i = 1; i <= n; i++) { object x = h.Xl(s, "Item", i); if (string.Equals(Convert.ToString(h.Xl(x, "Name")), name, StringComparison.OrdinalIgnoreCase)) return x; }
            throw new ScriptError(Path.GetFileName(File) + " に「" + name + "」というシートがありません。今あるシート: " + string.Join("、", Sheets()));
        }
        object At(string sheet, string addr)
        {
            object s = Sheet(sheet); try { return h.Xl(s, "Range", addr); } catch (ScriptError) { throw new ScriptError("「" + addr + "」という場所がありません。B3 や B3:D5 のように書いてください。"); }
        }
        object Cell(object sheet, int r, int c) { return h.Xl(h.Xl(sheet, "Cells"), "Item", r, c); }
        /// <summary>使っている範囲の、上・左・下・右</summary>
        public int[] Area(string sheet)
        {
            object u = h.Xl(Sheet(sheet), "UsedRange"); int r = Convert.ToInt32(h.Xl(u, "Row")), c = Convert.ToInt32(h.Xl(u, "Column"));
            return new int[] { r, c, r + Convert.ToInt32(h.Xl(h.Xl(u, "Rows"), "Count")) - 1, c + Convert.ToInt32(h.Xl(h.Xl(u, "Columns"), "Count")) - 1 };
        }

        // ---- 読む ----
        public ExcelBlock Block(string sheet, int r1, int c1, int r2, int c2) { object s = Sheet(sheet); return Read(h.Xl(s, "Range", Cell(s, r1, c1), Cell(s, r2, c2))); }
        public ExcelBlock ReadAt(string sheet, string addr) { return Read(At(sheet, addr)); }
        public string TextAt(string sheet, string addr) { return Convert.ToString(h.Xl(h.Xl(h.Xl(At(sheet, addr), "Cells"), "Item", 1, 1), "Text")); }
        public string TextOf(string sheet, int r, int c) { return Convert.ToString(h.Xl(Cell(Sheet(sheet), r, c), "Text")); }
        ExcelBlock Read(object range)
        {
            ExcelBlock b = new ExcelBlock(); object v = h.Xl(range, "Value"); Array a = v as Array;
            if (a == null) { b.Rows = new object[][] { new object[] { Out(v, b) } }; return b; }
            int r0 = a.GetLowerBound(0), c0 = a.GetLowerBound(1), rn = a.GetLength(0), cn = a.GetLength(1); b.Rows = new object[rn][];
            for (int r = 0; r < rn; r++) { object[] x = new object[cn]; for (int c = 0; c < cn; c++) x[c] = Out(a.GetValue(r0 + r, c0 + c), b); b.Rows[r] = x; } return b;
        }
        static readonly Dictionary<int, string> Errors = new Dictionary<int, string> { { 2000, "#NULL!" }, { 2007, "#DIV/0!" }, { 2015, "#VALUE!" }, { 2023, "#REF!" }, { 2029, "#NAME?" }, { 2036, "#NUM!" }, { 2042, "#N/A" } };
        static object Out(object v, ExcelBlock b)
        {
            if (v == null || v is DBNull) return ""; if (v is decimal) v = (double)(decimal)v;
            if (v is double) { double d = (double)v; if (d != Math.Floor(d) || Math.Abs(d) >= 1e15) return v; return Math.Abs(d) <= int.MaxValue ? (object)(int)d : new BigInteger(d); }
            if (v is int) { string e; return Errors.TryGetValue((int)v & 0xFFFF, out e) ? e : "#ERROR"; } // 数はいつもdoubleで来る。intはエラーの印
            if (v is DateTime) b.HasDate = true; return v;
        }

        // ---- 書く ----
        public void WriteAt(string sheet, string addr, object v) { Put(At(sheet, addr), v); }
        public void Write(string sheet, int r, int c, object v) { Put(Cell(Sheet(sheet), r, c), v); }
        public void FormulaAt(string sheet, string addr, string f) { h.XlSet(At(sheet, addr), "Formula", f); dirty = true; }
        public void WriteRow(string sheet, int r, int[] cols, object[] vals) { object s = Sheet(sheet); for (int i = 0; i < cols.Length; i++) Put(Cell(s, r, cols[i]), vals[i]); }
        void Put(object cell, object v)
        {
            string s = v as string;
            if (s != null) { v = In(s); if (v is string && Tricky(s)) { if (Convert.ToString(h.Xl(cell, "NumberFormat")) != "@") v = "'" + s; } else if (!(v is string) && Convert.ToString(h.Xl(cell, "NumberFormat")) == "@") v = s; }
            else if (v is BigInteger) { double d = (double)(BigInteger)v; v = Math.Abs(d) < 1e15 ? (object)d : "'" + v; } else if (v is int) v = (double)(int)v; else if (v is long) v = (double)(long)v;
            h.XlSet(cell, "Value", v); dirty = true;
        }
        /// <summary>
        /// 文字は、数や日付として紛れのない形だけを変える。Excelに任せると 001 が 1 に、1-2 が日付に、=… が式に化ける
        /// </summary>
        internal static object In(string s)
        {
            string t = s.Trim(); double d; DateTime w;
            if (t.Length <= 16 && Regex.IsMatch(t, @"^-?(0|[1-9][0-9]*|[1-9][0-9]{0,2}(,[0-9]{3})+)(\.[0-9]+)?$") && double.TryParse(t.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && Regex.Replace(t, "[^0-9]", "").Length <= 15) return d;
            if (Regex.IsMatch(t, @"^(19|20)[0-9]{2}([/-])[0-9]{1,2}\2[0-9]{1,2}( [0-9]{1,2}:[0-9]{2}(:[0-9]{2})?)?$") && DateTime.TryParse(t.Replace('-', '/'), CultureInfo.InvariantCulture, DateTimeStyles.None, out w)) return w;
            return s;
        }
        /// <summary>そのまま渡すと、Excelが別のものに読み替えるかもしれない文字か</summary>
        internal static bool Tricky(string s) { return s.Length > 0 && (!char.IsLetter(s[0]) || Regex.IsMatch(s, @"\d") || Regex.IsMatch(s, "^(true|false)$", RegexOptions.IgnoreCase)); }

        // ---- 保存と終わり ----
        public void Save(string path, bool overwrite)
        {
            string to = path.Length == 0 ? File : h.ExcelPath(path); bool same = string.Equals(to, File, StringComparison.OrdinalIgnoreCase), move = fresh || !same;
            if (!move && ReadOnly) throw new ScriptError(Path.GetFileName(File) + " は読み取り専用で開いているため、保存できません。ほかで開いていたら閉じるか、book.save(\"別の名前.xlsx\") にしてください。");
            if (!same && System.IO.File.Exists(to) && !overwrite) throw new ScriptError(Path.GetFileName(to) + " はもうあります。上書きしてよければ book.save(\"…\", overwrite=True) と書いてください。");
            try
            {
                if (!move) h.Xl(Book, "Save");
                else { string x = Path.GetExtension(to).ToLowerInvariant(); int f = x == ".xlsx" ? 51 : x == ".xlsm" ? 52 : x == ".xlsb" ? 50 : x == ".xls" ? 56 : x == ".csv" ? 6 : 0; if (f == 0) throw new ScriptError("保存する名前は .xlsx .xlsm .xls .csv のどれかで終わるようにしてください: " + Path.GetFileName(to)); object app = h.Xl(Book, "Application"), ask = h.Xl(app, "DisplayAlerts"); h.XlSet(app, "DisplayAlerts", false); try { h.Xl(Book, "SaveAs", to, f); } finally { h.XlSet(app, "DisplayAlerts", ask); } File = to; fresh = false; }
            }
            catch (ScriptError e) { throw e.Message.StartsWith("保存する名前") ? e : new ScriptError(Path.GetFileName(to) + " に保存できません。（" + e.Message + "）"); }
            dirty = false; h.Log("[Excel] " + Path.GetFileName(File) + " を保存しました。");
        }
        public object RunMacro(string name, object[] args)
        {
            object[] a = new object[args.Length + 1]; a[0] = "'" + Convert.ToString(h.Xl(Book, "Name")).Replace("'", "''") + "'!" + name; Array.Copy(args, 0, a, 1, args.Length); touched = true;
            try { return Out(h.Xl(h.Xl(Book, "Application"), "Run", a), new ExcelBlock()); }
            catch (ScriptError e) { throw new ScriptError("マクロ「" + name + "」を動かせません。名前と、openExcel(\"…\", macro=True) で開いているかを確かめてください。（" + e.Message + "）"); }
        }
        internal void Shut() { object b = book; book = null; if (b != null) h.Xl(b, "Close", false); }
        /// <summary>もとから開いていたブックは、閉じずに手を離すだけ</summary>
        public void Close()
        {
            if (book == null) return; if (Owner == null) { book = null; h.Forget(this); return; }
            if (Dirty) h.Log("[注意] " + Path.GetFileName(File) + " を保存せずに閉じます。残すときは、先に book.save() を入れてください。"); Shut(); h.Forget(this);
        }
    }
}
