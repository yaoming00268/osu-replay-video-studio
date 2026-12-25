param(
    [string]$ReplayPath = "",
    [string]$SkinPath = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$exe = Join-Path $root "renderer\OsuReplayRenderer\bin\Release\net10.0\OsuReplayRenderer.exe"
$passed = 0
$failed = 0

function Assert-True($cond, $msg) {
    if ($cond) {
        Write-Host "[PASS] $msg" -ForegroundColor Green
        $script:passed++
    } else {
        Write-Host "[FAIL] $msg" -ForegroundColor Red
        $script:failed++
    }
}

# 1. detect-paths
$pJson = (& $exe detect-paths 2>$null) | ConvertFrom-Json
Assert-True ($pJson.type -eq "paths") "detect-paths returns type=paths"
Assert-True (Test-Path $pJson.osu_lazer_bin_dir) "detect-paths finds osu!lazer bin dir"
Assert-True (Test-Path $pJson.osu_lazer_data_dir) "detect-paths finds osu!lazer data dir"

# 2. list-skins
$sJson = (& $exe list-skins 2>$null) | ConvertFrom-Json
Assert-True ($sJson.type -eq "skins") "list-skins returns type=skins"
Assert-True ($sJson.data.Count -gt 0) "list-skins discovers skins ($($sJson.data.Count) found)"

# 3. Optional replay inspection if provided or auto-discovered from exports/
if ([string]::IsNullOrWhiteSpace($ReplayPath) -and $pJson.osu_lazer_data_dir) {
    $exportsDir = Join-Path $pJson.osu_lazer_data_dir "exports"
    if (Test-Path $exportsDir) {
        $cand = Get-ChildItem $exportsDir -Filter "*.osr" -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($cand) { $ReplayPath = $cand.FullName }
    }
}
if (-not [string]::IsNullOrWhiteSpace($ReplayPath) -and (Test-Path $ReplayPath)) {
    $rJson = (& $exe inspect-replay --replay $ReplayPath 2>$null) | ConvertFrom-Json
    Assert-True ($rJson.type -eq "replay_info") "inspect-replay returns replay_info"
    Assert-True (-not [string]::IsNullOrWhiteSpace($rJson.data.beatmap_md5)) "inspect-replay decodes beatmap MD5"
    Assert-True (-not [string]::IsNullOrWhiteSpace($rJson.data.player_name)) "inspect-replay reads player name"
    if ($rJson.data.beatmap) {
        $md5 = $rJson.data.beatmap.md5
        $bLazer = (& $exe lookup-beatmap --md5 $md5 --source lazer 2>$null) | ConvertFrom-Json
        Assert-True ($bLazer.found -eq $true) "lookup-beatmap resolves beatmap ($md5)"
    }
}

# 4. Edge cases: missing replay, missing beatmap MD5, missing config
$missingBm = (& $exe lookup-beatmap --md5 "00000000000000000000000000000000" 2>$null) | ConvertFrom-Json
Assert-True ($missingBm.found -eq $false) "Edge case: nonexistent MD5 returns found=false"

$missingOsr = (& $exe inspect-replay --replay (Join-Path $env:TEMP "nonexistent_replay_check.osr") 2>$null) | ConvertFrom-Json
Assert-True ($missingOsr.type -eq "error") "Edge case: nonexistent .osr returns structured JSON error"

$missingCfg = (& $exe render --config (Join-Path $env:TEMP "nonexistent_cfg_check.json") 2>$null) | ConvertFrom-Json
Assert-True ($missingCfg.type -eq "error") "Edge case: nonexistent render config returns structured JSON error"

# 5. Rust release GUI binary exists
$guiExe = Join-Path $root "gui\target\release\osu_replay_studio.exe"
Assert-True (Test-Path $guiExe) "Rust vector GUI Release executable built"

Write-Host "`nVerification Summary: $passed passed, $failed failed" -ForegroundColor Cyan
if ($failed -gt 0) { exit 1 }
