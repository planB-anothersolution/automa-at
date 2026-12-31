using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AutomaAt
{
    /// <summary>
    /// 見た目の決まりごと。色・文字・大きさ・アイコンをここにまとめる。
    /// 大きさは必ず S() を通す。文字と部品を同じ倍率で拡大するので、拡大表示でも文字が切れない。
    /// </summary>
    internal static class Ui
    {
        static Color C(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }
        // Googleの4色。文字や塗りには、読みやすいよう同じ系統の少し濃い色を使う
        public static readonly Color Blue4 = C(0x4285F4), Red4 = C(0xEA4335), Yellow4 = C(0xFBBC05), Green4 = C(0x34A853);
        public static readonly Color Blue = C(0x1A73E8), Red = C(0xD93025), Amber = C(0xB06000), Green = C(0x188038);
        public static readonly Color Ink = C(0x202124), Sub = C(0x5F6368), Faint = C(0x80868B), Line = C(0xDADCE0), Back = C(0xF0F4F9), Soft = C(0xF1F3F4), Tint = C(0xE8F0FE);

        public static readonly float K = Scale();
        public static int S(double n) { return (int)Math.Round(n * K); }
        public static readonly Font Body = Pick(13.5f, FontStyle.Regular), Bold = Pick(13.5f, FontStyle.Bold), Small = Pick(12f, FontStyle.Regular), Title = Pick(17f, FontStyle.Bold);

        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(PT p, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        static float Scale()
        {
            string s = Environment.GetEnvironmentVariable("AUTOMA_UI_SCALE"); float f; // 確認用
            if (s != null && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f) && f >= 0.5f && f <= 4f) return f;
            try { uint x, y; if (GetDpiForMonitor(MonitorFromPoint(new PT(), 1), 0, out x, out y) == 0 && x >= 72) return x / 96f; }
            catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f);
        }
        static Font Pick(float px, FontStyle st)
        {
            foreach (string n in new string[] { "Yu Gothic UI", "Meiryo UI" }) { Font f = new Font(n, px * K, st, GraphicsUnit.Pixel); if (f.Name == n) return f; f.Dispose(); }
            return new Font(SystemFonts.MessageBoxFont.FontFamily, px * K, st, GraphicsUnit.Pixel);
        }
        public static Font Mono(float px)
        {
            foreach (string n in new string[] { "BIZ UDゴシック", "BIZ UDGothic", "MS Gothic" })
            {
                Font f = new Font(n, px * K, GraphicsUnit.Pixel); if (f.Name != n && n != "MS Gothic") { f.Dispose(); continue; }
                // 半角がちょうど全角の半分になる大きさを、近いところから探す（字間が空いて見えないように）
                for (int i = 0; i <= 12; i++) { Font t = new Font(n, (float)Math.Round(px * K) + (i % 2 == 0 ? i : -i - 1) / 4f, GraphicsUnit.Pixel); double h = Step(t, "M"), w = Step(t, "あ"); if (h == Math.Floor(h) && w == h * 2) { f.Dispose(); return t; } t.Dispose(); }
                return f;
            }
            return new Font(FontFamily.GenericMonospace, px * K, GraphicsUnit.Pixel);
        }
        /// <summary>1文字ぶんの送り幅。前後の余白に左右されないよう、20文字と10文字の差から出す</summary>
        public static double Step(Font f, string c)
        {
            Size z = new Size(int.MaxValue, int.MaxValue); TextFormatFlags t = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine; string a = "", b; for (int i = 0; i < 10; i++) a += c; b = a + a;
            return (TextRenderer.MeasureText(b, f, z, t).Width - TextRenderer.MeasureText(a, f, z, t).Width) / 10.0;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageW(IntPtr h, uint m, IntPtr w, string l);
        /// <summary>空のときに出す薄い案内</summary>
        public static void Cue(TextBox t, string s) { t.HandleCreated += delegate { try { SendMessageW(t.Handle, 0x1501, new IntPtr(1), s); } catch (EntryPointNotFoundException) { } }; }
        public static void Attr(IntPtr h, int attr, int v) { try { DwmSetWindowAttribute(h, attr, ref v, 4); } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { } }
        /// <summary>題名の帯を画面の色に合わせる（Windows 11のみ。10では何も起きない）</summary>
        public static void Caption(Form f, Color c) { Attr(f.Handle, 35, ColorTranslator.ToWin32(c)); }

        static Icon app;
        /// <summary>窓とタスクバーに出すアイコン（exeと同じ絵）</summary>
        public static Icon AppIcon { get { if (app == null) using (System.IO.Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) if (s != null) try { app = new Icon(s); } catch (ArgumentException) { } return app; } }

        // ---- 描画 ----
        public const TextFormatFlags Mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        public const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        public const TextFormatFlags Wrap = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        public static int Wide(string s, Font f) { return TextRenderer.MeasureText(s, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + S(2); }
        public static int Tall(string s, Font f, int w) { return TextRenderer.MeasureText(s, f, new Size(w, int.MaxValue), Wrap).Height + S(2); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height)); if (d < 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }
        public static void Box(Graphics g, RectangleF r, float rad, Color fill, Color line, float w)
        {
            SmoothingMode m = g.SmoothingMode; PixelOffsetMode po = g.PixelOffsetMode; g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half; float in_ = w / 2; r = new RectangleF(r.X + in_, r.Y + in_, r.Width - w, r.Height - w);
            using (GraphicsPath p = Round(r, rad))
            {
                if (fill.A > 0) using (Brush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (w > 0 && line.A > 0) using (Pen q = new Pen(line, w)) g.DrawPath(q, p);
            }
            g.SmoothingMode = m; g.PixelOffsetMode = po;
        }
        public static void Dot(Graphics g, float cx, float cy, float r, Color c) { SmoothingMode m = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; using (Brush b = new SolidBrush(c)) g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2); g.SmoothingMode = m; }
        public static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

        // ---- アイコン（24×24の線画。M=始点 L=線 C=曲線 Z=閉じる O=丸 D=塗った丸 !=塗る） ----
        static readonly Dictionary<string, string> Icons = new Dictionary<string, string>
        {
            { "new", "M13.5 3 L6 3 L6 21 L18 21 L18 7.5 Z;M13.5 3 L13.5 7.5 L18 7.5;M12 11 L12 17;M9 14 L15 14" },
            { "open", "M3 19 L3 5 L9.5 5 L11.5 7.5 L19 7.5 L19 10.5;M3 19 L6 10.5 L22 10.5 L19 19 Z" },
            { "save", "M4 4 L16.5 4 L20 7.5 L20 20 L4 20 Z;M8 4 L8 8.5 L15 8.5 L15 4;M7.5 20 L7.5 13 L16.5 13 L16.5 20" },
            { "undo", "M8.5 5 L4.5 9 L8.5 13;M4.5 9 L14.5 9 C18 9 20 11.3 20 14 C20 16.7 18 19 14.5 19 L9 19" },
            { "redo", "M15.5 5 L19.5 9 L15.5 13;M19.5 9 L9.5 9 C6 9 4 11.3 4 14 C4 16.7 6 19 9.5 19 L15 19" },
            { "capture", "M4 8 L4 4 L8 4;M16 4 L20 4 L20 8;M20 16 L20 20 L16 20;M8 20 L4 20 L4 16;O12 12 3.4" },
            { "record", "O12 12 8.5;D12 12 4.6" },
            { "play", "!M8 5 L19 12 L8 19 Z" },
            { "stop", "!M7 7 L17 7 L17 17 L7 17 Z" },
            { "image", "M3.5 5 L20.5 5 L20.5 19 L3.5 19 Z;D8.5 9.8 1.6;M3.5 16.5 L8.8 12.8 L12.5 15.5 L16 11.8 L20.5 15.5" },
            { "web", "O12 12 8.8;M3.2 12 L20.8 12;M12 3.2 C7.2 8 7.2 16 12 20.8;M12 3.2 C16.8 8 16.8 16 12 20.8" },
            { "pulse", "M2.5 12 L7 12 L10 5 L14 19 L17 12 L21.5 12" },
            { "trash", "M4 6.5 L20 6.5;M9 6.5 L9 3.5 L15 3.5 L15 6.5;M6 6.5 L7 20.5 L17 20.5 L18 6.5;M10 10.5 L10 16.5;M14 10.5 L14 16.5" },
            { "clean", "M4 7 L13 7;M4 12 L11 12;M4 17 L11 17;M14.5 14 L20.5 20;M20.5 14 L14.5 20" },
            { "copy", "M8.5 8.5 L20 8.5 L20 20 L8.5 20 Z;M15.5 8.5 L15.5 4 L4 4 L4 15.5 L8.5 15.5" },
            { "edit", "M4 20 L5 15.5 L16 4.5 L19.5 8 L8.5 19 Z;M13.5 7 L17 10.5" },
            { "target", "O12 12 6.5;M12 2.5 L12 8;M12 16 L12 21.5;M2.5 12 L8 12;M16 12 L21.5 12" },
            { "center", "O12 12 8;D12 12 2.2" },
            { "list", "M9 6.5 L20 6.5;M9 12 L20 12;M9 17.5 L20 17.5;D4.8 6.5 1.2;D4.8 12 1.2;D4.8 17.5 1.2" },
            { "click", "M6 3 L6 17 L9.6 13.6 L12 19.5 L14.6 18.4 L12.2 12.7 L17 12.5 Z" }, { "click2", "M4 6 L4 18 L7.2 15 L9.4 20 L11.8 19 L9.6 14.2 L14 14 Z;M12 3 L20.5 10.5" }, { "menu", "M4 4 L14 4 L14 15 L4 15 Z;M7 8 L11 8;M7 11.3 L11 11.3;M14 11 L20 17 L17 17.3 L18.4 20.5" },
            { "text", "M5 5 L19 5;M12 5 L12 19;M9 19 L15 19" }, { "key", "M3 6.5 L21 6.5 L21 17.5 L3 17.5 Z;M7 14 L17 14;D7 10 .8;D10.3 10 .8;D13.7 10 .8;D17 10 .8" }, { "drag", "O5.5 12 2.5;M8.5 12 L20 12;M15.5 7.5 L20 12 L15.5 16.5" }, { "wheel", "M8 9 C8 2 16 2 16 9 L16 15 C16 22 8 22 8 15 Z;M12 7 L12 11" }, { "hover", "O12 12 3;M12 3 L12 6;M12 18 L12 21;M3 12 L6 12;M18 12 L21 12" },
            { "clock", "O12 12 8.8;M12 7 L12 12 L15.5 14" }, { "eye", "M2.5 12 C6.5 4.5 17.5 4.5 21.5 12;M2.5 12 C6.5 19.5 17.5 19.5 21.5 12;O12 12 2.8" }, { "eyeoff", "M2.5 12 C6.5 4.5 17.5 4.5 21.5 12;M2.5 12 C6.5 19.5 17.5 19.5 21.5 12;M4.5 20 L19.5 4" },
            { "branch", "O6 5 2.2;O18 19 2.2;O6 19 2.2;M6 7.5 L6 16.5;M6 9 C6 14 18 10 18 16.5" }, { "loop", "M17 3 L20.5 6.5 L17 10;M20 6.5 L8 6.5 C2.5 6.5 2.5 14 6 15;M7 21 L3.5 17.5 L7 14;M4 17.5 L16 17.5 C21.5 17.5 21.5 10 18 9" }, { "exit", "M10 4 L4 4 L4 20 L10 20;M9 12 L20 12;M15.5 7.5 L20 12 L15.5 16.5" }, { "next", "M5 5 L13 12 L5 19;M18 5 L18 19" }, { "shield", "M12 3 L19.5 6 L19.5 12 C19.5 16.5 16 19.5 12 21 C8 19.5 4.5 16.5 4.5 12 L4.5 6 Z" }, { "box", "M12 3 L20 7.5 L20 16.5 L12 21 L4 16.5 L4 7.5 Z;M4 7.5 L12 12 L20 7.5;M12 12 L12 21" }, { "call", "M4 5 L4 13 L18 13;M13.5 8.5 L18 13 L13.5 17.5" },
            { "log", "M4 5 L20 5 L20 16 L11 16 L7 20 L7 16 L4 16 Z;M8 9 L16 9;M8 12 L13 12" }, { "equal", "M5 9 L19 9;M5 15 L19 15" }, { "extract", "M12 3 L12 14;M7.5 9.5 L12 14 L16.5 9.5;M4 15 L4 20 L20 20 L20 15" }, { "table", "M3.5 5 L20.5 5 L20.5 19 L3.5 19 Z;M3.5 10 L20.5 10;M9.5 5 L9.5 19" }, { "file", "M13.5 3 L6 3 L6 21 L18 21 L18 7.5 Z;M13.5 3 L13.5 7.5 L18 7.5;M9 12 L15 12;M9 16 L15 16" }, { "camera", "M3.5 7.5 L8 7.5 L9.5 5 L14.5 5 L16 7.5 L20.5 7.5 L20.5 19 L3.5 19 Z;O12 13 3.4" }, { "calendar", "M4 5.5 L20 5.5 L20 20 L4 20 Z;M4 10 L20 10;M8 3 L8 7;M16 3 L16 7" },
            { "link", "M10 14 L14 10;M11 7 L13 5 C17 1.5 22 6.5 18.5 10.5 L16.5 12.5;M13 17 L11 19 C7 22.5 2 17.5 5.5 13.5 L7.5 11.5" }, { "code", "M8 6 L2.5 12 L8 18;M16 6 L21.5 12 L16 18" }, { "app", "M4 4 L10.5 4 L10.5 10.5 L4 10.5 Z;M13.5 4 L20 4 L20 10.5 L13.5 10.5 Z;M4 13.5 L10.5 13.5 L10.5 20 L4 20 Z;M13.5 13.5 L20 13.5 L20 20 L13.5 20 Z" }, { "window", "M3.5 5 L20.5 5 L20.5 19 L3.5 19 Z;M3.5 9 L20.5 9" },
            { "mic", "M9 6 C9 2 15 2 15 6 L15 11 C15 15 9 15 9 11 Z;M5.5 11 C5.5 20 18.5 20 18.5 11;M12 17.8 L12 21" }, { "right", "M9 5 L16 12 L9 19" }, { "fold", "M5 9 L12 16 L19 9" }, { "blocks", "M3.5 4 L13 4 L13 9 L3.5 9 Z;M8 12 L20.5 12 L20.5 17 L8 17 Z;M5.5 9 L5.5 14.5 L8 14.5" },
            { "share", "M12 15 L12 3.5;M7.5 8 L12 3.5 L16.5 8;M7.5 11 L5 11 L5 20.5 L19 20.5 L19 11 L16.5 11" }, { "fit", "M3.5 5 L3.5 19;M20.5 5 L20.5 19;M7 12 L17 12;M9.5 9 L6.5 12 L9.5 15;M14.5 9 L17.5 12 L14.5 15" },
            { "plus", "M12 5 L12 19;M5 12 L19 12" }, { "minus", "M5 12 L19 12" }, { "check", "M5 12.5 L10 17.5 L19.5 7" }, { "close", "M6 6 L18 18;M18 6 L6 18" },
            { "up", "M12 19 L12 5;M6 11 L12 5 L18 11" }, { "down", "M12 5 L12 19;M6 13 L12 19 L18 13" },
            { "info", "O12 12 9;M12 11 L12 16.5;D12 7.6 1.1" }, { "warn", "M12 3.5 L21.5 20 L2.5 20 Z;M12 9.5 L12 14.5;D12 17.2 1" }, { "ask", "O12 12 9;M9.3 9.5 C9.3 6.2 14.7 6.2 14.7 9.5 C14.7 11.7 12 11.7 12 14;D12 16.9 1.1" }
        };
        public static void Icon(Graphics g, string name, float x, float y, float size, Color c)
        {
            GraphicsState st = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half; g.TranslateTransform(x, y); g.ScaleTransform(size / 24f, size / 24f);
            using (Pen pen = new Pen(c, 1.8f)) using (Brush br = new SolidBrush(c))
            {
                pen.StartCap = pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                foreach (string part in Icons[name].Split(';'))
                {
                    bool fill = part[0] == '!'; string s = fill ? part.Substring(1) : part;
                    if (s[0] == 'O' || s[0] == 'D') { float[] o = Nums(s.Substring(1)); RectangleF r = new RectangleF(o[0] - o[2], o[1] - o[2], o[2] * 2, o[2] * 2); if (s[0] == 'D') g.FillEllipse(br, r); else g.DrawEllipse(pen, r); continue; }
                    using (GraphicsPath p = new GraphicsPath())
                    {
                        PointF at = PointF.Empty; int i = 0;
                        while (i < s.Length)
                        {
                            char k = s[i++]; int j = i; while (j < s.Length && !char.IsLetter(s[j])) j++;
                            float[] n = Nums(s.Substring(i, j - i)); i = j;
                            if (k == 'M') at = new PointF(n[0], n[1]);
                            else if (k == 'L') { PointF q = new PointF(n[0], n[1]); p.AddLine(at, q); at = q; }
                            else if (k == 'C') { PointF q = new PointF(n[4], n[5]); p.AddBezier(at, new PointF(n[0], n[1]), new PointF(n[2], n[3]), q); at = q; }
                            else if (k == 'Z') p.CloseFigure();
                        }
                        if (fill) g.FillPath(br, p); g.DrawPath(pen, p);
                    }
                }
            }
            g.Restore(st);
        }
        static float[] Nums(string s) { string[] a = s.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); float[] r = new float[a.Length]; for (int i = 0; i < a.Length; i++) r[i] = float.Parse(a[i], CultureInfo.InvariantCulture); return r; }

        // ---- お知らせと確認 ----
        public static void Tell(IWin32Window owner, string msg, string title, bool bad) { using (Notice n = new Notice(msg, title, bad ? "warn" : "info", bad ? Red : Blue, new string[] { "OK" })) { if (owner == null) n.StartPosition = FormStartPosition.CenterScreen; n.ShowDialog(owner); } }
        public static bool Ask(IWin32Window owner, string msg, string title, string yes, string no) { using (Notice n = new Notice(msg, title, "ask", Blue, new string[] { yes, no })) { if (owner == null) n.StartPosition = FormStartPosition.CenterScreen; return n.ShowDialog(owner) == DialogResult.OK; } }
        /// <summary>はい=Yes / いいえ=No / やめる=Cancel</summary>
        public static DialogResult Ask3(IWin32Window owner, string msg, string title, string yes, string no, string cancel)
        {
            using (Notice n = new Notice(msg, title, "ask", Blue, new string[] { yes, cancel, no })) { DialogResult r = n.ShowDialog(owner); return r == DialogResult.OK ? DialogResult.Yes : r == DialogResult.No ? r : DialogResult.Cancel; }
        }
        public static string AskText(string msg, string def, bool secret)
        {
            using (Sheet f = new Sheet("オートマ", 460, 60))
            {
                int w = S(420), h = Tall(msg, Bold, w); f.ClientSize = new Size(S(460), S(20) + h + S(14) + S(36) + S(80)); Label l = new Label(); l.UseMnemonic = false; l.Text = msg; l.Font = Bold; l.SetBounds(S(20), S(20), w, h + S(4));
                Field b = new Field(def, false); if (secret) b.Box.UseSystemPasswordChar = true; b.SetBounds(S(20), S(20) + h + S(14), w, S(36)); Pill ok = Sheet.Act("OK", null, Look.Fill, DialogResult.OK), no = Sheet.Act("キャンセル", null, Look.Line, DialogResult.Cancel);
                f.Controls.Add(l); f.Controls.Add(b); f.Foot(new Pill[0], new Pill[] { no, ok }); f.AcceptButton = ok; f.CancelButton = no; f.StartPosition = FormStartPosition.CenterScreen; f.TopMost = true; f.ActiveControl = b.Box; f.Shown += delegate { f.Activate(); b.Box.Focus(); b.Box.SelectAll(); };
                return f.ShowDialog() == DialogResult.OK ? b.Box.Text : null;
            }
        }
        /// <summary>選んだ番号。やめたら -1</summary>
        public static int Choose(string msg, string[] items)
        {
            using (Sheet f = new Sheet("オートマ", 460, 60))
            {
                int w = S(420), h = Tall(msg, Bold, w), n = Math.Min(items.Length, 8), y = S(20) + h + S(12); f.ClientSize = new Size(S(460), y + n * S(44) + S(76)); Label l = new Label(); l.UseMnemonic = false; l.Text = msg; l.Font = Bold; l.SetBounds(S(20), S(20), w, h + S(4));
                RowList b = new RowList(); foreach (string s in items) { RowList.Item i = new RowList.Item(); i.Text = s; b.Items.Add(i); } b.SetBounds(S(20), y, w, n * S(44)); b.Index = 0; b.DoubleClick += delegate { f.DialogResult = DialogResult.OK; };
                Pill ok = Sheet.Act("OK", null, Look.Fill, DialogResult.OK), no = Sheet.Act("キャンセル", null, Look.Line, DialogResult.Cancel); f.Controls.Add(l); f.Controls.Add(b); f.Foot(new Pill[0], new Pill[] { no, ok }); f.AcceptButton = ok; f.CancelButton = no; f.StartPosition = FormStartPosition.CenterScreen; f.TopMost = true; f.ActiveControl = b; f.Shown += delegate { f.Activate(); };
                return f.ShowDialog() == DialogResult.OK ? b.Index : -1;
            }
        }
        public static ContextMenuStrip Menu() { ContextMenuStrip m = new ContextMenuStrip(); m.Font = Body; m.Renderer = new MenuSkin(); m.ShowImageMargin = false; m.Padding = new Padding(S(4)); m.HandleCreated += delegate { Attr(m.Handle, 33, 2); }; return m; }
        public static ToolStripItem Item(ContextMenuStrip m, string t, Action a) { ToolStripItem i = m.Items.Add(t, null, delegate { a(); }); i.Padding = new Padding(S(6), S(4), S(6), S(4)); return i; }

        sealed class MenuSkin : ToolStripProfessionalRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Color.White); }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { using (Pen p = new Pen(Line)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1); }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) { if (e.Item.Selected && e.Item.Enabled) Box(e.Graphics, new RectangleF(S(3), 0, e.Item.Width - S(6), e.Item.Height), S(6), Tint, Tint, 0); }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Ink : Faint; base.OnRenderItemText(e); }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) { using (Pen p = new Pen(Line)) e.Graphics.DrawLine(p, S(8), e.Item.Height / 2, e.Item.Width - S(8), e.Item.Height / 2); }
        }
    }

    /// <summary>自分で描く部品の土台</summary>
    internal abstract class Skin : Control
    {
        protected bool Hot, Down;
        protected Skin() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true); Font = Ui.Body; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hot = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Hot = Down = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected Color Under { get { return Parent == null ? Color.White : Parent.BackColor; } }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Under); }
        /// <summary>キーボードで選んでいるときだけ出す枠</summary>
        protected void Ring(Graphics g, float rad) { if (Focused && ShowFocusCues) Ui.Box(g, new RectangleF(0, 0, Width, Height), rad, Color.Transparent, Ui.Blue, Ui.S(2)); }
    }

    internal enum Look { Fill, Tonal, Line, Plain }

    /// <summary>カプセル形のボタン。文字がなければ丸いアイコンボタンになる。幅は文字から決める</summary>
    internal sealed class Pill : Skin, IButtonControl
    {
        readonly string icon; readonly Look look; readonly Color hue; bool on; DialogResult result;
        public Pill(string text, string icon, Look look, Color hue)
        {
            this.icon = icon; this.look = look; this.hue = hue; Text = text; if (look == Look.Fill) Font = Ui.Bold; SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true); SetStyle(ControlStyles.StandardDoubleClick, false);
            TabStop = true; Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.PushButton; Fit();
        }
        public Pill(string text, Look look) : this(text, null, look, Ui.Blue) { }
        bool Round { get { return Text.Length == 0; } }
        public void Fit() { int h = Ui.S(34); Size = Round ? new Size(h, h) : new Size(Ui.Wide(Text, Font) + Ui.S(icon == null ? 36 : 54), h); }
        public bool Checked { get { return on; } set { on = value; Invalidate(); } }
        public DialogResult DialogResult { get { return result; } set { result = value; } }
        public void NotifyDefault(bool v) { }
        public void PerformClick() { if (Enabled && Visible) OnClick(EventArgs.Empty); }
        protected override void OnClick(EventArgs e) { Form f = FindForm(); if (result != DialogResult.None && f != null) f.DialogResult = result; base.OnClick(e); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { Down = true; if (TabStop) Focus(); Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Down = false; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) { e.Handled = true; PerformClick(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Color fill = Color.Transparent, line = Color.Transparent, ink = look == Look.Plain && hue == Ui.Blue ? Ui.Sub : hue, pic = ink;
            if (look == Look.Fill) { fill = hue; ink = pic = Color.White; } else if (look == Look.Tonal) fill = Ui.Mix(Color.White, hue, 0.12); else if (look == Look.Line) { fill = Color.White; line = Ui.Line; ink = Ui.Ink; pic = hue; } else if (!Round) ink = Ui.Ink;
            if (on) { fill = Ui.Mix(Color.White, hue, 0.16); ink = pic = hue; }
            if (!Enabled) { if (look == Look.Fill || look == Look.Tonal) fill = Ui.Line; ink = pic = Color.FromArgb(160, 165, 170); }
            else if (Hot || Down) fill = fill.A == 0 ? Ui.Mix(Under, Ui.Ink, Down ? 0.14 : 0.08) : Ui.Mix(fill, look == Look.Fill ? Color.Black : hue, Down ? 0.18 : 0.08);
            Ui.Box(g, new RectangleF(0, 0, Width, Height), Height / 2f, fill, line, line.A > 0 ? Math.Max(1, Ui.K) : 0);
            int z = Ui.S(Round ? 20 : 17);
            if (Round) Ui.Icon(g, icon, (Width - z) / 2f, (Height - z) / 2f, z, pic);
            else if (icon == null) TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink, Ui.Mid);
            else
            {
                int w = Ui.Wide(Text, Font), all = w + z + Ui.S(7), x = (Width - all) / 2;
                Ui.Icon(g, icon, x, (Height - z) / 2f, z, pic); x += z + Ui.S(7);
                TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, w + Ui.S(4), Height), ink, Ui.Left);
            }
            Ring(g, Height / 2f);
        }
    }

    /// <summary>角丸の白い板。題名と、その右のボタンを持てる</summary>
    internal sealed class Card : Panel
    {
        readonly string title; readonly List<Pill> tools = new List<Pill>(); string note = ""; Color edge = Ui.Line;
        public Card(string title, Control body)
        {
            this.title = title; SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White; int m = Ui.S(8); Padding = new Padding(m, title == null ? m : Ui.S(42), m, m); body.Dock = DockStyle.Fill; Controls.Add(body);
        }
        public string Note { set { note = value; Invalidate(); } }
        public Pill Tool(string icon) { Pill p = new Pill("", icon, Look.Plain, Ui.Blue); tools.Add(p); Controls.Add(p); p.BringToFront(); Place(); return p; }
        public void Head(Control c) { Controls.Add(c); c.BringToFront(); c.Location = new Point(Ui.S(10), Ui.S(6)); }
        void Place() { int x = Width - Ui.S(6); for (int i = tools.Count - 1; i >= 0; i--) { x -= tools[i].Width; tools[i].Location = new Point(x, Ui.S(5)); x -= Ui.S(2); } }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (tools != null) Place(); }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Parent == null ? Ui.Back : Parent.BackColor); Ui.Box(e.Graphics, new RectangleF(0, 0, Width, Height), Ui.S(12), Color.White, edge, Math.Max(1, Ui.K)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (title == null) return; int w = Ui.Wide(title, Ui.Bold);
            TextRenderer.DrawText(e.Graphics, title, Ui.Bold, new Rectangle(Ui.S(16), Ui.S(4), w + Ui.S(4), Ui.S(36)), Ui.Ink, Ui.Left);
            TextRenderer.DrawText(e.Graphics, note, Ui.Small, new Rectangle(Ui.S(24) + w, Ui.S(4), Width, Ui.S(36)), Ui.Sub, Ui.Left);
        }
    }

    /// <summary>細い角丸のスクロールバー。使い方は標準の ScrollBar と同じ</summary>
    internal sealed class SlimBar : Skin
    {
        readonly bool tall; int val, max, large = 1, small = 1, grab = -1; public event EventHandler ValueChanged;
        public SlimBar(bool vertical) { tall = vertical; Width = Height = Ui.S(12); TabStop = false; SetStyle(ControlStyles.Selectable, false); Cursor = Cursors.Default; }
        public int Minimum { get { return 0; } set { } }
        public int Maximum { get { return max; } set { max = value; Invalidate(); } }
        public int LargeChange { get { return large; } set { large = Math.Max(1, value); Invalidate(); } }
        public int SmallChange { get { return small; } set { small = value; } }
        int Top_ { get { return Math.Max(0, max - large + 1); } }
        public int Value { get { return val; } set { int v = Math.Max(0, value); if (v == val) return; val = v; Invalidate(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); } }
        public void Go(int v) { Value = Math.Max(0, Math.Min(Top_, v)); }
        /// <summary>中身の長さと見えている長さから、つまみを決める</summary>
        public void Set(int content, int view, int step) { small = step; large = Math.Max(1, view); max = Math.Max(0, content - view) + large - 1; if (val > Top_) Value = Top_; Enabled = Top_ > 0; Invalidate(); }
        int Len { get { return tall ? Height : Width; } }
        int Thumb { get { return Math.Max(Ui.S(28), (int)((long)Len * large / Math.Max(1, max + 1))); } }
        int Pos { get { return Top_ == 0 ? 0 : (int)((long)(Len - Thumb) * val / Top_); } }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || Top_ == 0) return; int p = tall ? e.Y : e.X;
            if (p < Pos) Go(val - large); else if (p > Pos + Thumb) Go(val + large); else grab = p - Pos;
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (grab >= 0) Go((int)((long)((tall ? e.Y : e.X) - grab) * Top_ / Math.Max(1, Len - Thumb))); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); grab = -1; }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Top_ == 0) return; float w = Ui.S(Hot || grab >= 0 ? 8 : 5), m = ((tall ? Width : Height) - w) / 2f;
            Ui.Box(e.Graphics, tall ? new RectangleF(m, Pos, w, Thumb) : new RectangleF(Pos, m, Thumb, w), w / 2, Hot || grab >= 0 ? Color.FromArgb(154, 160, 166) : Color.FromArgb(200, 204, 209), Color.Transparent, 0);
        }
    }

    /// <summary>角丸の入力欄</summary>
    internal sealed class Field : Skin
    {
        public readonly TextBox Box = new TextBox();
        public Field(string t, bool lines)
        {
            Box.BorderStyle = BorderStyle.None; Box.Font = Ui.Body; Box.Text = t; Box.Multiline = lines; Box.BackColor = Color.White; Box.ForeColor = Ui.Ink; Controls.Add(Box); Cursor = Cursors.IBeam; Height = Ui.S(lines ? 84 : 36); TabStop = false; SetStyle(ControlStyles.Selectable, false);
            Box.GotFocus += delegate { Invalidate(); }; Box.LostFocus += delegate { Invalidate(); }; Click += delegate { Box.Focus(); };
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (Box == null) return; int p = Ui.S(12); Box.SetBounds(p, Box.Multiline ? Ui.S(8) : (Height - Box.Height) / 2, Math.Max(10, Width - p * 2), Box.Multiline ? Math.Max(10, Height - Ui.S(16)) : Box.Height); }
        protected override void OnPaint(PaintEventArgs e) { Ui.Box(e.Graphics, new RectangleF(0, 0, Width, Height), Ui.S(10), Color.White, Box.Focused ? Ui.Blue : Ui.Line, Box.Focused ? Ui.S(2) : Math.Max(1, Ui.K)); }
    }

    /// <summary>−と＋で増やし減らしする数の欄</summary>
    internal sealed class Stepper : Skin
    {
        readonly TextBox box = new TextBox(); readonly Pill less = new Pill("", "minus", Look.Plain, Ui.Blue), more = new Pill("", "plus", Look.Plain, Ui.Blue); int val; readonly int lo, hi; bool sync; public event EventHandler ValueChanged;
        public Stepper(int lo, int hi)
        {
            this.lo = lo; this.hi = hi; box.BorderStyle = BorderStyle.None; box.Font = Ui.Body; box.TextAlign = HorizontalAlignment.Center; box.Text = "0"; box.BackColor = Color.White; box.ForeColor = Ui.Ink; BackColor = Color.White; TabStop = false; SetStyle(ControlStyles.Selectable, false);
            foreach (Pill p in new Pill[] { less, more }) { p.Size = new Size(Ui.S(24), Ui.S(24)); p.TabStop = false; }
            less.AccessibleName = "減らす"; more.AccessibleName = "増やす"; less.Click += delegate { Value = val - 1; }; more.Click += delegate { Value = val + 1; };
            box.TextChanged += delegate { int v; if (!sync && int.TryParse(box.Text, out v)) Set(v, false); }; box.LostFocus += delegate { Show_(); Invalidate(); }; box.GotFocus += delegate { Invalidate(); };
            box.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) { Value = val + (e.KeyCode == Keys.Up ? 1 : -1); e.Handled = true; } }; box.MouseWheel += delegate(object o, MouseEventArgs e) { Value = val + Math.Sign(e.Delta); };
            Controls.Add(box); Controls.Add(less); Controls.Add(more); Size = new Size(Ui.S(124), Ui.S(36));
        }
        void Show_() { sync = true; box.Text = val.ToString(); sync = false; }
        void Set(int v, bool show) { v = Math.Max(lo, Math.Min(hi, v)); bool diff = v != val; val = v; if (show) Show_(); if (diff && ValueChanged != null) ValueChanged(this, EventArgs.Empty); }
        public int Value { get { return val; } set { Set(value, true); } }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (more == null) return; int m = (Height - less.Height) / 2; less.Location = new Point(m + 1, m); more.Location = new Point(Width - m - more.Width - 1, m); box.SetBounds(less.Right + 2, (Height - box.Height) / 2, Math.Max(10, more.Left - less.Right - 4), box.Height); }
        protected override void OnPaint(PaintEventArgs e) { Ui.Box(e.Graphics, new RectangleF(0, 0, Width, Height), Height / 2f, Color.White, box.Focused ? Ui.Blue : Ui.Line, box.Focused ? Ui.S(2) : Math.Max(1, Ui.K)); }
    }

    /// <summary>横に動かすつまみ</summary>
    internal sealed class Slider : Skin
    {
        readonly int lo, hi; int val; public event EventHandler ValueChanged;
        public Slider(int lo, int hi) { this.lo = lo; this.hi = hi; val = lo; Height = Ui.S(32); TabStop = true; SetStyle(ControlStyles.Selectable, true); Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.Slider; }
        public int Value { get { return val; } set { int v = Math.Max(lo, Math.Min(hi, value)); if (v == val) return; val = v; Invalidate(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); } }
        int R { get { return Ui.S(9); } }
        void At(int x) { Value = lo + (int)Math.Round((x - R) * (double)(hi - lo) / Math.Max(1, Width - R * 2)); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); if (e.Button == MouseButtons.Left) { Down = true; At(e.X); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Down) At(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Down = false; Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Value = val - 1; else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Value = val + 1; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; float t = Ui.S(4), y = Height / 2f, x = R + (Width - R * 2f) * (val - lo) / (hi - lo);
            Ui.Box(g, new RectangleF(R, y - t / 2, Width - R * 2, t), t / 2, Ui.Line, Color.Transparent, 0); if (x > R + 1) Ui.Box(g, new RectangleF(R, y - t / 2, x - R, t), t / 2, Ui.Blue, Color.Transparent, 0);
            if (Hot || Down || Focused) Ui.Dot(g, x, y, R + Ui.S(4), Ui.Mix(Under, Ui.Blue, 0.18)); Ui.Dot(g, x, y, R - Ui.S(1), Ui.Blue);
        }
    }

    /// <summary>角丸のチェック欄</summary>
    internal sealed class Tick : Skin
    {
        bool on; public bool Checked { get { return on; } set { on = value; Invalidate(); } }
        public Tick(string t) { Text = t; Height = Ui.S(28); TabStop = true; SetStyle(ControlStyles.Selectable, true); Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.CheckButton; }
        protected override void OnClick(EventArgs e) { Checked = !on; Focus(); base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) Checked = !on; }
        public static void Draw(Graphics g, int x, int y, bool on) { int z = Ui.S(18); Ui.Box(g, new RectangleF(x, y, z, z), Ui.S(5), on ? Ui.Blue : Color.White, on ? Ui.Blue : Ui.Faint, Ui.S(1.6)); if (on) Ui.Icon(g, "check", x + Ui.S(2), y + Ui.S(2), z - Ui.S(4), Color.White); }
        protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics, Ui.S(2), (Height - Ui.S(18)) / 2, on); TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(Ui.S(28), 0, Width - Ui.S(28), Height), Ui.Ink, Ui.Left); Ring(e.Graphics, Ui.S(8)); }
    }

    /// <summary>ダイアログの土台。下の段に、左は補助、右は「やめる」「決定」を並べる</summary>
    internal class Sheet : Form
    {
        protected readonly int M = Ui.S(20);
        public Sheet(string title, int w, int h)
        {
            AutoScaleMode = AutoScaleMode.None; Font = Ui.Body; Text = title; BackColor = Color.White; ForeColor = Ui.Ink; ClientSize = new Size(Ui.S(w), Ui.S(h));
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; Icon i = Ui.AppIcon; if (i != null) Icon = i; else ShowIcon = false; StartPosition = FormStartPosition.CenterParent;
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.Caption(this, BackColor); }
        protected Label Say(string t, int x, int y, int w, Color c) { Label l = new Label(); l.UseMnemonic = false; l.Text = t; l.ForeColor = c; l.BackColor = Color.White; l.SetBounds(x, y, w, Ui.Tall(t, Ui.Body, w) + Ui.S(4)); Controls.Add(l); return l; }
        public static Pill Act(string t, string icon, Look k, DialogResult r) { Pill p = new Pill(t, icon, k, Ui.Blue); p.DialogResult = r; return p; }
        /// <summary>並べて、入りきらなければ窓のほうを広げる</summary>
        public void Foot(Pill[] left, Pill[] right)
        {
            int g = Ui.S(8), need = M * 2 + Ui.S(16); foreach (Pill p in left) need += p.Width + g; foreach (Pill p in right) need += p.Width + g;
            if (need > ClientSize.Width) ClientSize = new Size(need, ClientSize.Height);
            int y = ClientSize.Height - Ui.S(16) - Ui.S(34), x = M; foreach (Pill p in left) { p.Location = new Point(x, y); x += p.Width + g; Controls.Add(p); }
            x = ClientSize.Width - M; for (int i = right.Length - 1; i >= 0; i--) { x -= right[i].Width; right[i].Location = new Point(x, y); x -= g; } foreach (Pill p in right) Controls.Add(p);
        }
        public int FootTop { get { return ClientSize.Height - Ui.S(62); } }
    }

    internal sealed class Notice : Sheet
    {
        readonly string msg, head, icon; readonly Color hue;
        public Notice(string msg, string title, string icon, Color hue, string[] buttons) : base("オートマ", 440, 200)
        {
            this.msg = msg.Replace("\r\n", "\n"); head = title; this.icon = icon; this.hue = hue; DoubleBuffered = true; int w = ClientSize.Width - Ui.S(76) - M; Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(ClientSize.Width, Math.Min(wa.Height - Ui.S(60), Ui.S(52) + Ui.Tall(this.msg, Ui.Body, w) + Ui.S(82)));
            Pill ok = Act(buttons[0], null, Look.Fill, DialogResult.OK); List<Pill> r = new List<Pill>(); if (buttons.Length > 1) { Pill no = Act(buttons[1], null, Look.Line, DialogResult.Cancel); r.Add(no); CancelButton = no; } else CancelButton = ok;
            if (buttons.Length > 2) r.Add(Act(buttons[2], null, Look.Line, DialogResult.No)); r.Add(ok); Foot(new Pill[0], r.ToArray()); AcceptButton = ok; ActiveControl = ok;
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); if (Owner == null) { TopMost = true; Activate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Ui.Dot(g, Ui.S(42), Ui.S(38), Ui.S(20), Ui.Mix(Color.White, hue, 0.12)); Ui.Icon(g, icon, Ui.S(31), Ui.S(27), Ui.S(22), hue);
            int x = Ui.S(76); TextRenderer.DrawText(g, head, Ui.Title, new Rectangle(x, Ui.S(16), ClientSize.Width - x - M, Ui.S(30)), Ui.Ink, Ui.Left);
            TextRenderer.DrawText(g, msg, Ui.Body, new Rectangle(x, Ui.S(52), ClientSize.Width - x - M, ClientSize.Height - Ui.S(120)), Ui.Sub, Ui.Wrap);
        }
    }
}
