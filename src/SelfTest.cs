using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>このPCで「撮る・探す・押す・打つ」ができるかを、自前の窓だけを相手に確かめる</summary>
    internal static class SelfTest
    {
        public static bool Run(Action<string> log)
        {
            bool all = true;
            Action<string, bool, string> report = delegate(string n, bool ok, string d) { all &= ok; log((ok ? "OK  " : "NG  ") + n + (d.Length > 0 ? "： " + d : "")); };
            log("--- 自己診断 " + App.Version + " ---");
            log("OS " + Environment.OSVersion.Version + " / .NET " + Environment.Version + " / " + (Environment.Is64BitProcess ? "64bit" : "32bit"));
            foreach (Screen s in Screen.AllScreens) log("モニター " + s.Bounds.Width + "x" + s.Bounds.Height + " 位置(" + s.Bounds.X + "," + s.Bounds.Y + ")" + (s.Primary ? " 主" : ""));
            Point back = Cursor.Position;
            using (Form f = new Form())
            {
                f.AutoScaleMode = AutoScaleMode.None; f.FormBorderStyle = FormBorderStyle.FixedSingle; f.Text = "オートマ 自己診断"; f.TopMost = true;
                f.StartPosition = FormStartPosition.CenterScreen; f.ClientSize = new Size(420, 170); f.BackColor = Color.White;
                Button b = new Button(); b.SetBounds(30, 30, 200, 50); b.Text = "見つけて押す"; b.FlatStyle = FlatStyle.Flat; b.BackColor = Color.RoyalBlue; b.ForeColor = Color.White;
                TextBox t = new TextBox(); t.SetBounds(30, 110, 340, 30);
                f.Controls.Add(b); f.Controls.Add(t);
                int clicks = 0; b.Click += delegate { clicks++; };
                f.Show(); f.Activate(); Pump(500);
                try
                {
                    string who; if (!Front(f, b, out who)) throw new ScriptError(who);
                    Rectangle br = b.RectangleToScreen(b.ClientRectangle); Rectangle cut = Rectangle.Inflate(br, -4, -4);
                    Pixels tpl; using (Bitmap x = Host.Shot(cut)) tpl = Pixels.From(x, 0, 0);
                    if (!Blue(tpl)) throw new ScriptError("診断用の青いボタンが画面に写っていません。" + Where(f));
                    Rectangle vs = SystemInformation.VirtualScreen;
                    Pixels scr; using (Bitmap x = Host.Shot(vs)) scr = Pixels.From(x, vs.X, vs.Y);
                    report("画面の読み取り", true, vs.Width + "x" + vs.Height);
                    Stopwatch sw = Stopwatch.StartNew(); List<Hit> h = Matcher.Find(scr, tpl, 0.9); sw.Stop();
                    bool found = h.Count > 0 && Math.Abs(h[0].X - cut.X) <= 1 && Math.Abs(h[0].Y - cut.Y) <= 1;
                    report("画像検索", found, h.Count == 0 ? "見つからない" : string.Format("一致 {0:0.000} / {1}件 / {2}ミリ秒", h[0].Score, h.Count, sw.ElapsedMilliseconds));
                    if (found)
                    {
                        Host host = new Host(".", log); host.OnlyMine = true; // この窓以外には、決して入力もクリックもしない
                        // クリックが届かないとき原因が分かるように、送った入力がどう見えたかを控えておく
                        List<string> seen = new List<string>(); string front = Native.Front(); Point aim = new Point(h[0].X + h[0].W / 2, h[0].Y + h[0].H / 2);
                        MouseEventHandler got = delegate(object o, MouseEventArgs e) { lock (seen) seen.Add("窓に届いた " + ((Control)o).GetType().Name + " " + e.Button + " " + e.X + "," + e.Y); };
                        f.MouseDown += got; b.MouseDown += got; b.MouseUp += got; t.MouseDown += got;
                        using (new Native.MouseHook(delegate(int m, int x, int y, int d) { lock (seen) seen.Add("入力 " + (m == 0x201 ? "左押す" : m == 0x202 ? "左離す" : m == 0x204 ? "右押す" : m == 0x205 ? "右離す" : m.ToString("x")) + " " + x + "," + y); })) { Aside(delegate { host.Click(aim.X, aim.Y, "left", 1, ""); }); Pump(500); }
                        report("クリック", clicks == 1, "届いた回数 " + clicks);
                        if (clicks != 1) lock (seen)
                            {
                                log("    狙った場所 " + aim.X + "," + aim.Y + " / 今のマウス " + Cursor.Position.X + "," + Cursor.Position.Y + " / そこにある窓 " + Native.WhoIsAt(aim));
                                log("    手前の窓 前:" + front + " 後:" + Native.Front() + " / 左右入替 " + Native.Swapped + " / リモート接続 " + Native.Remote + " " + Where(f));
                                log("    記録 " + (seen.Count == 0 ? "なし（送った入力がどこにも現れていません）" : string.Join(" → ", seen.ToArray())));
                            }
                        t.Focus(); Pump(100); host.Type("Abc-123 日本語", ""); Pump(400);
                        report("文字入力", t.Text == "Abc-123 日本語", "「" + t.Text + "」");
                        host.Type("a", "\ue021"); Pump(200); host.Paste("貼り付けOK"); Pump(400);
                        report("Ctrl+Aと貼り付け", t.Text == "貼り付けOK", "「" + t.Text + "」");
                        Script(f, tpl, delegate { return clicks; }, report);
                    }
                }
                catch (ScriptError e) { report("操作", false, e.Message); }
            }
            try { Native.Move(back.X, back.Y); } catch (ScriptError) { }
            using (Native.StopKey k = new Native.StopKey(delegate { })) report("停止キー Shift+Alt+C", k.Registered, k.Registered ? "" : "他のアプリが使用中");
            string label = "見つけて押す"; UiaItem ui = null;
            using (Form f = new Form())
            {
                f.AutoScaleMode = AutoScaleMode.None; f.TopMost = true; f.StartPosition = FormStartPosition.CenterScreen; f.ClientSize = new Size(300, 100); f.Text = "オートマ 自己診断"; Button b = new Button(); b.SetBounds(30, 25, 200, 50); b.Text = label; f.Controls.Add(b); f.Show(); Pump(300); string who; if (!Front(f, b, out who)) log("[注意] " + who);
                Rectangle r = b.RectangleToScreen(b.ClientRectangle); Thread t = new Thread(delegate() { ui = UiaItem.FromPoint(r.X + r.Width / 2, r.Y + r.Height / 2); }); t.IsBackground = true; t.Start();
                Stopwatch w = Stopwatch.StartNew(); while (t.IsAlive && w.ElapsedMilliseconds < 5000) Pump(20);
            }
            report("部品の名前の読み取り", ui != null && ui.Name == label, ui == null ? "答えなし（画像だけで動きます）" : ui.Type + "「" + ui.Name + "」");
            using (Native.MouseHook h = new Native.MouseHook(delegate { })) report("記録用のマウス読み取り", h.Installed, h.Installed ? "" : "セキュリティ設定で禁止されている可能性");
            if (!Cdp.HasProfile) log("--  専用Chrome： まだ用意していません（「専用Chrome」ボタンで用意できます）");
            else
            {
                try
                {
                    Cdp c = Cdp.Get(true); string url = "data:text/html;charset=utf-8,<title>automa</title><table><tr><th></th><th>A</th><th>B</th></tr><tr><th>x</th><td><button>go</button></td><td><button onclick=\"document.title='pushed'\">go</button></td></tr></table>";
                    c.Open(url, delegate { }); string n; Host h = new Host(".", log); JObj dom = new JObj().Set("url", "").Set("top", true).Set("find", new List<object> { new JObj().Set("by", "xpath").Set("value", "//tr[*[normalize-space(.)='x']]/*[position()=count(ancestor::table[1]//tr/*[normalize-space(.)='B']/preceding-sibling::*)+1]//button").Set("why", "") });
                    Cdp.Found f = c.Find(dom, out n); bool ok = false;
                    if (f != null) { Hit k = new Hit(0, 0, 0, 0, 1); k.By = "dom"; k.Dom = f; k.Clue = dom; h.DomClick(k, "left", 1, ""); Pump(200); ok = c.Title() == "pushed"; }
                    c.Blank(); report("専用Chromeの操作（XPathで表の交点を押す）", ok, ok ? "" : f == null ? n : "押しても反応がありません");
                }
                catch (Exception e) { report("専用Chromeの操作", false, e.Message); }
            }
            if (!Host.HasExcel) log("--  Excel： このPCには入っていません（Excel以外の機能は使えます）");
            else Excel(log, report);
            log(all ? "すべてOKです。" : "NGの行があります。このログを残しておいてください。");
            return all;
        }
        /// <summary>新しいブックを作り、化けやすい値を書いて、開き直して同じか確かめる。人が開いているExcelには触らない</summary>
        static void Excel(Action<string> log, Action<string, bool, string> report)
        {
            string dir = Path.Combine(Path.GetTempPath(), "オートマ診断 " + Guid.NewGuid().ToString("N").Substring(0, 8) + ".at"); Directory.CreateDirectory(dir);
            try
            {
                string py = Path.Combine(dir, "excel.py");
                File.WriteAllText(py, @"from at import *
import datetime
b = openExcel('診断.xlsx', create=True)
b.add(['番号', '名前', '数', '日付'], ['001', '=1+1', '1,200', datetime.date(2026, 12, 31)])
b.add({'番号': '1-2', '名前': '山田', '数': 3.5, '日付': '2027/01/02 09:05:00'})
b.formula('C4', '=SUM(C2:C3)')
b.save(); b.close()
b = openExcel('診断.xlsx')
for r in b.rows():
    print('行 ' + '|'.join(str(r[k]) for k in ('番号', '名前', '数', '日付')))
    if r['名前'] == '山田': b.set(r, '名前', '済')
print('行 ' + str(b.get('B3')))
b.save()
try:
    print('版 %s' % b.app.Version)
except Exception as e:
    print('直 %s' % e)
b.close()
", new UTF8Encoding(false));
                List<string> lines = new List<string>(); RunResult r = null; Host.LastExcel = 0;
                Thread t = new Thread(delegate() { try { r = new Runner(py, delegate(string s) { lock (lines) lines.Add(s); }).Run(); } catch (Exception e) { lock (lines) lines.Add(e.ToString()); } });
                t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start(); Stopwatch w = Stopwatch.StartNew(); while (t.IsAlive && w.ElapsedMilliseconds < 90000) Pump(30);
                List<string> got = lines.FindAll(delegate(string s) { return s.StartsWith("行 "); }); string ver = lines.Find(delegate(string s) { return s.StartsWith("版 "); });
                bool ok = r != null && r.Outcome == Outcome.Ok && string.Join("/", got.ToArray()) == "行 001|=1+1|1200|2026/12/31/行 1-2|山田|3.5|2027/01/02 09:05:00/行 ||1203.5|/行 済";
                report("Excelの読み書き", ok, ok ? (w.ElapsedMilliseconds / 1000.0).ToString("0.0") + "秒" : t.IsAlive ? "90秒たっても終わりません" : "\r\n" + string.Join("\r\n", lines.ToArray()));
                bool left = Host.LastExcel != 0 && new Host(".", log).ExcelLeft(Host.LastExcel); report("Excelの後始末", !left, left ? "見えないExcelが残っています（タスクマネージャーで終了できます）" : "");
                log(ver != null ? "--  Excel本体への直接操作（book.app）： 使えます（Excel " + ver.Substring(2) + "）" : "--  Excel本体への直接操作（book.app）： 使えません。ほかのExcel機能には影響しません");
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        /// <summary>小さなスクリプトを1本、本番と同じ道すじで動かす</summary>
        static void Script(Form f, Pixels tpl, Func<int> clicks, Action<string, bool, string> report)
        {
            string dir = Path.Combine(Path.GetTempPath(), "オートマ診断 " + Guid.NewGuid().ToString("N").Substring(0, 8) + ".at"); Directory.CreateDirectory(dir);
            try
            {
                using (Bitmap b = Recorder.ToBitmap(tpl)) b.Save(Path.Combine(dir, "ボタン.png"), System.Drawing.Imaging.ImageFormat.Png);
                // 画面に無い画像。部品名での発見を試すため
                Pixels no = Cropper.Cut(tpl, new Rectangle(0, 0, tpl.W, tpl.H)); for (int i = 0; i < no.D.Length; i++) no.D[i] = (byte)(i * 7919 % 251); using (Bitmap b = Recorder.ToBitmap(no)) b.Save(Path.Combine(dir, "無い.png"), System.Drawing.Imaging.ImageFormat.Png);
                string py = Path.Combine(dir, "check.py");
                File.WriteAllText(py, "from at import *\nimport json\nm = wait(Pattern(\"ボタン.png\").similar(0.9), 3)\nclick(m)\ntry:\n    find(Pattern(\"ボタン.png\").similar(1.0).targetOffset(1, 1))\nexcept FindFailed:\n    pass\nprint(f\"{json.dumps([1])} script ok\")\n", new UTF8Encoding(false));
                int before = clicks(); List<string> lines = new List<string>(); RunResult r = null;
                Thread t = new Thread(delegate() { try { Runner q = new Runner(py, lines.Add); q.OnlyMine = true; r = q.Run(); } catch (Exception e) { lines.Add(e.ToString()); } });
                t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start();
                Stopwatch w = Stopwatch.StartNew(); while (t.IsAlive && w.ElapsedMilliseconds < 30000) Pump(30);
                Pump(300);
                bool ok = r != null && r.Outcome == Outcome.Ok && lines.Contains("[1] script ok") && clicks() == before + 1;
                string name = Path.Combine(dir, "name.py"); File.WriteAllText(name, "from at import *\nclick(wait(Pattern(\"無い.png\").similar(0.9).ui(\"見つけて押す\", \"Button\"), 4))\nprint(\"name ok\")\n", new UTF8Encoding(false));
                int mid = clicks(); List<string> lines2 = new List<string>();
                Thread t2 = new Thread(delegate() { try { Runner q = new Runner(name, lines2.Add); q.OnlyMine = true; q.Run(); } catch (Exception e) { lines2.Add(e.ToString()); } });
                t2.SetApartmentState(ApartmentState.STA); t2.IsBackground = true; t2.Start(); w = Stopwatch.StartNew(); while (t2.IsAlive && w.ElapsedMilliseconds < 30000) Pump(30);
                Pump(300); bool ok2 = lines2.Contains("name ok") && clicks() == mid + 1; int made = mid - before;
                report("スクリプトの実行", ok, ok ? "" : "押した回数 " + made + "\r\n" + string.Join("\r\n", lines.ToArray()));
                report("部品の名前で探して押す", ok2, ok2 ? "" : "押した回数 " + (clicks() - mid) + "\r\n" + string.Join("\r\n", lines2.ToArray()));
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }
        /// <summary>診断の窓が本当に見えるまで前へ出す。だめなら、何に隠されているかを返す</summary>
        static bool Front(Form f, Control c, out string why)
        {
            Rectangle r = c.RectangleToScreen(c.ClientRectangle); Point p = new Point(r.X + r.Width / 2, r.Y + r.Height / 2); int me = Process.GetCurrentProcess().Id; why = "";
            for (int i = 0; i < 8; i++) { if (Native.ProcessAt(p) == me) return true; Native.KeepOnTop(f.Handle); f.Activate(); Pump(250); }
            why = "診断の窓が別の窓に隠れたままなので、クリックせずに止めました。手前にあるもの：" + Native.WhoIsAt(p) + "。" + Where(f); return false;
        }
        static string Where(Form f) { using (Graphics g = f.CreateGraphics()) return "（窓の位置 " + f.Left + "," + f.Top + " " + f.Width + "x" + f.Height + " / 状態 " + f.WindowState + " / DPI " + g.DpiX + " / 主画面 " + Screen.PrimaryScreen.Bounds.Width + "x" + Screen.PrimaryScreen.Bounds.Height + "）"; }
        static bool Blue(Pixels p) { int i = (p.W * 3 + 3) * 3; return Math.Abs(p.D[i] - 225) < 40 && Math.Abs(p.D[i + 1] - 105) < 40 && Math.Abs(p.D[i + 2] - 65) < 40; }
        /// <summary>実際のスクリプトと同じく、画面とは別の流れで操作する</summary>
        static void Aside(Action act)
        {
            ScriptError err = null; Thread t = new Thread(delegate() { try { act(); } catch (ScriptError e) { err = e; } });
            t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start(); while (t.IsAlive) Pump(20);
            if (err != null) throw err;
        }
        static void Pump(int ms) { Stopwatch w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(10); } }
    }
}
