using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using IronPython.Hosting;
using IronPython.Runtime.Exceptions;
using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;

namespace AutomaAt
{
    public enum Outcome { Ok = 0, Failed = 1, Stopped = 3 }

    public sealed class RunResult { public Outcome Outcome; public int ExitCode; public int Line; }

    /// <summary>.at フォルダを IronPython で実行する。STAスレッドから呼ぶこと。</summary>
    public sealed class Runner
    {
        readonly string script; readonly Action<string> log; readonly Host host;

        public Runner(string pathToScriptOrBundle, Action<string> logger)
        {
            script = ResolveScript(pathToScriptOrBundle); log = logger;
            host = new Host(Path.GetDirectoryName(script), logger);
        }
        internal bool OnlyMine { set { host.OnlyMine = value; } }
        internal void Under(Host p) { host.Under(p); }
        volatile int since; // 停止キーが押された時刻
        public void Stop() { if (since == 0) since = Environment.TickCount | 1; host.RequestStop(); }

        /// <summary>フォルダでも .py でも受け取る</summary>
        public static string ResolveScript(string p)
        {
            p = Path.GetFullPath(p.TrimEnd('"', '\\', '/'));
            if (File.Exists(p)) return p;
            if (Directory.Exists(p))
            {
                string same = Path.Combine(p, Path.GetFileNameWithoutExtension(p) + ".py");
                if (File.Exists(same)) return same;
                string[] py = Directory.GetFiles(p, "*.py");
                if (py.Length == 1) return py[0];
                throw new ScriptError("実行する .py を決められません: " + p);
            }
            throw new ScriptError("見つかりません: " + p);
        }

        static string Shim()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("at.py"))
            using (StreamReader r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        /// <summary>
        /// 別の流れで実行する。「except:」で中断まで飲み込むスクリプトでも、停止キーの3秒後には
        /// それ以上何も操作できないように凍らせて、必ず戻る。
        /// </summary>
        public RunResult Run()
        {
            if (host.Nested) return Core();
            using (Native.StopKey key = new Native.StopKey(Stop)) // 切り離したときも、必ず登録を外す
            {
                if (!key.Registered) log("[注意] 停止キー Shift+Alt+C を登録できませんでした。ほかのアプリが同じキーを使っています（OculiXなどの自動化ツールなら、終了すると使えます）。");
                return Apart();
            }
        }
        RunResult Apart()
        {
            RunResult r = null; Exception bad = null;
            Thread t = new Thread(delegate() { try { r = Core(); } catch (Exception e) { bad = e; } }); t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start();
            while (!t.Join(50))
            {
                if (since == 0 || unchecked(Environment.TickCount - since) < 3000) continue; host.Freeze(); host.KillExcel();
                if (t.Join(500)) break; log("[停止] 停止キーで中断しました。スクリプトが中断を受け付けなかったため、操作を止めて切り離しました。"); RunResult x = new RunResult(); x.Outcome = Outcome.Stopped; x.ExitCode = 3; return x;
            }
            if (bad != null) throw bad is ScriptError ? new ScriptError(bad.Message) : new Exception(bad.ToString()); return r;
        }
        RunResult Core()
        {
            RunResult res = new RunResult();
            ScriptEngine py = Python.CreateEngine();
            LineStream outp = new LineStream(log);
            py.Runtime.IO.SetOutput(outp, new UTF8Encoding(false));
            py.Runtime.IO.SetErrorOutput(outp, new UTF8Encoding(false));
            string app = AppDomain.CurrentDomain.BaseDirectory;
            List<string> paths = new List<string> { Path.GetDirectoryName(script) };
            if (Directory.Exists(Path.Combine(app, "lib"))) paths.Add(Path.Combine(app, "lib"));
            py.SetSearchPaths(paths);
            try
            {
                {
                    // 名前に < > を使うと、Windowsではパスとして扱われた時点でエラーになる
                    string shim = Path.Combine(app, "at_builtin.py");
                    ScriptScope mod = Python.CreateModule(py, "at", shim);
                    mod.SetVariable("_h", host);
                    py.CreateScriptSourceFromString(Shim(), shim, SourceCodeKind.File).Execute(mod);

                    // 1行ごとに停止キーを確かめる（無限ループでも止められるように）
                    TracebackDelegate trace = null;
                    trace = delegate(TraceBackFrame f, string ev, object payload) { host.Check(); return trace; };
                    py.SetTrace(trace);

                    ScriptScope main = Python.CreateModule(py, "__main__", script);
                    py.Execute("from at import *", main); // import を省略したスクリプトも動くように
                    py.CreateScriptSourceFromFile(script, new UTF8Encoding(false), SourceCodeKind.File).Execute(main);
                }
                res.Outcome = Outcome.Ok;
            }
            catch (SystemExitException e)
            {
                object other; res.ExitCode = e.GetExitCode(out other);
                if (other != null) log(other.ToString());
                res.Outcome = res.ExitCode == 0 ? Outcome.Ok : res.ExitCode == 3 ? Outcome.Stopped : Outcome.Failed;
            }
            catch (Exception e)
            {
                if (host.Stopping || e is StopException) { res.Outcome = Outcome.Stopped; log("[停止] 停止キーで中断しました。"); }
                else
                {
                    res.Outcome = Outcome.Failed;
                    SyntaxErrorException se = e as SyntaxErrorException;
                    if (se != null) { res.Line = se.Line; log(string.Format("[エラー] {0}行目: 文法エラー: {1}", se.Line, se.Message)); }
                    else
                    {
                        string full = py.GetService<ExceptionOperations>().FormatException(e);
                        string esc = Regex.Escape(script);
                        foreach (Match m in Regex.Matches(full, "File \"" + esc + "\", line (\\d+)")) res.Line = int.Parse(m.Groups[1].Value);
                        log("[エラー] " + (res.Line > 0 ? res.Line + "行目: " : "") + (e is ScriptError ? "" : TypeName(full)) + e.Message);
                        if (res.Line == 0) log("スクリプトの外側で起きた問題です。次の内容を開発者に伝えてください:\r\n" + e.GetType().Name + "\r\n" + e.StackTrace);
                    }
                }
            }
            finally
            {
                outp.Flush(); outp.FlushLine(); host.CloseExcel(); py.Runtime.Shutdown();
            }
            if (res.ExitCode == 0) res.ExitCode = (int)res.Outcome;
            return res;
        }

        static string TypeName(string full)
        {
            string[] lines = full.TrimEnd().Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                Match m = Regex.Match(lines[i], @"^([A-Za-z_][\w\.]*)(:|$)");
                if (m.Success) return m.Groups[1].Value.Replace("at.", "") + ": ";
            }
            return "";
        }

        /// <summary>printの出力を1行ずつログへ流す</summary>
        sealed class LineStream : Stream
        {
            readonly Action<string> log; readonly List<byte> buf = new List<byte>();
            public LineStream(Action<string> l) { log = l; }
            public override void Write(byte[] b, int o, int n)
            {
                lock (buf) for (int i = 0; i < n; i++) { if (b[o + i] == 10) Emit(); else buf.Add(b[o + i]); }
            }
            void Emit() { string s = Encoding.UTF8.GetString(buf.ToArray()).TrimEnd('\r'); buf.Clear(); log(s); }
            public void FlushLine() { lock (buf) if (buf.Count > 0) Emit(); }
            public override void Flush() { }
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override int Read(byte[] b, int o, int n) { throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }
    }
}
