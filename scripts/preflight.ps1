# LedgerVault Preflight Check (Phase 1)
$ErrorActionPreference = "Stop"

Write-Host "[PREFLIGHT] Checking environment for LedgerVault..." -ForegroundColor Cyan

# 1. OS check
if ($env:OS -ne "Windows_NT") {
    Write-Host "[FAIL] LedgerVault WinUI 3 requires Windows 10/11." -ForegroundColor Red
    exit 1
}

# 2. Required repository files
$requiredFiles = @("LedgerVault.sln", "Directory.Build.props", "Directory.Packages.props", "global.json")
foreach ($file in $requiredFiles) {
    if (-not (Test-Path $file)) {
        Write-Host "[FAIL] Missing required file: $file" -ForegroundColor Red
        exit 1
    }
}

# 3. .NET 10 SDK check
$sdks = & dotnet --list-sdks 2>$null
if (-not ($sdks | Where-Object { $_ -match '^10\.' })) {
    Write-Host "[FAIL] .NET 10 LTS SDK is required but was not found." -ForegroundColor Red
    exit 1
}
$activeSdk = & dotnet --version
Write-Host "[OK] .NET SDK: $activeSdk" -ForegroundColor Green

# 4. LocalAppData write check (STANDARD_USER)
$appDataRoot = Join-Path $env:LOCALAPPDATA "LedgerVault"
try {
    New-Item -ItemType Directory -Path $appDataRoot -Force | Out-Null
    $probe = Join-Path $appDataRoot ".preflight-probe"
    Set-Content -Path $probe -Value "ok" -Encoding ASCII
    Remove-Item -Path $probe -Force
    Write-Host "[OK] Writable AppData: $appDataRoot" -ForegroundColor Green
} catch {
    Write-Host "[FAIL] Cannot write to $appDataRoot : $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

Write-Host "[PREFLIGHT] Passed." -ForegroundColor Green
