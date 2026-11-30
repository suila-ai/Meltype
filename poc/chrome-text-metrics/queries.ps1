# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

# Meltype IME に残す問い合わせ (ControlType・Name・ClassName・IsPassword・BoundingRectangle・NativeWindowHandle) では
# Text metrics がオンにならず、今の main が問い合わせる IsTextPatternAvailable でオンになることを確かめる。前面には出さない。
# 要素を AutomationId で探すときに web・ext はオンになるので、見るのは text だけ。
param([string]$Exe, [int]$Port = 9301)
. (Join-Path $PSScriptRoot "common.ps1")

$browser = Start-TestChrome -Name queries -Port $Port -Page "repro.html" -Exe $Exe
"Chrome: " + (Get-ChromeVersion $Port)
"起動した直後:                    " + (Get-Modes $Port)
& $Probe query $browser btn 30003 30005 30012 30019 30001 30020 | Out-Null
Start-Sleep -Seconds 1
"Meltype IME に残す問い合わせの後: " + (Get-Modes $Port)
& $Probe query $browser btn 30040 | Out-Null
Start-Sleep -Seconds 1
"IsTextPatternAvailable の後:     " + (Get-Modes $Port)
Stop-TestChrome $Port queries
