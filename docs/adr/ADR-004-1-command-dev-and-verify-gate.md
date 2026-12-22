# ADR-004: 1-Command Dev & Automated Verify Gate

- **Status:** Accepted
- **Date:** 2026-12-22
- **Related:** [07-roadmap-implementation.md](../07-roadmap-implementation.md), [04-git-quality-gates.md](../../.agents/rules/04-git-quality-gates.md)

## Context
Dự án `LedgerVault` khóa cứng nhiều tiêu chuẩn chất lượng (`Nullable=enable`, `TreatWarningsAsErrors=true`, `NuGetAudit`, cấm `float`/`double`/`REAL` cho tiền tệ, cấm `.Result`/`.Wait()`, cấm `WebView2`, đồng bộ i18n `vi`/`en`). Nếu kiểm tra thủ công, lỗi rất dễ lọt qua giữa các Phase và các Vertical Slices.

## Decision
Chuẩn hóa 2 script PowerShell tại gốc repo (khởi tạo ở đầu Phase 1):
1. **`scripts/dev.ps1` (1-Command Dev):**
   - Khôi phục gói, build `Debug` cấu hình `x64` và khởi chạy `LedgerVault.App.WinUI`.
2. **`scripts/verify.ps1` (Automated Verify Gate — fail-fast):**
   - `dotnet restore LedgerVault.sln --locked-mode`
   - `dotnet build LedgerVault.sln -c Release --no-restore` (tự động fail trên warnings và `NU1902;NU1903;NU1904`).
   - `dotnet test LedgerVault.sln -c Release --no-build`.
   - `dotnet list LedgerVault.sln package --vulnerable --include-transitive` (fail nếu phát hiện lỗ hổng Moderate/High/Critical).
   - Kiểm tra tĩnh tự động (static checks):
     - Cấm `float`/`double`/`REAL` trong `LedgerVault.Domain` và `database/migrations/`.
     - Cấm `.Result` / `.Wait()` trong `src/`.
     - Cấm tham chiếu `WebView2` trong toàn bộ `*.csproj` và `Directory.Packages.props`.
     - Kiểm tra đồng bộ key 1-1 giữa `Strings/vi/Resources.resw` và `Strings/en/Resources.resw`.

## Consequences
- **Tích cực:** Mọi commit, PR và cổng chuyển Phase đều được kiểm chứng lặp lại bằng 1 lệnh duy nhất (`powershell -ExecutionPolicy Bypass -File scripts/verify.ps1`).
- **Đánh đổi:** Thời gian chạy full verify (`~30–90s`) lâu hơn build incremental nhưng ngăn chặn triệt để hồi quy bảo mật và kiến trúc.
