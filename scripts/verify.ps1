# LedgerVault Full Quality Gate
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    & (Join-Path $PSScriptRoot "preflight.ps1")
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "`n[1/6] Building LedgerVault.sln (Release, TreatWarningsAsErrors, NuGetAudit)..." -ForegroundColor Cyan
    & dotnet build "LedgerVault.sln" -c Release -p:Platform=x64
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "`n[2/6] Checking NuGet vulnerabilities (including transitive)..." -ForegroundColor Cyan
    $vulnOutput = & dotnet list "LedgerVault.sln" package --vulnerable --include-transitive 2>&1 | Out-String
    Write-Host $vulnOutput
    if ($LASTEXITCODE -ne 0 -or $vulnOutput -match 'has the following vulnerable packages') {
        Write-Host "[FAIL] Vulnerable packages detected." -ForegroundColor Red
        exit 1
    }

    Write-Host "`n[3/6] Checking i18n synchronization (vi <-> en)..." -ForegroundColor Cyan
    & ".agents\skills\i18n-sync\scripts\check-i18n-sync.ps1"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "`n[4/6] Checking SQL migrations for forbidden float/double/REAL types..." -ForegroundColor Cyan
    & ".agents\skills\db-migration-safe\scripts\check-migration-types.ps1"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "`n[5/6] Running static hygiene checks (.Result/.Wait, Domain float/double, WebView2 code refs)..." -ForegroundColor Cyan
    $blockingHits = Get-ChildItem -Path "src" -Recurse -Filter "*.cs" |
        Select-String -Pattern '\.(Result(?!<)|Wait)\b|\.GetAwaiter\(\)\.GetResult\(\)'
    if ($blockingHits) {
        $blockingHits | ForEach-Object { Write-Host "[FORBIDDEN BLOCKING CALL] $($_.Path):$($_.LineNumber): $($_.Line.Trim())" -ForegroundColor Red }
        exit 1
    }

    $domainFloatHits = Get-ChildItem -Path "src\LedgerVault.Domain" -Recurse -Filter "*.cs" |
        Select-String -Pattern '\b(float|double)\b' |
        Where-Object { $_.Line -notmatch '^\s*//' }
    if ($domainFloatHits) {
        $domainFloatHits | ForEach-Object { Write-Host "[FORBIDDEN FLOAT IN DOMAIN] $($_.Path):$($_.LineNumber): $($_.Line.Trim())" -ForegroundColor Red }
        exit 1
    }

    $webViewHits = Get-ChildItem -Path "src" -Recurse -Include "*.cs", "*.xaml", "*.csproj" |
        Select-String -Pattern '\bWebView2\b'
    if ($webViewHits) {
        $webViewHits | ForEach-Object { Write-Host "[FORBIDDEN WEBVIEW2] $($_.Path):$($_.LineNumber): $($_.Line.Trim())" -ForegroundColor Red }
        exit 1
    }
    Write-Host "[OK] Static hygiene checks passed." -ForegroundColor Green

    Write-Host "`n[6/6] Running Unit, Integration, and Architecture tests..." -ForegroundColor Cyan
    & dotnet test "tests\LedgerVault.Tests.Unit\LedgerVault.Tests.Unit.csproj" -c Release --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & dotnet test "tests\LedgerVault.Tests.Integration\LedgerVault.Tests.Integration.csproj" -c Release --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & dotnet test "tests\LedgerVault.Tests.Architecture\LedgerVault.Tests.Architecture.csproj" -c Release --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "`n[VERIFY PASSED] All quality gates succeeded." -ForegroundColor Green
} finally {
    Pop-Location
}
