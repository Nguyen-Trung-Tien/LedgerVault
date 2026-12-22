# Compare keys between Strings/vi/Resources.resw, Strings/en/Resources.resw, and C# usages
param(
    [string]$ViPath = "Strings/vi/Resources.resw",
    [string]$EnPath = "Strings/en/Resources.resw",
    [string]$SourceRoot = "src/LedgerVault.App.WinUI"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $ViPath) -or -not (Test-Path $EnPath)) {
    Write-Host "[INFO] Resource files not created yet. Check skipped."
    exit 0
}

[xml]$viXml = Get-Content $ViPath -Raw -Encoding UTF8
[xml]$enXml = Get-Content $EnPath -Raw -Encoding UTF8

$viMap = @{}
$enMap = @{}
$hasError = $false

foreach ($d in $viXml.root.data) {
    if ($viMap.ContainsKey($d.name)) { Write-Host "[DUPLICATE in vi] $($d.name)" -ForegroundColor Red; $hasError = $true }
    $viMap[$d.name] = $d.value
    if ([string]::IsNullOrWhiteSpace($d.value)) { Write-Host "[EMPTY in vi] $($d.name)" -ForegroundColor Red; $hasError = $true }
}
foreach ($d in $enXml.root.data) {
    if ($enMap.ContainsKey($d.name)) { Write-Host "[DUPLICATE in en] $($d.name)" -ForegroundColor Red; $hasError = $true }
    $enMap[$d.name] = $d.value
    if ([string]::IsNullOrWhiteSpace($d.value)) { Write-Host "[EMPTY in en] $($d.name)" -ForegroundColor Red; $hasError = $true }
}

$missingInEn = @($viMap.Keys | Where-Object { -not $enMap.ContainsKey($_) } | Sort-Object)
$missingInVi = @($enMap.Keys | Where-Object { -not $viMap.ContainsKey($_) } | Sort-Object)

if ($missingInEn.Count -gt 0) {
    $missingInEn | ForEach-Object { Write-Host "[MISSING in en] $_" -ForegroundColor Red }
    $hasError = $true
}
if ($missingInVi.Count -gt 0) {
    $missingInVi | ForEach-Object { Write-Host "[MISSING in vi] $_" -ForegroundColor Red }
    $hasError = $true
}

if (Test-Path $SourceRoot) {
    $pattern = '\.(?:GetString|Format|GetErrorMessage)\(\s*"([^"]+)"'
    $usedKeys = [System.Collections.Generic.HashSet[string]]::new()
    Get-ChildItem $SourceRoot -Filter "*.cs" -Recurse | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } | ForEach-Object {
        $content = Get-Content $_.FullName -Raw -Encoding UTF8
        foreach ($m in [regex]::Matches($content, $pattern)) {
            [void]$usedKeys.Add($m.Groups[1].Value)
        }
    }

    $missingFromResw = @($usedKeys | Where-Object { -not $viMap.ContainsKey($_) -or -not $enMap.ContainsKey($_) } | Sort-Object)
    if ($missingFromResw.Count -gt 0) {
        $missingFromResw | ForEach-Object { Write-Host "[USED IN CODE BUT MISSING IN RESW] $_" -ForegroundColor Red }
        $hasError = $true
    }
}

if ($hasError) {
    exit 1
}

Write-Host "[OK] vi and en resource keys are valid, non-empty, and cover all code usages ($($viMap.Count) keys)." -ForegroundColor Green
