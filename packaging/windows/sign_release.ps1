<#
.SYNOPSIS
    CAPRI-WIN // Windows Authenticode Binary Signing & SHA-256 Checksum Helper.

.DESCRIPTION
    Signs Windows binaries (`Capri.exe`, `Capri-Win-v*-Setup.exe`) using SHA-256 Authenticode
    with RFC 3161 timestamping (`http://timestamp.digicert.com`).

    Supports 3 modes:
      1. Production Windows Cert Store certificate:
         .\packaging\windows\sign_release.ps1 -Files dist\Capri\Capri.exe -CertThumbprint "<SHA1_THUMBPRINT>"
      2. Production PFX file (e.g. CI/CD secret or Certum/DigiCert/SignPath):
         .\packaging\windows\sign_release.ps1 -Files dist\Capri\Capri.exe -PfxPath cert.pfx -PfxPassword $env:CAPRI_PFX_PASS
      3. Local self-signed dev/beta code-signing certificate (auto-creates in Cert:\CurrentUser\My and exports .cer):
         .\packaging\windows\sign_release.ps1 -Files dist\Capri\Capri.exe -SelfSigned

    NOTE: Self-signed certificates provide tamper-evident integrity and run cleanly on machines
    where the exported `.cer` is trusted, while public zero-SmartScreen distribution requires
    a trusted CA certificate (e.g. SignPath.io free OSS plan, Azure Trusted Signing, or DigiCert/Certum).
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string[]]$Files,

    [string]$CertThumbprint = "",
    [string]$PfxPath = "",
    [string]$PfxPassword = "",
    [switch]$SelfSigned,
    [string]$CertSubject = "CN=Capri-Win Dev Code Signing",
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"

function Resolve-CodeSigningCert {
    if ($CertThumbprint) {
        $thumb = $CertThumbprint.Replace(" ", "").ToUpperInvariant()
        $cert = Get-ChildItem -Path "Cert:\CurrentUser\My\$thumb" -ErrorAction SilentlyContinue
        if (-not $cert) {
            $cert = Get-ChildItem -Path "Cert:\LocalMachine\My\$thumb" -ErrorAction SilentlyContinue
        }
        if (-not $cert) {
            throw "Certificate with thumbprint '$thumb' not found in CurrentUser\My or LocalMachine\My."
        }
        return $cert
    }

    if ($PfxPath) {
        if (-not (Test-Path -LiteralPath $PfxPath)) {
            throw "PFX file not found: $PfxPath"
        }
        $secPass = if ($PfxPassword) { ConvertTo-SecureString -String $PfxPassword -AsPlainText -Force } else { New-Object System.Security.SecureString }
        return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(
            (Resolve-Path -LiteralPath $PfxPath).Path,
            $secPass,
            [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable
        )
    }

    if ($SelfSigned) {
        $existing = Get-ChildItem -Path "Cert:\CurrentUser\My" -CodeSigningCert |
            Where-Object { $_.Subject -eq $CertSubject -and $_.NotAfter -gt (Get-Date).AddDays(7) } |
            Sort-Object NotAfter -Descending |
            Select-Object -First 1
        if ($existing) {
            Write-Host "[sign] Using existing local self-signed cert: $($existing.Thumbprint)" -ForegroundColor Cyan
            return $existing
        }
        Write-Host "[sign] Creating local self-signed CodeSigningCert ($CertSubject)..." -ForegroundColor Cyan
        $created = New-SelfSignedCertificate `
            -Type CodeSigningCert `
            -Subject $CertSubject `
            -CertStoreLocation "Cert:\CurrentUser\My" `
            -KeyAlgorithm RSA `
            -KeyLength 3072 `
            -HashAlgorithm SHA256 `
            -NotAfter (Get-Date).AddYears(3)
        Write-Host "[sign] Created cert thumbprint: $($created.Thumbprint)" -ForegroundColor Green
        return $created
    }

    throw "Specify one of: -CertThumbprint <thumb>, -PfxPath <file.pfx>, or -SelfSigned."
}

$cert = Resolve-CodeSigningCert

# Export public .cer next to dist/ for local verification / tester trust instructions when self-signed
if ($SelfSigned) {
    $distDir = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) "dist"
    if (-not (Test-Path -LiteralPath $distDir)) {
        New-Item -ItemType Directory -Path $distDir -Force | Out-Null
    }
    $cerOut = Join-Path $distDir "Capri-Win-DevSigning.cer"
    Export-Certificate -Cert $cert -FilePath $cerOut -Force | Out-Null
    Write-Host "[sign] Exported public cert: $cerOut" -ForegroundColor DarkGray
}

foreach ($f in $Files) {
    if (-not (Test-Path -LiteralPath $f)) {
        throw "Target binary not found for signing: $f"
    }
    $resolved = (Resolve-Path -LiteralPath $f).Path
    Write-Host "[sign] Signing $resolved ..." -ForegroundColor Cyan
    $sig = $null
    $lastErr = $null
    for ($attempt = 1; $attempt -le 6; $attempt++) {
        try {
            $sig = Set-AuthenticodeSignature -FilePath $resolved -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $TimestampUrl
            if ($sig -and ($sig.Status -eq "Valid" -or $sig.Status -eq "UnknownError")) {
                break
            }
            # If timestamp server rejected/failed (Status=NotSigned / Unknown), retry without timestamp
            $sig = Set-AuthenticodeSignature -FilePath $resolved -Certificate $cert -HashAlgorithm SHA256
            if ($sig -and ($sig.Status -eq "Valid" -or $sig.Status -eq "UnknownError")) {
                break
            }
        } catch {
            $lastErr = $_
            if ($attempt -eq 6) {
                throw
            }
            Start-Sleep -Milliseconds 600
        }
    }
    if (-not $sig -or ($sig.Status -ne "Valid" -and $sig.Status -ne "UnknownError")) {
        throw "Authenticode signing failed for $resolved (status=$($sig.Status), msg=$($sig.StatusMessage), err=$lastErr)"
    }
    Write-Host "[sign] Signed OK: $resolved (Status=$($sig.Status), Signer=$($sig.SignerCertificate.Thumbprint))" -ForegroundColor Green
}
