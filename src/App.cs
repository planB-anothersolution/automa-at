using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("オートマ")]
[assembly: System.Reflection.AssemblyVersion("0.10.0.0")]

namespace AutomaAt
{
    internal static class App
    {
        public const string Version = "v0.10.0";

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 0 && args[0].StartsWith("-")) return Cli(args);
            Application.Run(new MainForm(args.Length > 0 ? args[0] : null));
            return 0;
        }

        // automa-atc.exe -r <フォルダ>   終了コード 0=正常 1=失敗 2=使い方 3=中断
        static int Cli(string[] a)
        {
            Action<string> log = delegate(string s) { Console.Out.WriteLine(s); Console.Out.Flush(); };
            try
            {
                if (a[0] == "--selftest") return SelfTest.Run(log) ? 0 : 1;
                if (a[0] == "-r" && a.Length == 2) return new Runner(a[1], log).Run().ExitCode;
            }
            catch (ScriptError e) { log("[エラー] " + e.Message); return 2; }
            log("使い方: automa-atc.exe -r <.atフォルダ>  /  automa-atc.exe --selftest");
            return 2;
        }
    }
}
