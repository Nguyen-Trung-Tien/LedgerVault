# LedgerVault 1-Command Dev Launcher (Phase 1)
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    & (Join-Path $PSScriptRoot "preflight.ps1")
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "[DEV] Restoring and building LedgerVault.App.WinUI (Debug, win-x64)..." -ForegroundColor Cyan
    & dotnet build "src\LedgerVault.App.WinUI\LedgerVault.App.WinUI.csproj" -c Debug -p:Platform=x64 -r win-x64
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $exePath = Get-ChildItem -Path "src\LedgerVault.App.WinUI\bin" -Recurse -Filter "LedgerVault.App.WinUI.exe" |
        Where-Object { $_.FullName -match '\\Debug\\' } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName

    if (-not $exePath) {
        Write-Host "[FAIL] Built executable LedgerVault.App.WinUI.exe not found." -ForegroundColor Red
        exit 1
    }

    Write-Host "[DEV] Launching $exePath" -ForegroundColor Green
    Start-Process -FilePath $exePath
} finally {
    Pop-Location
}
