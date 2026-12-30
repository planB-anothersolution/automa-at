# オートマ（automa-at） v0.5.0

画面の画像を見つけて、代わりに押す。略してエイティー（AT）。画像を目印にする自動操作アプリ（C# / .NET Framework 4.8）。
Python・Java・Visual Studioは不要です。

## 使い始め

1. ZIPを右クリック →「プロパティ」→「許可する」にチェックしてから展開
2. `build.bat` をダブルクリック（Windows標準の csc.exe でビルド）
3. `bin\automa-at.exe` を起動し、「自己診断」を押す
4. 「開く」で `○○.at` フォルダの中の `.py` を選ぶ
5. コードの中の `[撮る]○○.png` をクリックして画像を採取し、「▶ 実行」

実行中に止めるには **Shift+Alt+C**。

コマンドから: `bin\automa-atc.exe -r C:\path\01_click_wait.at`
終了コード: 0=正常 / 1=失敗 / 2=使い方の誤り / 3=中断。`exit(n)` の値はそのまま返します。

## 画像の編集

- コードの中の画像をクリックすると、押す位置と一致のきびしさを変えられる
- 「今の画面で試す」で、実際の画面で何か所見つかるかと、押す位置の周りを確認できる
- 変更は `.similar(0.85).targetOffset(10, 0)` としてコードに書き戻る（ファイルの中身は普通のPython）
- 一覧の画像を右クリックすると名前を変えられる。コードの中の名前も一緒に変わる
- 「画像の整理」で、使っていない画像をまとめてごみ箱へ移せる
- 「画像表示」を切ると、すべて文字で表示する

## 記録

- 「◉ 記録」を押して、いつもどおりクリックすると、目印の画像とコードが自動でできる
- 記録できるもの: クリック、ダブルクリック、右クリック、ドラッグ、ホイール
- 目印には、マウスを乗せる前の見た目を使う。再生時に目印の上へマウスが乗っていたら、脇へどけて探し直す
- 画像の名前は、ボタンやリンクの名前から自動で付ける（分からないときは `rec01.png` のような連番）
- 文字と Enter / Tab / Esc は、右下のパネルから入れる。キーボードの監視はしていない
- 入れた文字はコードにそのまま残るので、パスワードは入れないこと
- 「■ 記録を終わる」か Shift+Alt+C で終了し、カーソルのある行の次に書き込まれる

## 使える命令

- 探す: `find` `findAll` `exists` `wait` `waitVanish`
- 操作: `click` `doubleClick` `rightClick` `hover` `dragDrop` `wheel` `type` `paste` `keyDown` `keyUp`
- 画像の条件: `Pattern("a.png").similar(0.85).targetOffset(10, 0)`
- 範囲: `Region(x,y,w,h)` `Screen(0)`、`.right(n)` `.left(n)` `.above(n)` `.below(n)` `.nearby(n)`
- その他: `highlight` `getScore` `popup` `sleep` `exit` `Settings.MinSimilarity` `setAutoWaitTimeout(秒)`

文法は IronPython 3.4（Python 3.4相当＋f-string）。`json` などの標準ライブラリも使えます。

## 仕様のメモ

- `Region` を付けない検索は、主モニターだけでなく全モニターが対象
- 点数には色の差も含む（形が同じで色違いのボタンを区別するため）
- 無地の画像はエラーにする
- OCR、CDPは未対応。UI Automationは名前と枠の読み取りだけに使っている
- `paste` はクリップボードの内容を上書きする

## 構成

| 場所 | 役割 |
|---|---|
| `src/Matcher.cs` | 画像検索（外部ライブラリなし） |
| `src/Native.cs` | マウス・キー入力、停止キー |
| `src/Host.cs` | 画面の読み取りと操作 |
| `src/at.py` | スクリプトで使う命令 |
| `src/Runner.cs` | スクリプトの実行とエラー表示 |
| `src/MainForm.cs` | 画面 |
| `src/CodeEditor.cs` | 画像入りのコードエディタ |
| `src/PatternDialog.cs` | 押す位置の編集画面 |
| `src/Recorder.cs` | 操作の記録と、記録中のパネル |
| `src/Uia.cs` | 部品の名前と枠の読み取り、画像の名前付け |
| `src/Cropper.cs` | クリックした場所の目印を自動で切り抜く |
| `src/PatternExpr.cs` | 編集結果をコードに書き戻す |
| `src/SelfTest.cs` | 自己診断 |
| `bin/` | IronPython 3.4.2 公式配布物のDLLと標準ライブラリ（ライセンス同梱。未使用の `wininst-*.exe` 7個のみ除外） |
