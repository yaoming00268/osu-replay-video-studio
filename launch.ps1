$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

function Initialize-MsvcEnvironment {
    $hasCl = $null -ne (Get-Command cl.exe -ErrorAction SilentlyContinue)
    $hasLink = $null -ne (Get-Command link.exe -ErrorAction SilentlyContinue)
    if ($hasCl -and $hasLink -and -not [string]::IsNullOrWhiteSpace($env:LIB)) {
        return
    }

    $vcvars = $null

    # 1. Try vswhere.exe (including prerelease installations such as VS 2026 / v18)
    $vswhereCandidates = @(
        (Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"),
        (Join-Path $env:ProgramFiles "Microsoft Visual Studio\Installer\vswhere.exe")
    )
    foreach ($vswhere in $vswhereCandidates) {
        if (-not [string]::IsNullOrWhiteSpace($vswhere) -and (Test-Path $vswhere)) {
            $installPath = (& $vswhere -prerelease -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath 2>$null | Select-Object -First 1)
            if ([string]::IsNullOrWhiteSpace($installPath)) {
                $installPath = (& $vswhere -prerelease -latest -products * -property installationPath 2>$null | Select-Object -First 1)
            }
            if (-not [string]::IsNullOrWhiteSpace($installPath)) {
                $candidate = Join-Path $installPath "VC\Auxiliary\Build\vcvars64.bat"
                if (Test-Path $candidate) {
                    $vcvars = $candidate
                    break
                }
            }
        }
    }

    # 2. Fallback: scan standard Visual Studio directories (handles newer VS versions not yet indexed by vswhere)
    if (-not $vcvars) {
        $vsRoots = @(
            (Join-Path $env:ProgramFiles "Microsoft Visual Studio"),
            (Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio")
        )
        $found = @()
        foreach ($vsRoot in $vsRoots) {
            if (Test-Path $vsRoot) {
                $found += Get-ChildItem -Path (Join-Path $vsRoot "*\*\VC\Auxiliary\Build\vcvars64.bat") -ErrorAction SilentlyContinue
            }
        }
        $latest = $found | Sort-Object -Property @(
            @{
                Expression = {
                    if ($_.FullName -match 'Microsoft Visual Studio\\(\d+)\\') {
                        $ver = [int]$Matches[1]
                        switch ($ver) {
                            2022 { 17 }
                            2019 { 16 }
                            2017 { 15 }
                            default { $ver }
                        }
                    } else { 0 }
                }
                Descending = $true
            },
            @{ Expression = { $_.LastWriteTime }; Descending = $true }
        ) | Select-Object -First 1
        if ($latest) {
            $vcvars = $latest.FullName
        }
    }

    if (-not $vcvars) {
        Write-Warning "Could not locate Visual Studio vcvars64.bat; attempting cargo build with existing environment."
        return
    }

    Write-Host "Initializing MSVC toolchain via $vcvars..."
    $envLines = & cmd.exe /d /c "call `"$vcvars`" >nul 2>&1 && set"
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "vcvars64.bat exited with code $LASTEXITCODE; continuing with current environment."
        return
    }

    foreach ($line in $envLines) {
        $eq = $line.IndexOf('=')
        if ($eq -gt 0) {
            $name = $line.Substring(0, $eq)
            $value = $line.Substring($eq + 1)
            [System.Environment]::SetEnvironmentVariable($name, $value, "Process")
        }
    }
}

$rendererExe = Join-Path $root "renderer\OsuReplayRenderer\bin\Release\net10.0\OsuReplayRenderer.exe"
if (-not (Test-Path $rendererExe)) {
    Write-Host "Building OsuReplayRenderer (Release)..."
    & dotnet build (Join-Path $root "renderer\OsuReplayRenderer\OsuReplayRenderer.csproj") -c Release --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE"
    }
}

$guiExe = Join-Path $root "gui\target\release\osu_replay_studio.exe"
if (-not (Test-Path $guiExe)) {
    Write-Host "Building Rust Vector GUI (Release)..."
    Initialize-MsvcEnvironment
    & cargo build --release --manifest-path (Join-Path $root "gui\Cargo.toml")
    if ($LASTEXITCODE -ne 0) {
        throw "cargo build failed with exit code $LASTEXITCODE"
    }
}

Start-Process -FilePath $guiExe -WorkingDirectory $root
