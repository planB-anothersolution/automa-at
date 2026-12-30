using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
                    Rectangle br = b.RectangleToScreen(b.ClientRectangle); Rectangle cut = Rectangle.Inflate(br, -4, -4);
                    Pixels tpl; using (Bitmap x = Host.Shot(cut)) tpl = Pixels.From(x, 0, 0);
                    Rectangle vs = SystemInformation.VirtualScreen;
                    Pixels scr; using (Bitmap x = Host.Shot(vs)) scr = Pixels.From(x, vs.X, vs.Y);
                    report("画面の読み取り", true, vs.Width + "x" + vs.Height);
                    Stopwatch sw = Stopwatch.StartNew(); List<Hit> h = Matcher.Find(scr, tpl, 0.9); sw.Stop();
                    bool found = h.Count > 0 && Math.Abs(h[0].X - cut.X) <= 1 && Math.Abs(h[0].Y - cut.Y) <= 1;
                    report("画像検索", found, h.Count == 0 ? "見つからない" : string.Format("一致 {0:0.000} / {1}件 / {2}ミリ秒", h[0].Score, h.Count, sw.ElapsedMilliseconds));
                    if (found)
                    {
                        Host host = new Host(".", log);
                        host.Click(h[0].X + h[0].W / 2, h[0].Y + h[0].H / 2, "left", 1, ""); Pump(400);
                        report("クリック", clicks == 1, "届いた回数 " + clicks);
                        t.Focus(); Pump(100); host.Type("Abc-123 日本語", ""); Pump(400);
                        report("文字入力", t.Text == "Abc-123 日本語", "「" + t.Text + "」");
                        host.Type("a", "\ue021"); Pump(200); host.Paste("貼り付けOK"); Pump(400);
                        report("Ctrl+Aと貼り付け", t.Text == "貼り付けOK", "「" + t.Text + "」");
                    }
                }
                catch (ScriptError e) { report("操作", false, e.Message); }
            }
            try { Native.Move(back.X, back.Y); } catch (ScriptError) { }
            using (Native.StopKey k = new Native.StopKey(delegate { })) report("停止キー Shift+Alt+C", k.Registered, k.Registered ? "" : "他のアプリが使用中");
            log(all ? "すべてOKです。" : "NGの行があります。このログを残しておいてください。");
            return all;
        }
        static void Pump(int ms) { Stopwatch w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(10); } }
    }
}
