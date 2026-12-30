using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace AutomaAt
{
    /// <summary>マウス・キーボード入力。ここだけが Windows API を直接呼ぶ。</summary>
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public UNION u; }
        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }

        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, [In] INPUT[] inputs, int size);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScanW(char c);
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern int GetMessageW(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint tid, uint msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

        static void Send(INPUT i)
        {
            if (SendInput(1, new INPUT[] { i }, Marshal.SizeOf(typeof(INPUT))) == 0)
                throw new ScriptError("Windowsに入力を拒否されました。画面ロック中か、相手が管理者権限のアプリの可能性があります。");
        }

        // ---- マウス ----
        public static Point Cursor() { POINT p; GetCursorPos(out p); return new Point(p.X, p.Y); }

        public static void Move(int x, int y)
        {
            SetCursorPos(x, y);
            Point p = Cursor();
            if (Math.Abs(p.X - x) > 1 || Math.Abs(p.Y - y) > 1)
                throw new ScriptError(string.Format("マウスを ({0},{1}) へ動かせませんでした（現在 {2},{3}）。操作を中止します。", x, y, p.X, p.Y));
        }

        public static void Button(string which, bool down)
        {
            bool right = which == "right";
            if (GetSystemMetrics(23) != 0 && which != "middle") right = !right; // 左右入れ替え設定
            uint f = which == "middle" ? (down ? 0x20u : 0x40u) : right ? (down ? 0x08u : 0x10u) : (down ? 0x02u : 0x04u);
            INPUT i = new INPUT(); i.type = 0; i.u.mi.dwFlags = f;
            Send(i);
        }

        // ---- キーボード ----
        static readonly HashSet<ushort> Extended = new HashSet<ushort> { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B };

        /// <summary>特殊キー（Pythonの Key.xxx と同じ文字）を仮想キーコードへ</summary>
        static ushort SpecialVk(char c)
        {
            switch (c)
            {
                case '\n': return 0x0D; case '\t': return 0x09; case '\u001b': return 0x1B;
                case '\b': return 0x08; case '\u007f': return 0x2E;
                case '\ue000': return 0x26; case '\ue001': return 0x27; case '\ue002': return 0x28; case '\ue003': return 0x25;
                case '\ue004': return 0x21; case '\ue005': return 0x22; case '\ue006': return 0x23; case '\ue007': return 0x24;
                case '\ue008': return 0x2D;
                case '\ue020': return 0x10; case '\ue021': return 0x11; case '\ue022': return 0x12; case '\ue023': return 0x5B;
            }
            if (c >= '\ue011' && c <= '\ue01c') return (ushort)(0x70 + (c - '\ue011')); // F1-F12
            return 0;
        }

        static void Vk(ushort vk, bool down)
        {
            INPUT i = new INPUT(); i.type = 1; i.u.ki.wVk = vk;
            i.u.ki.dwFlags = (down ? 0u : 2u) | (Extended.Contains(vk) ? 1u : 0u);
            Send(i);
        }

        static void Unicode(char c, bool down)
        {
            INPUT i = new INPUT(); i.type = 1; i.u.ki.wScan = c; i.u.ki.dwFlags = 4u | (down ? 0u : 2u);
            Send(i);
        }

        static ushort AnyVk(char c)
        {
            ushort v = SpecialVk(c);
            if (v != 0) return v;
            short s = VkKeyScanW(c);
            if (s == -1) throw new ScriptError("このキーは修飾キーと組み合わせられません: " + c);
            return (ushort)(s & 0xFF);
        }

        public static void KeyDown(string keys) { foreach (char c in keys) Vk(AnyVk(c), true); }
        public static void KeyUp(string keys) { for (int i = keys.Length - 1; i >= 0; i--) Vk(AnyVk(keys[i]), false); }

        public static void Type(string text, string mods, Action check)
        {
            text = text.Replace("\r\n", "\n");
            try
            {
                if (mods.Length > 0) { KeyDown(mods); Thread.Sleep(30); }
                foreach (char c in text)
                {
                    check();
                    ushort vk = mods.Length > 0 ? AnyVk(c) : SpecialVk(c);
                    if (vk != 0) { Vk(vk, true); Vk(vk, false); }
                    else { Unicode(c, true); Unicode(c, false); }
                    Thread.Sleep(12);
                }
            }
            finally { if (mods.Length > 0) KeyUp(mods); } // 途中で止めても押しっぱなしにしない
        }

        // ---- 緊急停止キー Shift+Alt+C ----
        public sealed class StopKey : IDisposable
        {
            uint tid; readonly Thread th; readonly ManualResetEvent ready = new ManualResetEvent(false);
            public bool Registered { get; private set; }
            public StopKey(Action onPress)
            {
                th = new Thread(delegate()
                {
                    try
                    {
                        tid = GetCurrentThreadId();
                        Registered = RegisterHotKey(IntPtr.Zero, 1, 0x4000 | 0x1 | 0x4, 0x43);
                        ready.Set();
                        if (!Registered) return;
                        MSG m;
                        while (GetMessageW(out m, IntPtr.Zero, 0, 0) > 0) if (m.message == 0x312) onPress();
                        UnregisterHotKey(IntPtr.Zero, 1);
                    }
                    finally { ready.Set(); }
                });
                th.IsBackground = true; th.Start(); ready.WaitOne(2000);
            }
            public void Dispose() { if (Registered) PostThreadMessageW(tid, 0x12, IntPtr.Zero, IntPtr.Zero); th.Join(1000); }
        }
    }

    /// <summary>利用者にそのまま見せてよいエラー</summary>
    public class ScriptError : Exception { public ScriptError(string m) : base(m) { } }
    /// <summary>緊急停止</summary>
    public class StopException : Exception { public StopException() : base("停止しました") { } }
}
