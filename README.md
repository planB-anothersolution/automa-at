![オートマ：いつもの操作を、見せて、覚えさせて、任せる。](docs/images/hero.png)

# オートマ（automa-at）

毎日くり返しているクリックや入力を、代わりにやってくれるWindowsアプリです。
**いつもどおりに操作して見せるだけ**で、「シナリオ」ができあがります。シナリオは、オートマに任せる仕事1つ分の手順です。

![コマンドをつかんでコードへ運び、フロー表示に切り替える様子](docs/images/demo.gif)

## こんな作業に

- 一覧表を見ながら、同じ画面に1件ずつ入力している
- 決まった順にページを開いて、確認して、保存している
- ボタンが出るまで待って、押して、また待っている

## できること

### 1. 見せるだけで、シナリオになる

「記録」を押して、いつもどおりクリックするだけ。押した場所の画像と手順が、自動で並びます。

![記録中の小さな窓。押したボタンの画像と手順が表示されている](docs/images/record.png)

### 2. 分岐も繰り返しも、つかんで置くだけ

「もし画像があれば」「Excelの行ごとに繰り返す」「はい・いいえで聞く」など、61種類のコマンドを運んで入れます。
「3行目の下に5秒待つを入れて」と言葉で頼むこともできます。

Excelの一覧を1行ずつ画面へ入力し、終わった行に「済」と書いて戻すところまで、1本のシナリオでできます。

```python
book = openExcel("申請一覧.xlsx")
for row in book.rows():
    paste("品名.png", row["品名"])
    click("申請する.png")
    book.set(row, "状態", "済")
book.save()
```

### 3. コードが読めなくても、中身がわかる

ボタン1つで、同じシナリオがフローチャートになります。文は業務の言葉、押す場所は画像で出ます。

![フロー表示。条件が、はいといいえに分かれている](docs/images/flow.png)

### 4. 業務を知っている人に、確かめてもらえる

図と手順の一覧を、1つのHTMLに書き出せます。受け取った人は、ブラウザで開いて気づいたことを書き、コピーして返すだけ。オートマは要りません。

![番号つきの手順の一覧。右の欄に「押す前に、数量も確かめてほしい」と書かれている](docs/images/review.png)

### 5. ボタンが動いても、見つけて押す

Webページなら要素の名前や表の見出しで、Windowsアプリなら部品の名前で探します。見た目の画像で探すのは最後の手段です。
**記録した目印は、1つに決まらなければ押さずに止まります。**

![押す位置を直す画面。今の画面で試すこともできる](docs/images/edit.png)

### 6. 何を手がかりに探すのか、見て直せる

RPAで気になるのは「画面が少し変わっただけで止まらないか」です。
たとえば、同じ「開く」ボタンが9個並ぶ表で、東京支店の3月を押して記録すると、オートマは「上から何番目」ではなく**「東京支店」の行と「3月」の列が交わる所**と覚えます。

![9個並んだ「開く」ボタンの1つを記録し、その手がかりを開いた画面。表の「東京支店」行と「3月」列と書かれ、XPathの横に「1つに決まる」と出ている](docs/images/clue.png)

- **上から順に試す**： XPath・CSS・Windowsの部品名、最後に画像。1つに決まらないものは使わず、次へ進みます。表の中は同じ見た目が並ぶので、画像には頼りません
- **その場で試せる**： 「今の画面で試す」で、1つに決まるかどうかがわかります
- **自分で直せる**： 追加、修正、順番の入れ替えもこの画面で。手がかりは画像の隣のJSONに残るので、変更の履歴も追えます

行が増えても、並びが変わっても、見出しが同じなら見つかります。見出しそのものが変わったときは、別の行を押さずに止まるので、手がかりを直してください。

## ほかのRPAと比べると

ふだんの画面操作でよく使う機能は、主なRPA製品とおおむね重なります。

| | オートマ | WinActor | UiPath | Automation Anywhere | OculiX |
|---|:---:|:---:|:---:|:---:|:---:|
| 操作の記録 | ○ | ○ | ○ | ○ | ○ |
| 画像で探して押す | ○ | ○ | ○ | ○ | ○ |
| Webの要素で探す | ○ | ○ | ○ | ○ | — |
| Windowsの部品で探す | ○ | ○ | ○ | ○ | — |
| フロー表示 | ○ | ○ | ○ | ○ | — |
| 文字の読み取り（OCR） | — | △ 連携 | ○ | ○ | ○ |
| Excelの操作 | ○ | ○ | ○ | ○ | — |
| 予約実行・集中管理 | — | ○ 管理製品 | ○ 管理製品 | ○ 管理製品 | — |

○ 対応　△ 一部、または別製品との連携　— 未対応、または公式の資料で確認できなかったもの

1台のPCで画面操作を任せるなら、オートマでも多くをまかなえます。OCRや、何台ものPCをまとめた管理、メーカーのサポートが必要なら、製品版が向いています。

<details>
<summary>調べた資料と注意</summary>

2026年12月に、公開されている資料で調べました。機能の有無だけを並べたもので、使いやすさや精度の比較ではありません。製品の版や契約によって違うことがあります。

- WinActor： [操作記録機能](https://www.scsk.jp/sp/winactor/feature/record/)、[FAQ](https://winactor.com/faq-winactor/)、[WinDirectorの紹介](https://winactor.com/document/WinActorLounge_NTTdata_WinDirector_20180718.pdf)
- UiPath： [記録の種類](https://docs.uipath.com/studio/docs/about-recording-types)、[自動化の設計](https://docs.uipath.com/studio/docs/designing-automations)、[画面の構成](https://docs.uipath.com/studio/v2022.4/docs/the-user-interface)
- Automation Anywhere： [Universal Recorder](https://docs.automationanywhere.com/bundle/enterprise-v2019/page/enterprise-cloud/topics/aae-client/bot-creator/using-the-workbench/cloud-using-the-recorder.html)、[探し方の条件](https://docs.automationanywhere.com/bundle/enterprise-v2019/page/search-criteria-the-recorder-package.html)、[アクション](https://docs.automationanywhere.com/bundle/enterprise-v2019/page/enterprise-cloud/topics/aae-client/bot-creator/using-the-workbench/cloud-commands-panel.html)
- OculiX： [公式リポジトリ](https://github.com/oculix-org/Oculix)

製品名は各社の商標または登録商標です。オートマは、これらの製品や会社とは関係ありません。間違いに気づいたら、Issueで教えてください。

</details>

## 安心して使うために

- **いつでも止まる**： <kbd>Shift</kbd> + <kbd>Alt</kbd> + <kbd>C</kbd>
- **キーボードの監視はしない**： 記録中の文字は、専用の欄に自分で入れたものだけ
- **オートマ自身は、外部へデータを送らない**： 開いたWebページとの通信と、マイクのボタンから使うWindowsの音声入力は別です
- **インストールも管理者権限も不要**： フォルダを消せば本体は残りません（専用Chromeのデータは `%LOCALAPPDATA%\automa-at`）
- **中身はすべて見える**： シナリオは普通のPythonの文、アプリのソースもこのリポジトリにあります

> [!IMPORTANT]
> 操作の記録や自動入力をするため、セキュリティソフトに止められることがあります。職場では、使う前に担当部門の承認を受けてください。
> パスワードはシナリオに書かないでください。

## はじめかた

Windows 10 / 11 で動きます。Python や Visual Studio は要りません。Webページを操作するときは、Google Chrome が必要です。

1. 右上の **Code → Download ZIP** で保存し、ZIPを右クリック →「プロパティ」→「許可する」にチェックしてから展開
2. `build.bat` をダブルクリック（Windows標準の機能で組み立てます）
3. `bin\automa-at.exe` を起動し、右上の波形のボタンで自己診断

すべてOKなら準備完了です。「記録」を押して、最初の1本を作ってみてください。

## もっと知る

| | |
|---|---|
| [`manual.html`](manual.html) | 画面写真つきの使い方、全7ページ。ダウンロードして開くか、アプリで <kbd>F1</kbd> |
| [リファレンス](docs/reference.md) | 命令の一覧、探し方の仕組み、制限、ソースの構成 |

## 感想を聞かせてください

使ってみて気づいたこと、困ったこと、ほしい機能を、[Issue](https://github.com/planB-anothersolution/automa-at/issues) で教えてください。ひとことでも歓迎です。
Issueは誰でも見られます。画面写真やログに、業務の情報や氏名が写っていないかを確かめてから載せてください。

## ライセンス

[Sustainable Use License 1.0](LICENSE) です。ソースを公開していますが、販売などに制限があるので、いわゆる「オープンソース」ではありません。

| 自由にできること | 相談してほしいこと |
|---|---|
| 個人で使う、会社の自分たちの業務で使う | オートマの全部や一部を売る |
| 中身を変える、社内のアプリに機能として組み込む | 有償のアプリやサブスクに取り入れる |
| 無料・非営利で人に配る（変えたものも） | 営利目的で配る、他社へのサービスとして提供する |

- 配るときは、`LICENSE` と著作権表示を残し、変えた場合は「変更した」と書いてください
- 権利は作者に残ります。無保証で、使って生じた損害の責任は負えません
- 相談は [Issue](https://github.com/planB-anothersolution/automa-at/issues) へどうぞ。詳しい条件は、そのあと別の方法でやりとりします
- コードの提案（Pull Request）は、今は受け付けていません。アイデアをIssueで教えてください

この表は目安で、正式な条件は [`LICENSE`](LICENSE)（英語）です。`bin/` に入っているIronPythonとPythonの標準ライブラリには、それぞれのライセンス（[IronPython](bin/IronPython-LICENSE.txt)、[Python](bin/Python-StdLib-LICENSE.txt)）が適用されます。

## 今の状態

開発中です（v0.11.1）。画像の文字を読み取る機能（OCR）には、まだ対応していません。Excelの操作には、PCにExcelが入っている必要があります。

画面写真は見本のシナリオを使った、開発環境でのものです。書体や窓の枠は、実際の画面と少し違います。
