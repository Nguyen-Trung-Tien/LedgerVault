# Audit NuGet vulnerabilities, blocking async calls (.Result/.Wait()), and forbidden Emoji in UI (read-only)
param(
    [string]$Solution = "LedgerVault.sln",
    [string]$SrcPath = "src"
)

$hasFailure = $false

# 1. Scan blocking calls (.Result / .Wait() / .GetAwaiter().GetResult()) and Emoji in src/
if (Test-Path $SrcPath) {
    $blockingPatterns = @('\.Result\b', '\.Wait\(', 'GetAwaiter\(\)\.GetResult\(\)')
    $blockingHits = Get-ChildItem -Path $SrcPath -Recurse -Filter "*.cs" | Select-String -Pattern $blockingPatterns
    if ($blockingHits) {
        $hasFailure = $true
        $blockingHits | ForEach-Object { Write-Host "[BLOCKING] $($_.Path):$($_.LineNumber): $($_.Line.Trim())" -ForegroundColor Red }
    } else {
        Write-Host "[OK] Zero blocking .Result/.Wait() calls found." -ForegroundColor Green
    }

    # Detect surrogate-pair emoji (U+1F000..U+1FFFF) and common symbol emoji (U+2600..U+27BF)
    $emojiPattern = '[\uD83C-\uDBFF][\uDC00-\uDFFF]|[\u2600-\u27BF]'
    $uiFiles = Get-ChildItem -Path $SrcPath -Recurse -Include "*.xaml", "*.resw", "*.cs"
    $emojiHits = $uiFiles | Select-String -Pattern $emojiPattern
    if ($emojiHits) {
        $hasFailure = $true
        $emojiHits | ForEach-Object { Write-Host "[EMOJI] $($_.Path):$($_.LineNumber): $($_.Line.Trim())" -ForegroundColor Red }
    } else {
        Write-Host "[OK] Zero forbidden Emoji found in UI/source." -ForegroundColor Green
    }
} else {
    Write-Host "[INFO] '$SrcPath' not created yet (Phase 0). Static blocking/emoji scan skipped."
}

# 2. Run NuGet vulnerability audit if solution exists
if (Test-Path $Solution) {
    dotnet list $Solution package --vulnerable --include-transitive
    if ($LASTEXITCODE -ne 0) {
        $hasFailure = $true
    }
} else {
    Write-Host "[INFO] '$Solution' not created yet (Phase 0). NuGetAudit skipped."
}

if ($hasFailure) { exit 1 }
exit 0
