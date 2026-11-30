# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

# 各スクリプトが最初に読み込む。probe をビルドし、テスト用の Chrome を扱う関数を用意する。
# Chrome のプロファイルとクラッシュダンプは %TEMP%\meltype-poc に置く (リポジトリの中に作らない)。
$PocWork = Join-Path $env:TEMP "meltype-poc"
$Probe = Join-Path $PocWork "probe\probe.exe"
$DefaultChrome = "C:\Program Files\Google\Chrome\Application\chrome.exe"

dotnet build (Join-Path $PSScriptRoot "probe") -c Release -o (Join-Path $PocWork "probe") --nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw "probe をビルドできません (dotnet build $PSScriptRoot\probe)" }

# 新しいプロファイルで Chrome を起動し、ブラウザーのプロセスの pid を返す。
# Chrome の AXMode は Chrome を終了するまで残るので、毎回新しいプロファイルで起動する。
# 窓が隠れていても描画とタイマーを止めないフラグを付ける (前面に出さずに試すため)。
function Start-TestChrome([string]$Name, [int]$Port, [string]$Page, [string]$Exe) {
    if (-not $Exe) { $Exe = $DefaultChrome }
    $dir = Join-Path $PocWork "prof-$Name"
    if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
    $url = "file:///" + ((Join-Path $PSScriptRoot $Page) -replace '\\', '/')
    $chromeArgs = @("--user-data-dir=$dir", "--remote-debugging-port=$Port", "--no-first-run", "--no-default-browser-check",
        "--disable-extensions", "--disable-sync", "--disable-features=Translate", "--window-size=1000,800", "--window-position=80,80",
        "--disable-backgrounding-occluded-windows", "--disable-renderer-backgrounding", "--disable-background-timer-throttling", $url)
    $process = Start-Process -FilePath $Exe -ArgumentList $chromeArgs -PassThru
    # 窓が出てページを読み込み、DevTools のポートが開くまで待つ (probe の query は、窓が無ければ探し直さずに終わる)
    Start-Sleep -Seconds 4
    $process.Id
}

function Get-ChromeVersion([int]$Port) { (Invoke-RestMethod "http://127.0.0.1:$Port/json/version").Browser }

# chrome://accessibility のフラグ。text が Text metrics
function Get-Modes([int]$Port) { (& $Probe modes $Port) -replace ' \| UIA clients=.*$', '' }

function Get-DumpCount([string]$Name) { @(Get-ChildItem (Join-Path $PocWork "prof-$Name\Crashpad\reports") -Filter *.dmp -ErrorAction SilentlyContinue).Count }

# Chrome を終了し、そのプロファイルのプロセスが無くなるまで待つ (最大 10 秒)。
# 残っていると、次に起動した Chrome がポートを開けない・同じプロファイルを消せない
function Stop-TestChrome([int]$Port, [string]$Name) {
    try { & $Probe close $Port 2>&1 | Out-Null } catch { }
    $deadline = (Get-Date).AddSeconds(10)
    while ((Get-TestChromeProcesses $Name) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
}

# そのプロファイルの Chrome の全プロセス
function Get-TestChromeProcesses([string]$Name) {
    Get-CimInstance Win32_Process -Filter "Name='chrome.exe'" | Where-Object { $_.CommandLine -match [regex]::Escape("prof-$Name") + '\b' }
}
