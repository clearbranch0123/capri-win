param(
    [ValidateSet("deck", "avatar", "cli", "ask", "doctor")]
    [string]$Mode = "deck"
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Python = Join-Path $Root ".venv\Scripts\python.exe"
$PythonW = Join-Path $Root ".venv\Scripts\pythonw.exe"
$env:PYTHONUTF8 = "1"

if (-not (Test-Path $Python)) {
    Write-Host "Virtualenv not found at $Python." -ForegroundColor Red
    Write-Host "Run: uv venv .venv; uv pip install -e '.[all,test]'" -ForegroundColor Yellow
    Read-Host "Press Enter to exit"
    exit 1
}

try {
    switch ($Mode) {
        "deck"   { Start-Process -FilePath $PythonW -ArgumentList "-m", "capri.ui.cyberdeck" -WorkingDirectory $Root }
        "ask"    { Start-Process -FilePath $PythonW -ArgumentList "-m", "capri.ui.cyberdeck", "--ask" -WorkingDirectory $Root }
        "avatar" { Start-Process -FilePath $PythonW -ArgumentList "-m", "capri.ui.overlay" -WorkingDirectory $Root }
        "cli"    { & $Python -m capri.cli }
        "doctor" { & $Python -m capri.cli --doctor; Read-Host "Press Enter to exit" }
    }
} catch {
    Write-Host "Launch error: $_" -ForegroundColor Red
    Read-Host "Press Enter to exit"
    exit 1
}
