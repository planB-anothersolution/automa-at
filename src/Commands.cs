using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;

namespace AutomaAt
{
    /// <summary>
    /// 一覧に出すコマンド1つ。Code の中の {img} は撮る前の画像、{t:文字} {s:秒} {c:回数} は入れたあとに直す場所
    /// </summary>
    internal sealed class Cmd
    {
        public string Group, Icon, Name, Help, Code; public string[] Words;
        public bool Block { get { return Code.IndexOf("pass", StringComparison.Ordinal) >= 0; } }
        Cmd(string g, string i, string n, string w, string h, string c) { Group = g; Icon = i; Name = n; Words = w.Split(' '); Help = h; Code = c; }

        public static readonly string[] Groups = { "操作", "待つ", "分岐・繰り返し", "知らせる・止める", "データ", "Excel", "ブラウザ", "アプリ・窓" };
        public static Color Hue(string g) { int i = Array.IndexOf(Groups, g); return new Color[] { Ui.Blue, Ui.Amber, Ui.Green, Ui.Red, Ui.Green, Ui.Green, Ui.Blue, Ui.Amber }[i]; }

        public static readonly List<Cmd> All = new List<Cmd>
        {
            new Cmd("操作", "click", "クリック", "クリック 押す 押して クリックする", "目印の場所を1回押します。", "click({img})"),
            new Cmd("操作", "click2", "ダブルクリック", "ダブルクリック 2回押す", "目印の場所を続けて2回押します。", "doubleClick({img})"),
            new Cmd("操作", "menu", "右クリック", "右クリック 右ボタン", "目印の場所を右ボタンで押します。", "rightClick({img})"),
            new Cmd("操作", "text", "文字を入力", "文字を入力 入力 打つ 書く タイプ", "今カーソルがある場所へ文字を入れます。パスワードは書かず、「文字を聞く」の伏せ字を使ってください。", "paste({t:文字})"),
            new Cmd("操作", "text", "場所を押して入力", "場所を押して入力 欄に入力 場所に入力", "目印の場所を押してから、文字を入れます。", "paste({img}, {t:文字})"),
            new Cmd("操作", "key", "キーを押す", "キーを押す エンター Enter キー タブキー", "Key.ENTER、Key.TAB、Key.ESC、Key.DOWN、Key.F5 などを押します。", "type(Key.ENTER)"),
            new Cmd("操作", "key", "ショートカットキー", "ショートカット コントロール Ctrl 同時に押す", "Ctrlなどと一緒にキーを押します。例は Ctrl+S（保存）です。", "type({t:s}, Key.CTRL)"),
            new Cmd("操作", "list", "選択欄から選ぶ", "選択欄 プルダウン 選択肢 リストから", "専用Chromeの選択欄から、書いた文字の選択肢を選びます。", "select({img}, {t:選択肢})"),
            new Cmd("操作", "drag", "ドラッグ", "ドラッグ ドラッグアンドドロップ 運ぶ", "1つ目の場所から2つ目の場所へ運びます。", "dragDrop({img}, {img})"),
            new Cmd("操作", "wheel", "ホイールを回す", "ホイール スクロール 下へ送る", "画面を送ります。上へは WHEEL_UP です。", "wheel(WHEEL_DOWN, {c:3})"),
            new Cmd("操作", "hover", "マウスを乗せる", "マウスを乗せる 乗せる ホバー", "押さずに、マウスだけ乗せます。", "hover({img})"),

            new Cmd("待つ", "clock", "秒数を待つ", "秒数を待つ 待つ 待って 待機 ウェイト スリープ", "決まった秒数だけ待ちます。できるだけ「現れるまで待つ」を使うほうが、速くて確実です。", "sleep({s:1})"),
            new Cmd("待つ", "eye", "現れるまで待つ", "現れるまで待つ 現れるまで 出るまで 表示されるまで", "目印が出たらすぐ次へ進みます。時間内に出なければエラーです。", "wait({img}, {s:10})"),
            new Cmd("待つ", "eyeoff", "消えるまで待つ", "消えるまで待つ 消えるまで なくなるまで", "「読み込み中」などが消えるのを待ちます。", "if not waitVanish({img}, {s:30}):\n    fail(\"時間内に消えませんでした\")"),

            new Cmd("分岐・繰り返し", "branch", "もし画像があれば", "もし画像 画像があれば 目印があれば 出ていれば 分岐", "目印が出ているかどうかで、することを変えます。", "if exists({img}, {s:3}):\n    pass  # あるとき\nelse:\n    pass  # ないとき"),
            new Cmd("分岐・繰り返し", "branch", "もし値が同じなら", "もし値 値が同じ 同じなら 条件分岐 条件 もし", "変数の中身で、することを変えます。== は同じ、!= は違う、in は含む。", "if value == {t:値}:\n    pass  # 同じとき\nelse:\n    pass  # 違うとき"),
            new Cmd("分岐・繰り返し", "branch", "もしページに文字があれば", "もしページ ページに文字 文字があれば", "専用Chromeのページに、その文字があるかで分けます。", "if {t:文字} in pageText():\n    pass  # あるとき\nelse:\n    pass  # ないとき"),
            new Cmd("分岐・繰り返し", "loop", "回数を決めて繰り返す", "回数を決めて 繰り返す 繰り返し 回繰り返す ループ", "i には 0, 1, 2… と回数が入ります。", "for i in range({c:3}):\n    pass  # 繰り返すこと"),
            new Cmd("分岐・繰り返し", "loop", "CSVの行ごとに繰り返す", "CSVの行ごと 行ごと CSVを繰り返す 一覧を繰り返す 表の行", "1行ずつ同じことをします。row[\"列名\"] で中身を使えます。Excelで作ったCSVも読めます。", "for row in readCsv({t:一覧.csv}):\n    pass  # row[\"列名\"] で、その行の値を使う"),
            new Cmd("分岐・繰り返し", "loop", "画像がある間、繰り返す", "画像がある間 ある間 次へがある間 間繰り返す", "「次へ」ボタンがなくなるまで、のような繰り返しです。止まらなくならないよう、上限つきです。", "for i in range({c:50}):  # 多くてもこの回数まで\n    if not exists({img}, 2):\n        break\n    pass  # 繰り返すこと"),
            new Cmd("分岐・繰り返し", "exit", "繰り返しを抜ける", "繰り返しを抜ける 抜ける ループを抜ける ブレイク", "いちばん内側の繰り返しを終わります。", "break"),
            new Cmd("分岐・繰り返し", "next", "次の回へ進む", "次の回 次の行へ 飛ばす スキップ", "残りを飛ばして、次の回へ進みます。", "continue"),
            new Cmd("分岐・繰り返し", "shield", "エラーに備える", "エラーに備える エラー処理 エラーが起きたら 失敗したら", "途中でエラーが起きても止まらず、「エラーのとき」へ進みます。", "try:\n    pass  # 試すこと\nexcept Exception as e:\n    log(\"エラー: %s\" % e)  # エラーのとき"),
            new Cmd("分岐・繰り返し", "box", "手順をまとめる", "手順をまとめる サブルーチン 関数 まとめる", "何度も使う手順に名前を付けます。name() と書くと動きます。", "def name():\n    pass  # まとめること"),
            new Cmd("分岐・繰り返し", "call", "別の .at を呼ぶ", "別のat 別の 呼ぶ 呼び出す", "となりにある別の .at を動かし、終わったら続きへ戻ります。", "runAt({t:別の名前})"),

            new Cmd("知らせる・止める", "info", "お知らせを出して止まる", "お知らせ ポップアップ メッセージ 表示 知らせる 一時停止", "窓を出して、OKが押されるまで待ちます。", "popup({t:確認してください})"),
            new Cmd("知らせる・止める", "ask", "はい・いいえで聞く", "はいいいえ はい・いいえ 確認 聞く 続けるか", "答えによって、することを変えます。", "if confirm({t:続けますか？}):\n    pass  # はい\nelse:\n    pass  # いいえ"),
            new Cmd("知らせる・止める", "edit", "文字を聞く", "文字を聞く 入力してもらう 入力ダイアログ 値を聞く", "実行中に文字を入れてもらいます。パスワードなら ask(\"…\", secret=True) で伏せ字になります。", "value = ask({t:値を入れてください})"),
            new Cmd("知らせる・止める", "list", "選んでもらう", "選んでもらう 選択してもらう 選択肢を出す", "いくつかの中から1つ選んでもらいます。", "value = choose({t:どれにしますか？}, [\"A\", \"B\", \"C\"])"),
            new Cmd("知らせる・止める", "log", "ログに書く", "ログに書く ログ 記録に残す", "下のログに1行書きます。", "log({t:ここまで来ました})"),
            new Cmd("知らせる・止める", "check", "ここで終わる", "ここで終わる 終了 終わる 正常終了", "残りを動かさずに、正常に終わります。", "exit()"),
            new Cmd("知らせる・止める", "stop", "中断する", "中断 途中で止める やめる", "理由をログに書いて止まります（終了コード3）。", "stop({t:理由})"),
            new Cmd("知らせる・止める", "warn", "エラーにする", "エラーにする わざとエラー 失敗にする", "わざとエラーにします。「エラーに備える」と組み合わせて使います。", "fail({t:理由})"),

            new Cmd("データ", "equal", "変数に入れる", "変数に入れる 変数 値を入れる 代入", "名前を付けて、値を覚えておきます。", "value = {t:値}"),
            new Cmd("データ", "extract", "画面の文字を取り出す", "画面の文字 文字を取り出す 取り出す 値を取得 読み取る", "目印の場所の文字を取り出します。専用Chromeの要素や、文字を公開しているアプリで使えます。", "value = getText({img})"),
            new Cmd("データ", "table", "CSVに1行追加", "CSVに追加 1行追加 CSVに書く 結果を書く", "ファイルがなければ作ります。Excelで開けます。", "appendCsv({t:結果.csv}, [\"日時\", \"結果\"], [now(), \"OK\"])"),
            new Cmd("データ", "table", "CSVを読む", "CSVを読む CSV読み込み", "全部の行をまとめて読みます。rows[0][\"列名\"] のように使います。", "rows = readCsv({t:一覧.csv})"),
            new Cmd("データ", "file", "ファイルを読む", "ファイルを読む テキストを読む", "文字のファイルを丸ごと読みます。", "value = readText({t:メモ.txt})"),
            new Cmd("データ", "file", "ファイルに書く", "ファイルに書く テキストを書く 保存する", "文字のファイルに書きます。続きに足すなら append=True を付けます。", "writeText({t:メモ.txt}, value)"),
            new Cmd("データ", "file", "JSONに保存", "JSON ジェイソン", "データの形のまま保存します。", "writeJson({t:データ.json}, value)"),
            new Cmd("データ", "copy", "クリップボードから取る", "クリップボードから コピーした文字", "コピーされている文字を取り出します。", "value = getClipboard()"),
            new Cmd("データ", "copy", "クリップボードに入れる", "クリップボードに コピーする", "文字をコピーした状態にします。", "setClipboard({t:文字})"),
            new Cmd("データ", "camera", "スクリーンショット", "スクリーンショット スクショ 画面を保存 証跡", "画面全体を、日時つきの名前で「結果」フォルダに残します。", "screenshot(\"結果/画面_\" + now(\"%Y%m%d_%H%M%S\") + \".png\")"),
            new Cmd("データ", "calendar", "今の日時", "今の日時 日付 日時 今日 時刻", "形は %Y=年 %m=月 %d=日 %H=時 %M=分 %S=秒 で決められます。", "value = now(\"%Y/%m/%d\")"),

            new Cmd("Excel", "table", "Excelを開く", "Excelを開く エクセルを開く ブックを開く", "このあと book で読み書きします。画面には出ません。見せるなら show=True、なければ作るなら create=True を付けます。", "book = openExcel({t:一覧.xlsx})"),
            new Cmd("Excel", "loop", "Excelの行ごとに繰り返す", "Excelの行ごと エクセルの行ごと Excelを繰り返す エクセルを繰り返す シートの行", "先に「Excelを開く」を入れます。1行目を見出しとして、row[\"列名\"] で中身を使えます。", "for row in book.rows():\n    pass  # row[\"列名\"] で、その行の値を使う"),
            new Cmd("Excel", "edit", "その行に書く", "その行に書く Excelの行に書く エクセルの行に書く 行に書き込む 結果を書き込む 済を書く", "「Excelの行ごとに繰り返す」の中で使います。その行の、書いた列名の欄に入れます。", "book.set(row, {t:結果}, \"済\")"),
            new Cmd("Excel", "extract", "セルを読む", "セルを読む セルの値 エクセルを読む Excelを読む", "B2 のように場所を書きます。別のシートなら book.get(\"シート名\", \"B2\") です。", "value = book.get({t:B2})"),
            new Cmd("Excel", "edit", "セルに書く", "セルに書く セルに入れる エクセルに書く Excelに書く", "B2 のように場所を書きます。001 や =… は、文字のまま入ります。", "book.set({t:B2}, value)"),
            new Cmd("Excel", "table", "Excelに1行追加", "Excelに追加 エクセルに追加 Excelに1行 エクセルに1行", "表のいちばん下に足します。列名は、シートの見出しに合わせます。", "book.add([\"日時\", \"結果\"], [now(), \"OK\"])"),
            new Cmd("Excel", "call", "マクロを動かす", "マクロを動かす マクロを実行 Excelのマクロ エクセルのマクロ VBA", "openExcel(\"…\", macro=True) で開いたブックのマクロを動かします。", "book.runMacro({t:マクロ名})"),
            new Cmd("Excel", "file", "Excelを保存する", "Excelを保存 エクセルを保存 ブックを保存 上書き保存", "入れ忘れると、書いた内容は残りません。別の名前にするなら book.save(\"控え.xlsx\") です。", "book.save()"),
            new Cmd("Excel", "close", "Excelを閉じる", "Excelを閉じる エクセルを閉じる ブックを閉じる", "シナリオが終わると自動で閉じるので、途中で閉じたいときだけ使います。", "book.close()"),

            new Cmd("ブラウザ", "web", "ページを開く", "ページを開く サイトを開く URLを開く ブラウザを開く", "専用Chromeで開き、読み込みを待ちます。", "openChrome({t:https://})"),
            new Cmd("ブラウザ", "text", "ページの文字を全部取る", "ページの文字を全部 ページ全体 本文", "今のページに見えている文字を、まとめて取り出します。", "value = pageText()"),
            new Cmd("ブラウザ", "link", "ページのURLを取る", "URLを取る アドレスを取る", "今のページのURLを取り出します。", "value = pageUrl()"),
            new Cmd("ブラウザ", "code", "JavaScriptを動かす", "JavaScript ジャバスクリプト スクリプト", "今のページの中で動かし、結果を受け取ります。", "value = runJs({t:document.title})"),

            new Cmd("アプリ・窓", "app", "アプリやファイルを開く", "アプリを開く ファイルを開く 起動 立ち上げる 開く", "アプリ名、ファイル、フォルダを開きます。", "openApp({t:notepad.exe})"),
            new Cmd("アプリ・窓", "window", "窓を前に出す", "窓を前に 前に出す ウィンドウを前 切り替える", "題名にその文字を含む窓を手前に出します。開くまで待ちます。", "focusWindow({t:メモ帳}, {s:10})"),
            new Cmd("アプリ・窓", "branch", "もし窓が開いていれば", "もし窓 窓が開いて 窓があれば ウィンドウがあれば", "窓があるかどうかで、することを変えます。", "if windowExists({t:メモ帳}):\n    pass  # 開いているとき\nelse:\n    pass  # 開いていないとき"),
            new Cmd("アプリ・窓", "close", "窓を閉じる", "窓を閉じる ウィンドウを閉じる アプリを閉じる", "×ボタンを押したのと同じように閉じます。保存の確認が出ることがあります。", "closeWindow({t:メモ帳})")
        };

        /// <summary>入れる行を作る。直す場所は \u0001…\u0002 で挟んで返す</summary>
        public string[] Lines(Func<string> image, Phrase p)
        {
            bool text = false, sec = false, num = false;
            string s = Regex.Replace(Code, @"\{img\}|\{([tsc]):([^}]*)\}", delegate(Match m)
            {
                if (m.Value == "{img}") return "\"" + image() + "\""; string k = m.Groups[1].Value, v = m.Groups[2].Value;
                if (k == "t") { string w = !text && p != null && p.Text != null ? p.Text : v; bool first = !text; text = true; string q = Recorder.Quote(w); return first ? "\"\u0001" + q.Substring(1, q.Length - 2) + "\u0002\"" : q; }
                if (k == "s") { string w = !sec && p != null && p.Seconds != null ? p.Seconds : v; sec = true; return "\u0003" + w + "\u0004"; }
                { string w = !num && p != null && p.Count != null ? p.Count : v; num = true; return "\u0003" + w + "\u0004"; }
            });
            // 文字がなければ、数を直す場所にする
            if (!text) { int a = s.IndexOf('\u0003'); if (a >= 0) { int b = s.IndexOf('\u0004', a); s = s.Substring(0, a) + "\u0001" + s.Substring(a + 1, b - a - 1) + "\u0002" + s.Substring(b + 1); } }
            return s.Replace("\u0003", "").Replace("\u0004", "").Split('\n');
        }

        /// <summary>言葉に合うものを、よく合う順に返す</summary>
        public static List<Cmd> Search(string words)
        {
            string q = Phrase.Flat(words); List<KeyValuePair<double, Cmd>> hit = new List<KeyValuePair<double, Cmd>>(); int n = 0;
            foreach (Cmd c in All)
            {
                double best = 0; n++; foreach (string w in c.Words) { string x = Phrase.Flat(w); if (q.IndexOf(x, StringComparison.Ordinal) >= 0) best = Math.Max(best, x.Length * 10); else if (x.IndexOf(q, StringComparison.Ordinal) >= 0) best = Math.Max(best, q.Length * 10 - x.Length * 0.1); }
                string name = Phrase.Flat(c.Name), code = c.Code.ToLowerInvariant(); if (name == q) best += 100; else if (name.IndexOf(q, StringComparison.Ordinal) >= 0) best = Math.Max(best, q.Length * 10); if (best == 0 && q.Length >= 2 && code.IndexOf(q, StringComparison.Ordinal) >= 0) best = 1;
                if (best > 0) hit.Add(new KeyValuePair<double, Cmd>(best - n * 0.001, c));
            }
            hit.Sort(delegate(KeyValuePair<double, Cmd> a, KeyValuePair<double, Cmd> b) { return b.Key.CompareTo(a.Key); }); return hit.ConvertAll(delegate(KeyValuePair<double, Cmd> k) { return k.Value; });
        }
    }

    /// <summary>「3行目の下に5秒待つを入れて」のような決まった言い方を読む</summary>
    internal sealed class Phrase
    {
        public int Line; public bool Above, First, Last; public string Seconds, Count, Text, Rest = "";
        public bool HasPlace { get { return Line > 0 || First || Last; } }
        public static string Flat(string s) { return s.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Replace(" ", "").Replace("・", "").Replace("。", "").Replace("、", ""); }

        static string Num(string s)
        {
            int v; if (int.TryParse(s, out v)) return v.ToString(); const string d = "〇一二三四五六七八九"; int sum = 0, cur = 0;
            foreach (char c in s) { int i = d.IndexOf(c); if (i >= 0) cur = cur * 10 + i; else if (c == '十') { sum += (cur == 0 ? 1 : cur) * 10; cur = 0; } else if (c == '百') { sum += (cur == 0 ? 1 : cur) * 100; cur = 0; } }
            return (sum + cur).ToString();
        }
        const string N = @"(\d+(?:\.\d+)?|[〇一二三四五六七八九十百]+)";
        public static Phrase Parse(string s)
        {
            Phrase p = new Phrase(); s = s.Trim().Normalize(NormalizationForm.FormKC).TrimEnd('。', '.', '、');
            Match q = Regex.Match(s, "[「『\"“](.+?)[」』\"”]"); if (q.Success) { p.Text = q.Groups[1].Value; s = s.Remove(q.Index, q.Length); }
            Match m = Regex.Match(s, N + @"\s*行目?(?:の|に)?\s*(上|前|手前|下|次|後ろ|後|あと)?(?:の行)?(?:に|へ)?"); if (m.Success && m.Value.IndexOf("行目", StringComparison.Ordinal) >= 0) { p.Line = int.Parse(Num(m.Groups[1].Value)); string w = m.Groups[2].Value; p.Above = w == "上" || w == "前" || w == "手前"; s = s.Remove(m.Index, m.Length); }
            else if ((m = Regex.Match(s, "(一番|いちばん)?(最初|先頭|一番上)(に|へ)")).Success) { p.First = true; s = s.Remove(m.Index, m.Length); }
            else if ((m = Regex.Match(s, "(一番|いちばん)?(最後|末尾|一番下)(に|へ)")).Success) { p.Last = true; s = s.Remove(m.Index, m.Length); }
            else if ((m = Regex.Match(s, "^(ここ|この下|今の行)(に|へ)")).Success) s = s.Remove(m.Index, m.Length);
            s = Regex.Replace(s, "(を|の)?(コマンドを?|命令を?)?(入れて|いれて|追加して|挿入して|入れる|追加|挿入)(ください|下さい)?$", "");
            if ((m = Regex.Match(s, N + @"\s*秒(間)?")).Success) { p.Seconds = m.Groups[1].Value.IndexOf('.') >= 0 ? m.Groups[1].Value : Num(m.Groups[1].Value); s = s.Remove(m.Index, m.Length); }
            if ((m = Regex.Match(s, N + @"\s*回")).Success) { p.Count = Num(m.Groups[1].Value); s = s.Remove(m.Index, m.Length); }
            if (p.Text == null && (m = Regex.Match(s, "^(.+?)(と|って|を)(ポップアップ|表示|お知らせ|知らせ|ログ|入力|書)")).Success && !Regex.IsMatch(m.Groups[1].Value, "^(文字|値|結果|画面|メッセージ|ファイル|テキスト|エラー|場所.*|欄.*)$")) { p.Text = m.Groups[1].Value.Trim(); s = s.Substring(m.Groups[2].Index + m.Groups[2].Length); }
            p.Rest = s.Trim(); return p;
        }
    }
}
