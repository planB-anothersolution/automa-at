using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Threading;

namespace AutomaAt
{
    /// <summary>
    /// 専用Chromeとの接続（CDP）。ドライバーも拡張機能も使わない。
    /// 普段のプロファイルには接続できないので、オートマ専用のプロファイルで開く。待ち受けは自分のPC内だけ。
    /// </summary>
    public sealed class Cdp
    {
        public sealed class Page { public string Id, Session, Parent, Type, Url = ""; public bool Old; public readonly HashSet<string> Busy = new HashSet<string>(); // Busy: 押したあとに始まった通信、Old: 始める前から開いていたタブ
            public readonly Dictionary<int, string> Worlds = new Dictionary<int, string>(); } // Worlds: コンテキスト番号→フレームID
        public sealed class Found { public Page Page; public string ObjectId, Used; }

        // 接続ごとに別名にする。前回の接続が残した部品と混ざらないように
        readonly string World = "automa-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        static Cdp current; static readonly object gate = new object();
        readonly ClientWebSocket ws = new ClientWebSocket(); readonly Dictionary<int, JObj> done = new Dictionary<int, JObj>(); readonly HashSet<int> wanted = new HashSet<int>();
        readonly Dictionary<string, Page> pages = new Dictionary<string, Page>(); int next; volatile bool alive; readonly object sendLock = new object();
        public int ProcessId; public Page Last; public double LastX, LastY; // 直前に操作したタブと場所
        /// <summary>ページから届いた操作の知らせ（記録用）</summary>
        public event Action<JObj> Reported;
        static readonly string Script = ReadScript();

        // ---- 起動と接続 ----
        public static string Profile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "automa-at", "chrome-profile"); } }
        public static bool HasProfile { get { return Directory.Exists(Profile); } }
        static string PortFile { get { return Path.Combine(Profile, "DevToolsActivePort"); } }

        static string ReadScript()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("dom.js")) using (StreamReader r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        static string FindChrome()
        {
            string own = Environment.GetEnvironmentVariable("AUTOMA_CHROME"); if (!string.IsNullOrEmpty(own)) return own; // 置き場所が特殊なとき用
            foreach (string exe in new string[] { @"Google\Chrome\Application\chrome.exe", @"Microsoft\Edge\Application\msedge.exe" })
                foreach (string root in new string[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
                    if (!string.IsNullOrEmpty(root) && File.Exists(Path.Combine(root, exe))) return Path.Combine(root, exe);
            throw new ScriptError("ChromeもEdgeも見つかりません。");
        }

        /// <summary>開いている専用Chromeにつなぐ。launch なら、無ければ起動する。つながらなければ null</summary>
        public static Cdp Get(bool launch)
        {
            lock (gate)
            {
                if (current != null && current.alive) return current;
                current = null; string why = "";
                if (File.Exists(PortFile)) current = TryConnect(3000, ref why);
                if (current != null || !launch) return current;
                Directory.CreateDirectory(Profile); try { File.Delete(PortFile); } catch (IOException) { }
                ProcessStartInfo i = new ProcessStartInfo(FindChrome(), "--remote-debugging-port=0 --user-data-dir=\"" + Profile + "\" --no-first-run --no-default-browser-check " + Environment.GetEnvironmentVariable("AUTOMA_CHROME_ARGS") + " about:blank");
                i.UseShellExecute = Environment.OSVersion.Platform == PlatformID.Win32NT; Process.Start(i); // 出力先をChromeに引き継がせない（呼び出し元が終わりを待ち続けてしまうため）
                Stopwatch w = Stopwatch.StartNew();
                while (w.ElapsedMilliseconds < 20000 && current == null) { Thread.Sleep(200); if (File.Exists(PortFile)) current = TryConnect(3000, ref why); }
                if (current == null) throw new ScriptError("専用Chromeにつながりません。専用Chromeが開いていたら、一度すべて閉じてからやり直してください。会社のPCでは、管理者がこの接続を禁止していることもあります。" + why);
                return current;
            }
        }

        static Cdp TryConnect(int ms, ref string why)
        {
            try
            {
                string[] l = File.ReadAllText(PortFile).Split('\n'); if (l.Length < 2) return null;
                Cdp c = new Cdp(); c.ws.Options.Proxy = null; c.ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
                using (CancellationTokenSource t = new CancellationTokenSource(ms)) c.ws.ConnectAsync(new Uri("ws://127.0.0.1:" + l[0].Trim() + l[1].Trim()), t.Token).Wait();
                c.Start(); return c;
            }
            catch (Exception e) { Exception x = e; while (x.InnerException != null) x = x.InnerException; why = "（" + x.Message + "）"; return null; }
        }

        void Start()
        {
            alive = true; Thread t = new Thread(Receive); t.IsBackground = true; t.Start();
            foreach (object o in Call(null, "SystemInfo.getProcessInfo", null).List("processInfo")) if (((JObj)o).Str("type") == "browser") ProcessId = ((JObj)o).Int("id");
            Call(null, "Target.setAutoAttach", Attach());
            Stopwatch w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 1500) { Thread.Sleep(50); lock (pages) { bool ok = pages.Count > 0; foreach (Page p in pages.Values) if (p.Worlds.Count == 0) ok = false; if (ok) break; } }
        }
        static JObj Attach() { return new JObj().Set("autoAttach", true).Set("waitForDebuggerOnStart", false).Set("flatten", true); }

        // ---- 通信 ----
        void Receive()
        {
            byte[] buf = new byte[1 << 16]; MemoryStream all = new MemoryStream();
            try
            {
                while (true)
                {
                    WebSocketReceiveResult r = ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None).Result;
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    all.Write(buf, 0, r.Count); if (!r.EndOfMessage) continue;
                    JObj m = Json.Parse(Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length)) as JObj; all.SetLength(0);
                    if (m == null) continue;
                    if (m.ContainsKey("id")) { int id = m.Int("id"); lock (done) if (wanted.Remove(id)) { done[id] = m; Monitor.PulseAll(done); } }
                    else try { On(m.Str("method"), m.Obj("params") ?? new JObj(), m.Str("sessionId")); } catch (Exception) { }
                }
            }
            catch (Exception) { }
            alive = false; lock (done) Monitor.PulseAll(done);
        }
        int Send(string session, string method, JObj p, bool wait)
        {
            int id = Interlocked.Increment(ref next); if (wait) lock (done) wanted.Add(id);
            JObj m = new JObj().Set("id", id).Set("method", method); if (p != null) m["params"] = p; if (session != null) m["sessionId"] = session;
            byte[] b = Encoding.UTF8.GetBytes(Json.Write(m, -1));
            try { lock (sendLock) ws.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, CancellationToken.None).Wait(5000); }
            catch (Exception) { alive = false; throw new ScriptError("専用Chromeとの接続が切れました。"); }
            return id;
        }
        public JObj Call(string session, string method, JObj p) { return Call(session, method, p, 10000); }
        JObj Call(string session, string method, JObj p, int ms)
        {
            int id = Send(session, method, p, true); Stopwatch w = Stopwatch.StartNew(); JObj r = null;
            lock (done)
            {
                while (!done.TryGetValue(id, out r)) { if (!alive) throw new ScriptError("専用Chromeとの接続が切れました。"); int left = ms - (int)w.ElapsedMilliseconds; if (left <= 0) { wanted.Remove(id); throw new CdpError("応答がありません: " + method); } Monitor.Wait(done, Math.Min(left, 200)); }
                done.Remove(id);
            }
            if (r.Obj("error") != null) throw new CdpError(r.Obj("error").Str("message"));
            return r.Obj("result") ?? new JObj();
        }
        /// <summary>ページが切り替わった等、やり直せば直ることが多い失敗</summary>
        public sealed class CdpError : Exception { public CdpError(string m) : base(m) { } }

        // 受信スレッドで動くので、ここでは返事を待たない
        void On(string method, JObj p, string session)
        {
            if (method == "Target.attachedToTarget")
            {
                JObj t = p.Obj("targetInfo"); string type = t.Str("type"), s = p.Str("sessionId"); if (type != "page" && type != "iframe") { return; }
                Page g = new Page(); g.Id = t.Str("targetId"); g.Session = s; g.Type = type; g.Parent = session.Length > 0 ? session : null; g.Url = t.Str("url"); lock (pages) pages[s] = g;
                Send(s, "Target.setAutoAttach", Attach(), false); Send(s, "Page.enable", null, false); Send(s, "Network.enable", null, false);
                Send(s, "Runtime.addBinding", new JObj().Set("name", "__automaSend").Set("executionContextName", World), false); Send(s, "Runtime.enable", null, false);
                return;
            }
            Page q; lock (pages) if (!pages.TryGetValue(session, out q)) { if (method == "Target.detachedFromTarget") pages.Remove(p.Str("sessionId")); return; }
            if (method == "Target.detachedFromTarget") lock (pages) pages.Remove(p.Str("sessionId"));
            else if (method == "Runtime.executionContextCreated")
            {
                JObj c = p.Obj("context"), a = c.Obj("auxData") ?? new JObj(); string frame = a.Str("frameId");
                if (a.Bool("isDefault")) Send(session, "Page.createIsolatedWorld", new JObj().Set("frameId", frame).Set("worldName", World), false);
                else if (c.Str("name") == World) { lock (pages) q.Worlds[c.Int("id")] = frame; Send(session, "Runtime.evaluate", new JObj().Set("expression", Script).Set("contextId", c.Int("id")), false); }
            }
            else if (method == "Runtime.executionContextDestroyed") lock (pages) q.Worlds.Remove(p.Int("executionContextId"));
            else if (method == "Runtime.executionContextsCleared") lock (pages) q.Worlds.Clear();
            else if (method == "Network.requestWillBeSent") { string t = p.Str("type"); if (t == "Document" || t == "Fetch" || t == "XHR") lock (pages) q.Busy.Add(p.Str("requestId")); }
            else if (method == "Network.loadingFinished" || method == "Network.loadingFailed") lock (pages) q.Busy.Remove(p.Str("requestId"));
            else if (method == "Page.frameNavigated") { JObj f = p.Obj("frame"); if (f.Str("parentId").Length == 0) { q.Url = f.Str("url"); q.Old = false; } }
            else if (method == "Runtime.bindingCalled" && p.Str("name") == "__automaSend") { Action<JObj> r = Reported; JObj m = Json.Parse(p.Str("payload")) as JObj; if (r != null && m != null) { Page t = Root(q); if (t != null) m.Set("tab", t.Id).Set("old", t.Old); r(m); } }
        }

        // ---- 探す ----
        Page Root(Page p) { lock (pages) while (p != null && p.Parent != null) { Page q; if (!pages.TryGetValue(p.Parent, out q)) return null; p = q; } return p; }
        static string Host(string u) { try { return new Uri(u).Host; } catch (UriFormatException) { return ""; } }

        /// <summary>
        /// 手がかり（dom）から要素を探す。記録したときと同じサイトのタブだけを見て、1つに決まったときだけ返す。
        /// </summary>
        public Found Find(JObj dom, out string note) { return Find(dom, false, out note); }
        /// <summary>今開いているタブを「始める前から開いていた」とする。openChrome( ) で開いたタブや、このあと動いたタブは外れる</summary>
        public void Age() { lock (pages) foreach (Page p in pages.Values) p.Old = true; }
        /// <param name="fresh">始める前から開いていたタブを使わない。古いタブの同じボタンを押さないため</param>
        public Found Find(JObj dom, bool fresh, out string note)
        {
            note = "同じサイトのタブが開いていません"; string host = Host(dom.Str("url")); bool top = dom.Bool("top"); List<Page> tabs = new List<Page>(), all;
            lock (pages) all = new List<Page>(pages.Values);
            int old = 0; foreach (Page p in all) if (p.Type == "page" && (host.Length == 0 || !top || Host(p.Url) == host)) { if (fresh && p.Old) old++; else tabs.Add(p); }
            if (old > 0 && tabs.Count == 0) note = "同じサイトのタブは前から開いていたものだけなので、使いませんでした。openChrome( ) で開いてください";
            string want = dom.Str("url").Split('?')[0]; Page last = Last == null ? null : Root(Last);
            tabs.Sort(delegate(Page a, Page b) { return Rank(b, last, want).CompareTo(Rank(a, last, want)); });
            string arg = Json.Write(dom.List("find"), -1);
            foreach (Page tab in tabs)
            {
                List<Found> one = new List<Found>(); string n2 = "";
                foreach (Page p in all)
                {
                    if (Root(p) != tab) continue;
                    KeyValuePair<int, string>[] worlds; lock (pages) worlds = new List<KeyValuePair<int, string>>(p.Worlds).ToArray();
                    foreach (KeyValuePair<int, string> w in worlds)
                    {
                        bool isTop = p.Type == "page" && w.Value == p.Id; if (isTop != top) continue;
                        try
                        {
                            // 結果の要素は、同じ文書の中に覚えさせておき、参照だけ受け取る
                            JObj r = Eval(p, w.Key, "(()=>{if(!window.__at)return {state:'none',note:'読み込み中です'};" + (top ? "" : "if(!" + Quote(dom.Str("url")) + ".startsWith(location.origin))return {state:'none',note:''};") + "const r=__at.find(" + arg + ");window.__hit=r.el;return {state:r.state,note:r.note||'',used:r.used||''}})()", true);
                            JObj v = r.Obj("value"); if (v == null) continue; string st = v.Str("state");
                            if (st == "many") { note = v.Str("note"); return null; }
                            if (st == "none") { if (v.Str("note").Length > 0) n2 = v.Str("note"); continue; }
                            Found f = new Found(); f.Page = p; f.Used = v.Str("used"); f.ObjectId = Eval(p, w.Key, "window.__hit", false).Str("objectId"); if (f.ObjectId.Length > 0) one.Add(f);
                        }
                        catch (CdpError) { n2 = "ページを読み込み中です"; }
                    }
                }
                if (one.Count == 1) { note = ""; return one[0]; }
                if (one.Count > 1) { note = one.Count + " 個のフレームに当てはまる要素があります"; return null; }
                if (n2.Length > 0) note = n2;
            }
            return null;
        }
        static int Rank(Page p, Page last, string want) { return (p == last ? 2 : 0) + (p.Url.Split('?')[0] == want ? 3 : 0); }
        static string Quote(string s) { return Json.Write(s, -1); }

        JObj Eval(Page p, int ctx, string js, bool value)
        {
            JObj r = Call(p.Session, "Runtime.evaluate", new JObj().Set("expression", js).Set("contextId", ctx).Set("returnByValue", value));
            if (r.Obj("exceptionDetails") != null) throw new CdpError(r.Obj("exceptionDetails").Str("text")); return r.Obj("result") ?? new JObj();
        }
        /// <summary>要素に対して関数を呼び、文字列で受け取る</summary>
        string On(Found f, string fn, params object[] args)
        {
            List<object> a = new List<object>(); foreach (object o in args) a.Add(new JObj().Set("value", o));
            JObj r = Call(f.Page.Session, "Runtime.callFunctionOn", new JObj().Set("objectId", f.ObjectId).Set("functionDeclaration", fn).Set("arguments", a).Set("returnByValue", true));
            if (r.Obj("exceptionDetails") != null) throw new CdpError(r.Obj("exceptionDetails").Str("text"));
            return (r.Obj("result") ?? new JObj()).Str("value");
        }

        // ---- 操作 ----
        Stopwatch clicked; Page clickedOn;
        /// <summary>
        /// 直前のクリックで始まった通信が終わり、画面が落ち着くまで待つ（最大5秒）。
        /// 切り替え中に次を押すと、無視されたり打ち消されたりするため。
        /// </summary>
        public void Settle(Action check)
        {
            if (clicked == null) return; Page r = clickedOn; int quiet = 0;
            while (clicked.ElapsedMilliseconds < 5000)
            {
                check(); int n; lock (pages) { if (!pages.ContainsValue(r)) break; n = r.Busy.Count; }
                quiet = n == 0 ? quiet + 1 : 0; if (clicked.ElapsedMilliseconds > 150 && quiet >= 4) break; Thread.Sleep(30);
            }
            clicked = null;
        }
        /// <summary>見える所までスクロールし、今押せる状態かを確かめて、タブの中での座標を返す。押せない理由があれば why に入る</summary>
        public double[] Aim(Found f, int dx, int dy, out string why)
        {
            Page root = Root(f.Page); if (root == null) throw new CdpError("タブが閉じられました"); if (Last == null || Root(Last) != root) Call(root.Session, "Page.bringToFront", null);
            Call(f.Page.Session, "DOM.scrollIntoViewIfNeeded", new JObj().Set("objectId", f.ObjectId));
            why = On(f, "function(x,y){return __at.ready(this,x,y)}", dx, dy); if (why.Length > 0) return null;
            List<object> q = Call(f.Page.Session, "DOM.getContentQuads", new JObj().Set("objectId", f.ObjectId)).List("quads"); if (q.Count == 0) { why = "要素に大きさがありません"; return null; }
            List<object> c = (List<object>)q[0]; double x = 0, y = 0; for (int i = 0; i < 8; i += 2) { x += (double)c[i] / 4; y += (double)c[i + 1] / 4; }
            // 別サイトの枠（iframe）の中なら、枠の位置を足す
            for (Page p = f.Page; p.Parent != null;)
            {
                Page up; lock (pages) if (!pages.TryGetValue(p.Parent, out up)) throw new CdpError("枠が閉じられました");
                JObj o = Call(up.Session, "DOM.getFrameOwner", new JObj().Set("frameId", p.Id)); List<object> b = Call(up.Session, "DOM.getBoxModel", new JObj().Set("backendNodeId", o.Int("backendNodeId"))).Obj("model").List("content");
                x += (double)b[0]; y += (double)b[1]; p = up;
            }
            return new double[] { x + dx, y + dy };
        }
        public void Mouse(Found f, double[] at, string button, int count, int mods, bool press)
        {
            string s = Root(f.Page).Session; Last = f.Page; LastX = at[0]; LastY = at[1];
            JObj m = new JObj().Set("x", at[0]).Set("y", at[1]).Set("modifiers", mods); Call(s, "Input.dispatchMouseEvent", new JObj().Set("type", "mouseMoved").Set("x", at[0]).Set("y", at[1]).Set("modifiers", mods));
            if (!press) return;
            Page root = Root(f.Page); lock (pages) root.Busy.Clear(); clickedOn = root; clicked = Stopwatch.StartNew(); // 前からある通信（常時接続など）は数えない
            for (int i = 1; i <= count; i++) foreach (string t in new string[] { "mousePressed", "mouseReleased" })
                {
                    m["type"] = t; m["button"] = button; m.Set("clickCount", i);
                    try { Call(s, "Input.dispatchMouseEvent", m, 4000); } catch (CdpError) { if (t == "mousePressed") throw; } // 押した結果ページが消えたり、確認窓が開いたりすると返事が来ない
                }
        }
        public void Wheel(int notches) { Page r = Root(Last); if (r == null) return; Call(r.Session, "Input.dispatchMouseEvent", new JObj().Set("type", "mouseWheel").Set("x", LastX).Set("y", LastY).Set("deltaX", 0).Set("deltaY", -notches * 100)); }
        public string Select(Found f, string text) { Last = f.Page; return On(f, "function(t){return __at.select(this,t)}", text); }
        public void Mark(Found f, int ms) { On(f, "function(t){__at.mark(this,t);return ''}", ms); }

        static readonly Dictionary<char, object[]> Keys = new Dictionary<char, object[]> {
            { '\n', new object[] { "Enter", 13, "\r" } }, { '\t', new object[] { "Tab", 9, "" } }, { '\u001b', new object[] { "Escape", 27, "" } }, { '\b', new object[] { "Backspace", 8, "" } }, { '\u007f', new object[] { "Delete", 46, "" } },
            { '\ue000', new object[] { "ArrowUp", 38, "" } }, { '\ue001', new object[] { "ArrowRight", 39, "" } }, { '\ue002', new object[] { "ArrowDown", 40, "" } }, { '\ue003', new object[] { "ArrowLeft", 37, "" } },
            { '\ue004', new object[] { "PageUp", 33, "" } }, { '\ue005', new object[] { "PageDown", 34, "" } }, { '\ue006', new object[] { "End", 35, "" } }, { '\ue007', new object[] { "Home", 36, "" } } };
        /// <summary>直前に操作したタブへ文字を送る。窓が隠れていても届く</summary>
        public void Type(string text, int mods, Action check)
        {
            Page r = Root(Last); if (r == null) throw new ScriptError("入力先のタブが閉じられました。"); string s = r.Session;
            foreach (char c in text.Replace("\r\n", "\n"))
            {
                check(); object[] k; string key; int code; string put;
                if (Keys.TryGetValue(c, out k)) { key = (string)k[0]; code = (int)k[1]; put = (string)k[2]; }
                else if (c >= '\ue011' && c <= '\ue01c') { key = "F" + (c - '\ue010'); code = 111 + (c - '\ue010'); put = ""; }
                else if (c > 126 || c < 32) { Call(s, "Input.insertText", new JObj().Set("text", c.ToString())); continue; }
                else { key = c.ToString(); code = char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : 0; put = key; }
                if ((mods & 7) != 0) put = ""; // Ctrl+A などは文字を入れない
                JObj m = new JObj().Set("type", put.Length > 0 ? "keyDown" : "rawKeyDown").Set("key", key).Set("windowsVirtualKeyCode", code).Set("modifiers", mods); if (put.Length > 0) m.Set("text", put);
                if (mods == 2 && c == 'a') m["commands"] = new List<object> { "selectAll" };
                Call(s, "Input.dispatchKeyEvent", m); Call(s, "Input.dispatchKeyEvent", new JObj().Set("type", "keyUp").Set("key", key).Set("windowsVirtualKeyCode", code).Set("modifiers", mods));
            }
        }
        public void Insert(string text) { Page r = Root(Last); if (r == null) throw new ScriptError("入力先のタブが閉じられました。"); Call(r.Session, "Input.insertText", new JObj().Set("text", text)); }

        public string Text(Found f) { return On(f, "function(){const t=this.localName;return t==='input'&&(this.type==='checkbox'||this.type==='radio')?(this.checked?'on':'off'):t==='select'?(this.selectedOptions[0]?this.selectedOptions[0].text.trim():''):'value' in this&&(t==='input'||t==='textarea')?this.value:(this.innerText||this.textContent||'').trim()}"); }
        /// <summary>今のページで式を動かし、結果をJSONの文字列で返す</summary>
        public string Js(string code)
        {
            Page p = Last == null ? null : Root(Last); if (p == null) throw new ScriptError("どのページか決まりません。先に openChrome( ) で開いてください。");
            JObj r = Call(p.Session, "Runtime.evaluate", new JObj().Set("expression", code).Set("returnByValue", true).Set("awaitPromise", true).Set("replMode", true)), x = r.Obj("exceptionDetails");
            if (x != null) { JObj ex = x.Obj("exception"); throw new CdpError(ex != null && ex.Str("description").Length > 0 ? ex.Str("description").Split('\n')[0] : x.Str("text")); }
            JObj v = r.Obj("result"); return v != null && v.ContainsKey("value") ? Json.Write(v["value"], -1) : "null";
        }
        public string Title() { return Call(Root(Last).Session, "Runtime.evaluate", new JObj().Set("expression", "document.title").Set("returnByValue", true)).Obj("result").Str("value"); }
        public void Blank() { Call(Root(Last).Session, "Page.navigate", new JObj().Set("url", "about:blank")); }

        /// <summary>そのURLのタブを前に出す。無ければ開く</summary>
        public void Open(string url, Action check)
        {
            Page hit = null, blank = null; lock (pages) foreach (Page p in pages.Values) { if (p.Type != "page") continue; if (p.Url.Split('#')[0] == url.Split('#')[0]) hit = p; if (p.Url == "about:blank") blank = p; }
            // 前に読み込めなかったタブは、同じURLでも中身がエラー画面なので、開き直す
            if (hit != null) try { if (Call(hit.Session, "Runtime.evaluate", new JObj().Set("expression", "location.href").Set("returnByValue", true)).Obj("result").Str("value").StartsWith("chrome-error:")) { blank = hit; hit = null; } } catch (CdpError) { }
            if (hit == null)
            {
                if (blank != null) hit = blank;
                else
                {
                    string id = Call(null, "Target.createTarget", new JObj().Set("url", "about:blank")).Str("targetId"); Stopwatch w = Stopwatch.StartNew();
                    while (hit == null && w.ElapsedMilliseconds < 5000) { check(); Thread.Sleep(50); lock (pages) foreach (Page p in pages.Values) if (p.Id == id) hit = p; }
                    if (hit == null) throw new ScriptError("タブを開けませんでした: " + url);
                }
                string e = Call(hit.Session, "Page.navigate", new JObj().Set("url", url), 30000).Str("errorText"); if (e.Length > 0) throw new ScriptError("ページを開けません: " + url + "（" + e + "）");
            }
            hit.Old = false; Call(hit.Session, "Page.bringToFront", null); Last = hit; Stopwatch t = Stopwatch.StartNew();
            while (t.ElapsedMilliseconds < 20000)
            {
                check(); Thread.Sleep(80);
                try { if (Call(hit.Session, "Runtime.evaluate", new JObj().Set("expression", "document.readyState").Set("returnByValue", true)).Obj("result").Str("value") == "complete") return; } catch (CdpError) { }
            }
        }
    }
}
