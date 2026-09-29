<#
    GcpConfigSimDb deployment script.

        pwsh -File db/deploy.ps1                 # 初回構築 (テーブルを作り直し、マスターを投入)
        pwsh -File db/deploy.ps1 -SeedOnly       # マスターだけ再投入 (取得済みの価格・アイコンは残る)
        pwsh -File db/deploy.ps1 -Force          # 確認プロンプトなしで作り直す

    01_schema.sql はテーブルを DROP してから作り直すため、実行すると
    取得済みの価格・アイコン・保存済み構成はすべて失われる。
    既存データを残したままマスターだけ更新したい場合は -SeedOnly を使う。
#>
[CmdletBinding()]
param(
    [string] $Server   = '.\SQLEXPRESS',
    [string] $Database = 'GcpConfigSimDb',
    [switch] $SeedOnly,
    [switch] $Force
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path

function Invoke-SqlFile([string] $FileName) {
    $path = Join-Path $scriptDir $FileName
    if (-not (Test-Path $path)) { throw "script not found: $path" }

    Write-Host "==> $FileName" -ForegroundColor Cyan
    # -f 65001 : .sql は UTF-8。指定しないと sqlcmd が cp932 として読み日本語が壊れる。
    # -I       : QUOTED_IDENTIFIER ON。
    # -b       : エラーで中断する。
    & sqlcmd -S $Server -E -b -I -f 65001 -v DbName=$Database -i $path
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed for $FileName (exit $LASTEXITCODE)" }
}

if ($SeedOnly) {
    Invoke-SqlFile '02_seed.sql'
    Write-Host "master data reloaded: [$Database] on [$Server]" -ForegroundColor Green
    return
}

# 既存データを消す前に確認する。
$exists = & sqlcmd -S $Server -E -h -1 -W -Q "SET NOCOUNT ON; SELECT CASE WHEN DB_ID(N'$Database') IS NULL THEN 0 ELSE 1 END" 2>$null
if (-not $Force -and $LASTEXITCODE -eq 0 -and ($exists -join '').Trim() -eq '1') {
    Write-Host ""
    Write-Host "データベース [$Database] は既に存在します。" -ForegroundColor Yellow
    Write-Host "続行するとテーブルを作り直すため、取得済みの価格・アイコン・保存済み構成は失われます。" -ForegroundColor Yellow
    Write-Host "マスターだけ更新する場合は -SeedOnly を指定してください。" -ForegroundColor Yellow
    $answer = Read-Host "作り直しますか? (yes/no)"
    if ($answer -ne 'yes') {
        Write-Host "中止しました。" -ForegroundColor Yellow
        return
    }
}

Invoke-SqlFile '01_schema.sql'
Invoke-SqlFile '02_seed.sql'

Write-Host "deployment completed: [$Database] on [$Server]" -ForegroundColor Green
Write-Host "アプリを起動し、[(4) 公式アイコン取得] と [(3) 最新情報に更新] を実行してください。" -ForegroundColor Green
