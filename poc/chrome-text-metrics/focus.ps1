# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

# このブランチの FocusInspector で、Meltype IME のときと Meltype キーボードのときに、Chrome の Text metrics がオンになるかを比べる。
# フォーカスを調べた後、入力欄の文字 (ReadField) とキャレットの位置 (CaretBounds) も同じ調べ方で読む。
# テスト用の Chrome を前面に出して「ボタン」にフォーカスするので、約 30 秒は操作しないこと。終わったら元の前面の窓に戻す。
# 動いている Meltype も前面の Chrome に問い合わせて結果が混ざるので、Meltype を終了してから実行する。
param([int]$Port = 9303)
. (Join-Path $PSScriptRoot "common.ps1")

if (Get-Process Meltype -ErrorAction SilentlyContinue) {
    "Meltype が動いています。トレイの「終了」で終了してから実行してください。"
    exit 1
}
$original = $null
try {
    foreach ($mode in "ime", "keyboard") {
        $name = "focus-$mode"
        $browser = Start-TestChrome -Name $name -Port $Port -Page "repro.html"
        $front = & $Probe front "pid:$browser"
        if (-not $original -and $front -match '\(was (0x[0-9A-Fa-f]+)\)') { $original = $Matches[1] }
        # 起動した直後の Chrome はページのアクセシビリティ (web) がオフで、UI Automation のフォーカスは窓そのもの (Pane) になる。
        # 先に web をオンにしてから (Meltype IME に残す問い合わせでもオンになる。text は変わらない)、ボタンにフォーカスし直す
        $null = & $Probe query $browser btn 30001
        # web をオンにした Chrome が、ページの要素を UI Automation に出し終えるまで待つ
        Start-Sleep -Milliseconds 500
        $null = & $Probe run $Port repro.html "document.getElementById('btn').blur(); document.getElementById('btn').focus()" 10
        # ボタンに移ったフォーカスが、UI Automation のフォーカスに出るまで待つ
        Start-Sleep -Milliseconds 500
        "[$mode] 調べる前: " + (Get-Modes $Port)
        # chrome://accessibility を読み込み直した後なので、テスト用の窓をもう一度前面に出し、前面が変わり終わるまで待つ
        & $Probe front "pid:$browser" | Out-Null
        Start-Sleep -Milliseconds 300
        & $Probe focus $mode
        # 問い合わせで変わったモードが、chrome://accessibility に出るまで待つ
        Start-Sleep -Seconds 1
        "[$mode] 調べた後: " + (Get-Modes $Port)
        Stop-TestChrome $Port $name
    }
}
finally {
    if ($original) { $null = & $Probe front "hwnd:$original" }
}
