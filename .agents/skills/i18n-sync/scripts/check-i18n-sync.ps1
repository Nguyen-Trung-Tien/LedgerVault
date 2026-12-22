# Compare keys between Strings/vi/Resources.resw and Strings/en/Resources.resw (read-only)
param(
    [string]$ViPath = "Strings/vi/Resources.resw",
    [string]$EnPath = "Strings/en/Resources.resw"
)

if (-not (Test-Path $ViPath) -or -not (Test-Path $EnPath)) {
    Write-Host "[INFO] Resource files not created yet (Phase 0). Check skipped."
    exit 0
}

[xml]$viXml = Get-Content $ViPath
[xml]$enXml = Get-Content $EnPath
$viKeys = @($viXml.root.data | ForEach-Object { $_.name } | Sort-Object -Unique)
$enKeys = @($enXml.root.data | ForEach-Object { $_.name } | Sort-Object -Unique)

$missingInEn = $viKeys | Where-Object { $_ -notin $enKeys }
$missingInVi = $enKeys | Where-Object { $_ -notin $viKeys }

if ($missingInEn -or $missingInVi) {
    $missingInEn | ForEach-Object { Write-Host "[MISSING in en] $_" -ForegroundColor Red }
    $missingInVi | ForEach-Object { Write-Host "[MISSING in vi] $_" -ForegroundColor Red }
    exit 1
}
Write-Host "[OK] vi and en resource keys are synchronized ($($viKeys.Count) keys)." -ForegroundColor Green
