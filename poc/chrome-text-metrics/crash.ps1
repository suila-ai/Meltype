# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

# Text metrics がオンの Chrome で、content-visibility: auto の中の inline 要素を画面外で消し (repro.html の trigger())、タブが落ちるかを見る。
# 前面には出さない。-Exe は、Chromium の開発版などで試すときの chrome.exe のパス。
param([string]$Exe, [int]$Port = 9302)
. (Join-Path $PSScriptRoot "common.ps1")

$name = "crash-" + (Get-Date -Format "HHmmss")
$browser = Start-TestChrome -Name $name -Port $Port -Page "repro.html" -Exe $Exe
"Chrome: " + (Get-ChromeVersion $Port)
# 今の main の Meltype IME と同じく、IsTextPatternAvailable で Text metrics をオンにする
& $Probe query $browser btn 30040 | Out-Null
Start-Sleep -Seconds 1
"モード: " + (Get-Modes $Port)
"trigger() → " + (& $Probe run $Port repro.html "trigger()" 60)
Start-Sleep -Seconds 2
"クラッシュダンプ: " + (Get-DumpCount $name) + " 件 ($PocWork\prof-$name\Crashpad\reports)"
Stop-TestChrome $Port $name
