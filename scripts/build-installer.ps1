# LedgerVault Installer Build Script
# Publishes self-contained win-x64 app and compiles Inno Setup installer.
param(
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $repoRoot "Directory.Build.props"
$projPath = Join-Path $repoRoot "src\LedgerVault.App.WinUI\LedgerVault.App.WinUI.csproj"
$publishDir = Join-Path $repoRoot "artifacts\publish\win-x64"
$issPath = Join-Path $repoRoot "installer\LedgerVault.iss"
$installerOutDir = Join-Path $repoRoot "artifacts\installer"

[xml]$propsXml = Get-Content $propsPath
$version = ($propsXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($version)) {
    $version = "1.1.0"
}

Write-Host "[1/3] LedgerVault version: $version" -ForegroundColor Cyan

# Ensure brand assets exist
if (-not (Test-Path (Join-Path $repoRoot "installer\assets\wizard-sidebar.bmp"))) {
    Write-Host "      Brand assets missing; running generate-brand-assets.ps1..." -ForegroundColor Yellow
    & (Join-Path $PSScriptRoot "generate-brand-assets.ps1")
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if (-not $SkipPublish) {
    Write-Host "[2/3] Publishing win-x64 self-contained build..." -ForegroundColor Cyan
    & dotnet publish $projPath -c Release -r win-x64 -p:Platform=x64 --self-contained true -o $publishDir
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} else {
    Write-Host "[2/3] Skipping dotnet publish (-SkipPublish)." -ForegroundColor Yellow
}

Write-Host "[3/3] Locating Inno Setup Compiler (ISCC.exe)..." -ForegroundColor Cyan
$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 7\ISCC.exe"),
    "C:\Program Files\Inno Setup 7\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 7\ISCC.exe",
    (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
) | Where-Object { $_ -and (Test-Path $_) }

$iscc = $isccCandidates | Select-Object -First 1
if (-not $iscc) {
    Write-Host "[BLOCKED] Inno Setup 6 (ISCC.exe) is not installed on this machine." -ForegroundColor Yellow
    Write-Host "          Install it with: winget install JRSoftware.InnoSetup" -ForegroundColor Yellow
    Write-Host "          Then re-run: .\scripts\build-installer.ps1 -SkipPublish" -ForegroundColor Yellow
    exit 2
}

New-Item -ItemType Directory -Force -Path $installerOutDir | Out-Null
Write-Host "      Compiling $issPath using $iscc..." -ForegroundColor Cyan
& $iscc "/DMyAppVersion=$version" "/DPublishDir=$publishDir" $issPath
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$outputExe = Join-Path $installerOutDir "LedgerVault-Setup-$version-x64.exe"
if (Test-Path $outputExe) {
    $sizeMb = [Math]::Round((Get-Item $outputExe).Length / 1MB, 2)
    $sha256 = (Get-FileHash -Path $outputExe -Algorithm SHA256).Hash.ToLowerInvariant()
    $sumsPath = Join-Path $installerOutDir "SHA256SUMS.txt"
    "$sha256  $(Split-Path -Leaf $outputExe)" | Out-File -FilePath $sumsPath -Encoding ascii
    Write-Host "[OK] Installer built: $outputExe ($sizeMb MB)" -ForegroundColor Green
    Write-Host "[OK] Checksum written: $sumsPath" -ForegroundColor Green
} else {
    Write-Host "[FAIL] Expected installer output not found: $outputExe" -ForegroundColor Red
    exit 1
}
