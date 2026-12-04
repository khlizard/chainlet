#Requires -Version 7
<#
.SYNOPSIS
  CHANGELOG.md から、指定した版の節（「## <版>」の次の行から、次の「## 」の前まで）を取り出してファイルに書く。
  節が無い・中身が空なら失敗する（リリースの説明が無いまま出さないため）。
.EXAMPLE
  ./scripts/changelog.ps1 -Version 0.5.0 -OutFile build/release-notes.md
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$OutFile
)
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$lines = Get-Content (Join-Path $Root 'CHANGELOG.md') -Encoding utf8

$start = [Array]::FindIndex($lines, [Predicate[string]] { param($l) $l.Trim() -eq "## $Version" })
if ($start -lt 0) { throw "CHANGELOG.md に「## $Version」の節が無い" }
$end = [Array]::FindIndex($lines, $start + 1, [Predicate[string]] { param($l) $l.StartsWith('## ') })
if ($end -lt 0) { $end = $lines.Count }

$body = ($lines[($start + 1)..($end - 1)] -join "`n").Trim()
if (-not $body) { throw "CHANGELOG.md の「## $Version」の節が空" }

$dir = Split-Path -Parent $OutFile
if ($dir) { New-Item -ItemType Directory -Force $dir | Out-Null }
[IO.File]::WriteAllText($OutFile, $body + "`n", [Text.UTF8Encoding]::new($false))
Write-Host "Release notes ($Version): $OutFile"
