# Check XAML for hardcoded HEX colors or forbidden WebView2 usage (read-only)
param([string]$RootPath = "src")

if (-not (Test-Path $RootPath)) {
    Write-Host "[INFO] '$RootPath' not created yet (Phase 0). Check skipped."
    exit 0
}

$xamlFiles = Get-ChildItem -Path $RootPath -Recurse -Filter "*.xaml" | Where-Object { $_.Name -notmatch "Theme\.xaml$" }
$hexHits = $xamlFiles | Select-String -Pattern '#[0-9A-Fa-f]{6,8}'
$webViewHits = $xamlFiles | Select-String -Pattern 'WebView2'

if ($hexHits -or $webViewHits) {
    if ($hexHits) { $hexHits | ForEach-Object { Write-Host "[HEX] $($_.Path):$($_.LineNumber): $($_.Line.Trim())" -ForegroundColor Red } }
    if ($webViewHits) { $webViewHits | ForEach-Object { Write-Host "[WEBVIEW2] $($_.Path):$($_.LineNumber): $($_.Line.Trim())" -ForegroundColor Red } }
    exit 1
}
Write-Host "[OK] Zero hardcoded HEX or WebView2 references found." -ForegroundColor Green
