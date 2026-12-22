# Sinh nhanh file release note theo đúng template riêng của từng version
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [ValidateSet("v1.0", "v1.1", "v1.2", "v2.0", "hotfix")]
    [string]$Type,

    [string]$OutDir = "docs/releases"
)

$ErrorActionPreference = "Stop"

$skillRoot = Split-Path -Parent $PSScriptRoot
$templateMap = @{
    "v1.0"   = "v1.0-ga-launch.md"
    "v1.1"   = "v1.1-feature-update.md"
    "v1.2"   = "v1.2-polish-perf.md"
    "v2.0"   = "v2.0-major-upgrade.md"
    "hotfix" = "v1.x.y-hotfix.md"
}

$templatePath = Join-Path (Join-Path $skillRoot "examples") $templateMap[$Type]
if (-not (Test-Path $templatePath)) {
    throw "Không tìm thấy template: $templatePath"
}

$cleanVersion = $Version.TrimStart("v", "V")
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$outPath = Join-Path $OutDir "v$cleanVersion.md"

if (Test-Path $outPath) {
    throw "File đã tồn tại: $outPath (hãy xóa hoặc đổi phiên bản để tránh ghi đè)."
}

$content = Get-Content -Path $templatePath -Raw -Encoding UTF8
$content = $content.Replace("1.0.0", $cleanVersion).Replace("v1.x.y", "v$cleanVersion")
Set-Content -Path $outPath -Value $content -Encoding UTF8

Write-Host "[OK] Đã tạo $outPath từ template $($templateMap[$Type])." -ForegroundColor Green
