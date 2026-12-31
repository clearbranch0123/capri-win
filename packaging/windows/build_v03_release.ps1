<#
.SYNOPSIS
    CAPRI-WIN // Multi-Runtime Windows 11 Release Builder (.NET 10 WPF Host + Zero-Qt Python Brain + Rust Avatar).

.EXAMPLE
    .\packaging\windows\build_v03_release.ps1 -PublishMode both
    .\packaging\windows\build_v03_release.ps1 -PublishMode framework-dependent -LockedSync
#>

[CmdletBinding()]
param(
    [ValidateSet("framework-dependent", "self-contained", "both")]
    [string]$PublishMode = "both",
    [string]$Version = "",
    [switch]$LockedSync,
    [switch]$SkipBrainBuild,
    [switch]$SkipRustBuild,
    [switch]$SkipInstaller,
    [switch]$SkipPortableZip
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$PyInstaller = Join-Path $RepoRoot ".venv\Scripts\pyinstaller.exe"
$BrainSpec = Join-Path $PSScriptRoot "capri_brain.spec"
$IssFile = Join-Path $PSScriptRoot "capri_v03_setup.iss"
$DistDir = Join-Path $RepoRoot "dist"
$BrainDistDir = Join-Path $DistDir "capri-brain"
$DesktopCsproj = Join-Path $RepoRoot "desktop\Capri.Desktop\Capri.Desktop.csproj"

if (-not $Version) {
    $pyprojText = Get-Content -LiteralPath (Join-Path $RepoRoot "pyproject.toml") -Raw
    if ($pyprojText -match '(?m)^version\s*=\s*"([^"]+)"') {
        $Version = $Matches[1]
    } else {
        throw "Could not parse version from pyproject.toml"
    }
}

if ($LockedSync) {
    $uvExe = Get-Command "uv" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue
    if (-not $uvExe) { throw "uv.exe not found for -LockedSync." }
    Write-Host "==> [0/4] Syncing locked Python dependencies (uv sync --locked --group build)..." -ForegroundColor Cyan
    Push-Location $RepoRoot
    try {
        & $uvExe sync --locked --extra all --extra test --group build
        if ($LASTEXITCODE -ne 0) { throw "uv sync --locked failed ($LASTEXITCODE)" }
    } finally {
        Pop-Location
    }
}

function Invoke-VersionSmokeCheck {
    param([string]$ExePath, [string]$ExpectedExact)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    $psi.Arguments = "--version"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    $stdout = $proc.StandardOutput.ReadToEnd().Trim()
    $stderr = $proc.StandardError.ReadToEnd().Trim()
    if (-not $proc.WaitForExit(15000)) {
        $proc.Kill($true)
        throw "Timed out waiting for '$ExePath --version'"
    }
    if ($proc.ExitCode -ne 0) {
        throw "'$ExePath --version' failed (exit=$($proc.ExitCode)): $stderr"
    }
    if ($stdout -ne $ExpectedExact) {
        throw "'$ExePath --version' mismatch: got '$stdout', expected exact '$ExpectedExact'"
    }
    Write-Host "    [OK] $(Split-Path -Leaf $ExePath) --version -> $stdout" -ForegroundColor Green
}

function Assert-ZeroQtFiles {
    param([string]$TargetDir)
    $qtHits = Get-ChildItem -LiteralPath $TargetDir -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '(?i)(pyside6|shiboken6|pyqt5|pyqt6|qt6core|qt6gui|qt6widgets)' }
    if ($qtHits) {
        $names = ($qtHits | Select-Object -First 10 -ExpandProperty FullName) -join "; "
        throw "Zero-Qt bundle verification FAILED in '$TargetDir': $names"
    }
}

$dotnetExe = Get-Command "dotnet" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue
if (-not $dotnetExe) {
    $candDotnet = "C:\Program Files\dotnet\dotnet.exe"
    if (Test-Path -LiteralPath $candDotnet) { $dotnetExe = $candDotnet }
}
if (-not $dotnetExe) {
    throw ".NET 10 SDK (dotnet.exe) not found."
}

$cargoExe = Get-Command "cargo" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue
if (-not $cargoExe) {
    $candCargo = Join-Path $env:USERPROFILE ".cargo\bin\cargo.exe"
    if (Test-Path -LiteralPath $candCargo) { $cargoExe = $candCargo }
}

$rustManifest = Join-Path $RepoRoot "rust\capri-avatar-win\Cargo.toml"
$rustReleaseExe = Join-Path $RepoRoot "rust\capri-avatar-win\target\release\capri-avatar-win.exe"

if (-not $SkipRustBuild) {
    if (-not $cargoExe) { throw "cargo.exe not found." }
    Write-Host "==> [1/4] Building Rust Native Avatar (release, locked)..." -ForegroundColor Cyan
    & $cargoExe build --release --locked --manifest-path $rustManifest
    if ($LASTEXITCODE -ne 0) { throw "Cargo release build failed ($LASTEXITCODE)" }
}
if (-not (Test-Path -LiteralPath $rustReleaseExe)) {
    throw "Missing Rust release binary: $rustReleaseExe"
}

if (-not $SkipBrainBuild) {
    if (-not (Test-Path -LiteralPath $PyInstaller)) {
        throw "PyInstaller missing at $PyInstaller"
    }
    Write-Host "==> [2/4] Building Zero-Qt Headless Python Brain (dist\capri-brain)..." -ForegroundColor Cyan
    Push-Location $RepoRoot
    try {
        & $PyInstaller --clean --noconfirm $BrainSpec
        if ($LASTEXITCODE -ne 0) { throw "PyInstaller capri_brain.spec failed ($LASTEXITCODE)" }
    } finally {
        Pop-Location
    }
}
$brainExe = Join-Path $BrainDistDir "capri-brain.exe"
if (-not (Test-Path -LiteralPath $brainExe)) {
    throw "Missing built Brain executable: $brainExe"
}
Assert-ZeroQtFiles -TargetDir $BrainDistDir
Invoke-VersionSmokeCheck -ExePath $brainExe -ExpectedExact "capri-brain $Version"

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

$modes = if ($PublishMode -eq "both") { @("framework-dependent", "self-contained") } else { @($PublishMode) }
$artifacts = @()

foreach ($mode in $modes) {
    $tag = if ($mode -eq "framework-dependent") { "fd" } else { "sc" }
    $scFlag = if ($mode -eq "self-contained") { "true" } else { "false" }
    $reqDotNet = if ($mode -eq "framework-dependent") { "1" } else { "0" }
    $bundleDir = Join-Path $DistDir "Capri-v$Version-$tag"

    Write-Host ""
    Write-Host "==> [3/4] Publishing Capri.Desktop v$Version ($mode -> $bundleDir)..." -ForegroundColor Cyan
    if (Test-Path -LiteralPath $bundleDir) {
        Remove-Item -LiteralPath $bundleDir -Recurse -Force
    }

    & $dotnetExe publish $DesktopCsproj -c Release -r win-x64 --self-contained $scFlag `
        "-p:Version=$Version" "-p:InformationalVersion=$Version" "-p:IncludeSourceRevisionInInformationalVersion=false" `
        -o $bundleDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish ($mode) failed ($LASTEXITCODE)" }

    # Assemble Zero-Qt Brain, Native Rust Avatar, Sprites & Docs into packaged layout
    $targetBrainDir = Join-Path $bundleDir "brain"
    New-Item -ItemType Directory -Force -Path $targetBrainDir | Out-Null
    Copy-Item -Path (Join-Path $BrainDistDir "*") -Destination $targetBrainDir -Recurse -Force

    Copy-Item -LiteralPath $rustReleaseExe -Destination (Join-Path $bundleDir "capri-avatar-win.exe") -Force

    $spritesDst = Join-Path $bundleDir "assets\sprites_v2"
    New-Item -ItemType Directory -Force -Path $spritesDst | Out-Null
    Copy-Item -Path (Join-Path $RepoRoot "capri\assets\sprites_v2\*") -Destination $spritesDst -Recurse -Force

    foreach ($doc in @("LICENSE", "ASSETS_NOTICE.md", "CHANGELOG.md")) {
        $srcDoc = Join-Path $RepoRoot $doc
        if (Test-Path -LiteralPath $srcDoc) {
            Copy-Item -LiteralPath $srcDoc -Destination (Join-Path $bundleDir $doc) -Force
        }
    }

    Assert-ZeroQtFiles -TargetDir $bundleDir
    Invoke-VersionSmokeCheck -ExePath (Join-Path $bundleDir "Capri.Desktop.exe") -ExpectedExact "capri-desktop $Version"
    Invoke-VersionSmokeCheck -ExePath (Join-Path $targetBrainDir "capri-brain.exe") -ExpectedExact "capri-brain $Version"
    Invoke-VersionSmokeCheck -ExePath (Join-Path $bundleDir "capri-avatar-win.exe") -ExpectedExact "capri-avatar-win $Version"

    $totalBytes = (Get-ChildItem -LiteralPath $bundleDir -Recurse -File | Measure-Object -Property Length -Sum).Sum
    Write-Host ("    Unpacked bundle size ($tag): {0:N0} bytes ({1:N2} MiB)" -f $totalBytes, ($totalBytes / 1MB)) -ForegroundColor White

    if (-not $SkipPortableZip) {
        $zipPath = Join-Path $DistDir "Capri-Win-v$Version-$tag-Portable.zip"
        if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
        Compress-Archive -Path (Join-Path $bundleDir "*") -DestinationPath $zipPath -CompressionLevel Optimal
        $zipLen = (Get-Item -LiteralPath $zipPath).Length
        Write-Host ("    Portable ZIP ($tag): {0:N0} bytes ({1:N2} MiB) -> {2}" -f $zipLen, ($zipLen / 1MB), $zipPath) -ForegroundColor White
        $artifacts += $zipPath
    }

    if (-not $SkipInstaller) {
        if (-not $iscc) {
            Write-Warning "Inno Setup 6 (ISCC.exe) not found; skipped Setup.exe ($tag)."
        } else {
            $outName = "Capri-Win-v$Version-$tag-Setup"
            $relSrcDir = "..\..\dist\Capri-v$Version-$tag"
            & $iscc "/DMyAppVersion=$Version" "/DSourceDir=$relSrcDir" "/DOutputName=$outName" "/DRequireDotNetDesktop10=$reqDotNet" $IssFile
            if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed ($tag) with exit $LASTEXITCODE" }
            $setupExe = Join-Path $DistDir "$outName.exe"
            if (Test-Path -LiteralPath $setupExe) {
                $setupLen = (Get-Item -LiteralPath $setupExe).Length
                Write-Host ("    Setup EXE ($tag):    {0:N0} bytes ({1:N2} MiB) -> {2}" -f $setupLen, ($setupLen / 1MB), $setupExe) -ForegroundColor White
                $artifacts += $setupExe
            }
        }
    }
}

Write-Host ""
Write-Host "==> [4/4] Writing dist\SHA256SUMS-v$Version.txt..." -ForegroundColor Cyan
$hashLines = @()
foreach ($art in $artifacts) {
    if (Test-Path -LiteralPath $art) {
        $h = (Get-FileHash -LiteralPath $art -Algorithm SHA256).Hash.ToLowerInvariant()
        $hashLines += "$h  $(Split-Path -Leaf $art)"
    }
}
$sumsPath = Join-Path $DistDir "SHA256SUMS-v$Version.txt"
[System.IO.File]::WriteAllLines($sumsPath, $hashLines, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "v$Version build pipeline complete!" -ForegroundColor Green
$hashLines | ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }
