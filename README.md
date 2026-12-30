# オートマ（automa-at） v0.1.0

画面の画像を見つけて、代わりに押す。略してエイティー（AT）。自動操作アプリ（C# / .NET Framework 4.8）。
Python・Java・Visual Studioは不要です。

## 使い始め

1. ZIPを右クリック →「プロパティ」→「許可する」にチェックしてから展開
2. `build.bat` をダブルクリック（Windows標準の csc.exe でビルド）
3. `bin\automa-at.exe` を起動し、「自己診断」を押す
4. 「開く」で `○○.at` フォルダの中の `.py` を選ぶ
5. 「● 画像を撮る」で必要な画像を採取し、「▶ 実行」

実行中に止めるには **Shift+Alt+C**。

コマンドから: `bin\automa-atc.exe -r C:\path\01_click_wait.at`
終了コード: 0=正常 / 1=失敗 / 2=使い方の誤り / 3=中断。`exit(n)` の値はそのまま返します。

## 使える命令

- 探す: `find` `findAll` `exists` `wait` `waitVanish`
- 操作: `click` `doubleClick` `rightClick` `hover` `dragDrop` `type` `paste` `keyDown` `keyUp`
- 画像の条件: `Pattern("a.png").similar(0.85).targetOffset(10, 0)`
- 範囲: `Region(x,y,w,h)` `Screen(0)`、`.right(n)` `.left(n)` `.above(n)` `.below(n)` `.nearby(n)`
- その他: `highlight` `getScore` `popup` `sleep` `exit` `Settings.MinSimilarity`

文法は IronPython 3.4（Python 3.4相当＋f-string）。`json` などの標準ライブラリも使えます。

## 動きの特徴

- `Region` を付けない検索は、主モニターだけでなく全モニターが対象
- 点数には色の差も含む（形が同じで色違いのボタンを区別するため）。ほかのツールと同じ値にはならない
- 無地の画像はエラーにする
- OCR、記録モード、UI Automation、CDPは未対応
- `paste` はクリップボードの内容を上書きする

## 構成

| 場所 | 役割 |
|---|---|
| `src/Matcher.cs` | 画像検索（外部ライブラリなし） |
| `src/Native.cs` | マウス・キー入力、停止キー |
| `src/Host.cs` | 画面の読み取りと操作 |
| `src/at.py` | 操作の命令 |
| `src/Runner.cs` | スクリプトの実行とエラー表示 |
| `src/MainForm.cs` | 画面 |
| `src/SelfTest.cs` | 自己診断 |
| `bin/` | IronPython 3.4.2 公式配布物のDLLと標準ライブラリ（ライセンス同梱。未使用の `wininst-*.exe` 7個のみ除外） |
