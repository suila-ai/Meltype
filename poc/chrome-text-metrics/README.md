# Chrome の Text metrics の再現

main の Meltype IME で、Chrome の「Text metrics」(アクセシビリティの処理) がオンになることを再現します。オンになった Chrome 159 以前では、`content-visibility: auto` のページのタブが落ちることも再現します。

## Meltype で再現する

1. Chrome を起動し直す (Text metrics は Chrome を終了するまでオンのまま)
2. Meltype IME のモードで `repro.html` を開き、「ボタン」をクリックする
3. chrome://accessibility の「Text metrics」にチェックが入る (入らなければ、もう一度「ボタン」をクリックする)
4. Chrome 159 以前では、`repro.html` で「再現する」をクリックすると、タブが落ちる

`fix/focus-ime-queries` の Meltype では、3 でチェックが入らず、4 でも落ちません。

## スクリプトで再現する

Meltype と同じ UI Automation の問い合わせを出して確かめます。.NET 10 SDK と PowerShell 7 が要ります。実行中に開くテスト用の Chrome の窓は、クリックしないでください。

| スクリプト | 確かめること | 期待する結果 |
|---|---|---|
| `queries.ps1` | どの問い合わせで Text metrics がオンになるか | 修正後に残す問い合わせでは `text=0`、`IsTextPatternAvailable` で `text=1` |
| `crash.ps1` | Text metrics がオンのときにタブが落ちるか | Chrome 159 以前は `CRASHED` |
| `focus.ps1` | 修正後の `FocusInspector` で、フォーカスを調べ、入力欄の文字とキャレットの位置を読んだときに、Text metrics がオンになるか (Meltype を終了し、約 30 秒操作せずに実行) | `ime` は `text=0`、`keyboard` は `text=1` |
| `measure.ps1` | Text metrics の分の負荷 (約 5 分) | `ime` のほうが `main` より CPU 時間・メモリが少ない |

`crash.ps1 -Exe <chrome.exe>` で、Chromium の開発版でも試せます ([修正前 1755918](https://storage.googleapis.com/chromium-browser-snapshots/Win_x64/1755918/chrome-win.zip)、[修正後 1755965](https://storage.googleapis.com/chromium-browser-snapshots/Win_x64/1755965/chrome-win.zip))。
