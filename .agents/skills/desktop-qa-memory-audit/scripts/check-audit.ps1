# Check NuGet vulnerabilities and build readiness (read-only)
param([string]$Solution = "LedgerVault.sln")

if (-not (Test-Path $Solution)) {
    Write-Host "[INFO] '$Solution' not created yet (Phase 0). Audit skipped."
    exit 0
}

dotnet list $Solution package --vulnerable --include-transitive
exit $LASTEXITCODE
