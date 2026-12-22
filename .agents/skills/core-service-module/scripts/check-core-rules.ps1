# Check forbidden float/double and blocking calls in Core layers (read-only)
param([string]$RootPath = "src")

if (-not (Test-Path $RootPath)) {
    Write-Host "[INFO] '$RootPath' not created yet (Phase 0). Check skipped."
    exit 0
}

$patterns = @('\bfloat\b', '\bdouble\b', '\.Result\b', '\.Wait\(', 'GetAwaiter\(\)\.GetResult\(\)')
$hits = Get-ChildItem -Path $RootPath -Recurse -Filter "*.cs" | Select-String -Pattern $patterns
if ($hits) {
    $hits | ForEach-Object { Write-Host "$($_.Path):$($_.LineNumber): $($_.Line.Trim())" -ForegroundColor Red }
    exit 1
}
Write-Host "[OK] Zero forbidden float/double or blocking async calls found." -ForegroundColor Green
