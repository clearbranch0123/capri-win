<#
.SYNOPSIS
    CAPRI-WIN // Reproducible Windows 11 Release Builder (`Capri.exe` + Portable ZIP + Inno Setup Installer + Signing).

.EXAMPLE
    .\packaging\windows\build_release.ps1
    .\packaging\windows\build_release.ps1 -Sign -SelfSigned
    .\packaging\windows\build_release.ps1 -Sign -CertThumbprint "<THUMB>"
#>

[CmdletBinding()]
param(
    [switch]$Sign,
    [switch]$SelfSigned,
    [string]$CertThumbprint = "",
    [string]$PfxPath = "",
    [string]$PfxPassword = "",
    [switch]$SkipBuild,
    [switch]$SkipInstaller,
    [switch]$SkipPortableZip
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$PyInstaller = Join-Path $RepoRoot ".venv\Scripts\pyinstaller.exe"
$SpecFile = Join-Path $PSScriptRoot "capri.spec"
$IssFile = Join-Path $PSScriptRoot "capri_setup.iss"
$SignScript = Join-Path $PSScriptRoot "sign_release.ps1"
$DistDir = Join-Path $RepoRoot "dist"
$BundleDir = Join-Path $DistDir "Capri"
$ExePath = Join-Path $BundleDir "Capri.exe"

$pyprojText = Get-Content -LiteralPath (Join-Path $RepoRoot "pyproject.toml") -Raw
if ($pyprojText -match '(?m)^version\s*=\s*"([^"]+)"') {
    $AppVersion = $Matches[1]
} else {
    throw "Could not parse version from pyproject.toml"
}

if (-not $SkipBuild) {
    $cargoExe = Get-Command "cargo" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue
    if (-not $cargoExe) {
        $candCargo = Join-Path $env:USERPROFILE ".cargo\bin\cargo.exe"
        if (Test-Path -LiteralPath $candCargo) { $cargoExe = $candCargo }
    }
    $rustManifest = Join-Path $RepoRoot "rust\capri-avatar-win\Cargo.toml"
    if ($cargoExe -and (Test-Path -LiteralPath $rustManifest)) {
        Write-Host "==> [0/4] Building native Rust avatar (capri-avatar-win.exe)..." -ForegroundColor Cyan
        & $cargoExe build --release --locked --manifest-path $rustManifest
        if ($LASTEXITCODE -ne 0) {
            throw "Cargo release build failed with exit code $LASTEXITCODE"
        }
    }

    if (-not (Test-Path -LiteralPath $PyInstaller)) {
        throw "PyInstaller not found at $PyInstaller. Install via: uv pip install --python .venv\Scripts\python.exe pyinstaller"
    }

    Write-Host "==> [1/4] Building standalone dist\Capri\Capri.exe via PyInstaller..." -ForegroundColor Cyan
    Push-Location $RepoRoot
    try {
        & $PyInstaller --clean --noconfirm $SpecFile
        if ($LASTEXITCODE -ne 0) {
            throw "PyInstaller failed with exit code $LASTEXITCODE"
        }
    } finally {
        Pop-Location
    }
}

if (-not (Test-Path -LiteralPath $ExePath)) {
    throw "Expected output executable missing: $ExePath"
}

Write-Host "==> [2/4] Smoke-checking frozen Capri.exe..." -ForegroundColor Cyan
$smokeProc = Start-Process -FilePath $ExePath -ArgumentList "--version" -Wait -PassThru -NoNewWindow
if ($smokeProc.ExitCode -ne 0) {
    throw "Frozen Capri.exe --version failed (code=$($smokeProc.ExitCode))"
}
Write-Host "    Capri.exe --version exited with code 0" -ForegroundColor Green

$signArgs = @{}
if ($SelfSigned) { $signArgs["SelfSigned"] = $true }
if ($CertThumbprint) { $signArgs["CertThumbprint"] = $CertThumbprint }
if ($PfxPath) { $signArgs["PfxPath"] = $PfxPath }
if ($PfxPassword) { $signArgs["PfxPassword"] = $PfxPassword }

if ($Sign) {
    $toSign = @($ExePath)
    $bundledRustAvatar = Join-Path $BundleDir "_internal\capri-avatar-win.exe"
    if (Test-Path -LiteralPath $bundledRustAvatar) {
        $toSign += $bundledRustAvatar
    }
    Write-Host "==> [2b/4] Signing standalone executables..." -ForegroundColor Cyan
    & $SignScript -Files $toSign @signArgs
}

$artifacts = @($ExePath)

if (-not $SkipPortableZip) {
    $zipPath = Join-Path $DistDir "Capri-Win-v$AppVersion-Portable.zip"
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    Write-Host "==> [3/4] Packaging portable archive: $zipPath" -ForegroundColor Cyan
    Compress-Archive -Path (Join-Path $BundleDir "*") -DestinationPath $zipPath -CompressionLevel Optimal
    $artifacts += $zipPath
}

if (-not $SkipInstaller) {
    $iscc = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue
    if (-not $iscc) {
        foreach ($cand in @(
            "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
            "C:\Program Files\Inno Setup 6\ISCC.exe",
            (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
        )) {
            if (Test-Path -LiteralPath $cand) { $iscc = $cand; break }
        }
    }
    if ($iscc) {
        Write-Host "==> [3b/4] Compiling Inno Setup installer via $iscc (v$AppVersion)..." -ForegroundColor Cyan
        & $iscc "/DMyAppVersion=$AppVersion" $IssFile
        if ($LASTEXITCODE -ne 0) {
            throw "Inno Setup ISCC.exe failed with exit code $LASTEXITCODE"
        }
        $setupExe = Join-Path $DistDir "Capri-Win-v$AppVersion-Setup.exe"
        if (Test-Path -LiteralPath $setupExe) {
            if ($Sign) {
                Write-Host "==> [3c/4] Signing installer $setupExe..." -ForegroundColor Cyan
                & $SignScript -Files @($setupExe) @signArgs
            }
            $artifacts += $setupExe
        }
    } else {
        Write-Warning "Inno Setup 6 (ISCC.exe) not found; skipped Setup.exe build. Install via: winget install JRSoftware.InnoSetup"
    }
}

Write-Host "==> [4/4] Writing SHA256SUMS.txt..." -ForegroundColor Cyan
$hashLines = @()
foreach ($art in $artifacts) {
    if (Test-Path -LiteralPath $art) {
        $h = (Get-FileHash -LiteralPath $art -Algorithm SHA256).Hash.ToLowerInvariant()
        $rel = Split-Path -Leaf $art
        $hashLines += "$h  $rel"
    }
}
$sumsPath = Join-Path $DistDir "SHA256SUMS.txt"
$hashLines | Set-Content -Path $sumsPath -Encoding UTF8

Write-Host ""
Write-Host "Release build complete!" -ForegroundColor Green
$hashLines | ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }
