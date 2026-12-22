# Verify SQL migrations contain no REAL/FLOAT/DOUBLE columns (read-only)
param([string]$MigrationsPath = "database/migrations")

if (-not (Test-Path $MigrationsPath)) {
    Write-Host "[INFO] '$MigrationsPath' not created yet (Phase 0). Check skipped."
    exit 0
}

$hits = Get-ChildItem -Path $MigrationsPath -Recurse -Filter "*.sql" | Select-String -Pattern '\b(REAL|FLOAT|DOUBLE)\b'
if ($hits) {
    $hits | ForEach-Object { Write-Host "[FORBIDDEN TYPE] $($_.Path):$($_.LineNumber): $($_.Line.Trim())" -ForegroundColor Red }
    exit 1
}
Write-Host "[OK] Zero REAL/FLOAT/DOUBLE columns found in migrations." -ForegroundColor Green
