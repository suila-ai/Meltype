# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

# Chrome の負荷を、今の main と同じ問い合わせをしたとき (Text metrics もオン) と、Meltype IME に残す問い合わせだけのとき (Text metrics はオフ) で比べる。
# load.html の内容を 15 秒変え続け (-Idle なら何もしない)、そのプロファイルの全プロセスの CPU 時間と private メモリを測る。
# 時間による偏りを打ち消すため、2 つの条件を回ごとに順番を入れ替えて $Rounds 回ずつ測り、中央値を出す。
# テスト用の Chrome の窓が開いたり閉じたりするが、クリックしないこと (前面に出ると、動いている Meltype が問い合わせてモードが変わる)。
param([int]$Rounds = 5, [switch]$Idle, [int]$PortBase = 9400)
. (Join-Path $PSScriptRoot "common.ps1")

# そのプロファイルの全プロセスの CPU 時間 (秒)。キーは pid
function Get-CpuSeconds([string]$Name) {
    $cpu = @{}
    foreach ($p in Get-TestChromeProcesses $Name) {
        $process = Get-Process -Id $p.ProcessId -ErrorAction SilentlyContinue
        if ($process) { $cpu[$p.ProcessId] = $process.TotalProcessorTime.TotalSeconds }
    }
    $cpu
}

function Measure-Once([string]$Name, [int]$Port, [string]$Condition) {
    $browser = Start-TestChrome -Name $Name -Port $Port -Page "load.html"
    # main: Name と IsTextPatternAvailable (web・ext・text がオン)。ime: Name だけ (web・ext がオン)
    if ($Condition -eq "main") { $null = & $Probe query $browser btn 30005 30040 } else { $null = & $Probe query $browser btn 30005 }
    Start-Sleep -Seconds 2
    $before = Get-Modes $Port
    Start-Sleep -Seconds 1
    $cpuBefore = Get-CpuSeconds $Name
    if ($Idle) { Start-Sleep -Seconds 15 } else { $null = & $Probe run $Port load.html "work(15000)" 60 }
    $cpuAfter = Get-CpuSeconds $Name
    $cpu = ($cpuAfter.Values | Measure-Object -Sum).Sum - ($cpuBefore.Values | Measure-Object -Sum).Sum
    # 測っている間に終了したプロセスがあると、その分の CPU 時間を読めずに少なく出る
    $exited = @($cpuBefore.Keys | Where-Object { -not $cpuAfter.ContainsKey($_) }).Count -gt 0
    $memory = 0.0
    foreach ($p in Get-TestChromeProcesses $Name) {
        $process = Get-Process -Id $p.ProcessId -ErrorAction SilentlyContinue
        if ($process) { $memory += $process.PrivateMemorySize64 / 1MB }
    }
    $after = Get-Modes $Port
    Stop-TestChrome $Port $Name
    # 測っている間にモードが変わった回 (窓をクリックした・ほかのソフトが問い合わせた)・期待と違うモードの回・プロセスが終了した回は使わない
    $text = if ($Condition -eq "main") { "text=1" } else { "text=0" }
    [pscustomobject]@{ Condition = $Condition; Cpu = [math]::Round($cpu, 2); MemoryMB = [math]::Round($memory); Valid = (-not $exited -and $before -eq $after -and $before -match [regex]::Escape($text)); Modes = $before }
}

function Get-Median([double[]]$Values) {
    $sorted = $Values | Sort-Object
    if ($sorted.Count % 2) { $sorted[[math]::Floor($sorted.Count / 2)] } else { ($sorted[$sorted.Count / 2 - 1] + $sorted[$sorted.Count / 2]) / 2 }
}

$results = @()
$conditions = @("main", "ime")
$n = 0
for ($round = 0; $round -lt $Rounds; $round++) {
    for ($i = 0; $i -lt 2; $i++) {
        $n++
        $result = Measure-Once -Name "measure$n" -Port ($PortBase + $n) -Condition $conditions[($i + $round) % 2]
        "{0,-4} CPU {1,5:0.00} 秒  メモリ {2,4} MB  {3}  {4}" -f $result.Condition, $result.Cpu, $result.MemoryMB, $(if ($result.Valid) { "    " } else { "除外" }), $result.Modes
        $results += $result
        Start-Sleep -Seconds 2
    }
}
""
"中央値 ({0}、15 秒):" -f $(if ($Idle) { "ページが変化しないとき" } else { "ページの内容を変え続けたとき" })
foreach ($condition in $conditions) {
    $valid = @($results | Where-Object { $_.Condition -eq $condition -and $_.Valid })
    if ($valid.Count -eq 0) { "  $condition`: 有効な回が無い"; continue }
    "  {0,-4} CPU {1:0.00} 秒  メモリ {2:0} MB  ({3} 回)" -f $condition, (Get-Median $valid.Cpu), (Get-Median $valid.MemoryMB), $valid.Count
}
