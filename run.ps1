param(
    [ValidateSet("desktop", "cli", "doctor", "v03")]
    [string]$Mode = "desktop"
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Python = Join-Path $Root ".venv\Scripts\python.exe"
$env:PYTHONUTF8 = "1"

if (-not (Test-Path $Python)) {
    Write-Host "Virtualenv not found at $Python." -ForegroundColor Red
    Write-Host "Run: uv venv .venv --python 3.12; uv sync --locked --extra all --extra test --group build" -ForegroundColor Yellow
    Read-Host "Press Enter to exit"
    exit 1
}

try {
    switch ($Mode) {
        "cli"    { & $Python -m capri.cli }
        "doctor" { & $Python -m capri.cli --doctor; Read-Host "Press Enter to exit" }
        { $_ -in "desktop", "v03" } {
            $wpfExe = Join-Path $Root "desktop\Capri.Desktop\bin\Release\net10.0-windows\Capri.Desktop.exe"
            if (-not (Test-Path $wpfExe)) {
                $dn = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue
                if (-not $dn) { $dn = "C:\Program Files\dotnet\dotnet.exe" }
                & $dn build (Join-Path $Root "desktop\Capri.Desktop.sln") -c Release
                if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
            }
            Start-Process -FilePath $wpfExe -WorkingDirectory $Root
        }
    }
} catch {
    Write-Host "Launch error: $_" -ForegroundColor Red
    Read-Host "Press Enter to exit"
    exit 1
}
