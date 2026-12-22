# ADR-004: 1-Command Dev & Automated Verify Gate

- **Status:** Accepted
- **Date:** 2026-12-22

## Context
Một ứng dụng Desktop bảo mật cao với nhiều rule (Clean Architecture, `TreatWarningsAsErrors`, `NuGetAudit`, không `REAL`/`float`, đồng bộ `i18n`) cần một cổng kiểm tra duy nhất (`verify`) để cả lập trình viên lẫn AI agent chạy trước khi commit hoặc chuyển Phase.

## Decision
Thiết lập 2 script PowerShell chuẩn tại gốc repository (sẽ được khởi tạo ở đầu Phase 1):
1. **`scripts/dev.ps1` (1-Command Dev):** Khôi phục package, build Debug cấu hình x64 và khởi chạy `LedgerVault.App.WinUI`.
2. **`scripts/verify.ps1` (Cổng chất lượng bắt buộc):** Chạy tuần tự và dừng ngay (fail-fast) nếu có bất kỳ lỗi nào:
   - `dotnet restore LedgerVault.sln --locked-mode` (hoặc restore bình thường nếu chưa sinh lockfile).
   - `dotnet build LedgerVault.sln -c Release --no-restore` *(đã bật `Nullable=enable`, `TreatWarningsAsErrors=true`, `NuGetAudit`, fail trên `NU1902;NU1903;NU1904`)*.
   - `dotnet test LedgerVault.sln -c Release --no-build`.
   - `dotnet list LedgerVault.sln package --vulnerable --include-transitive` *(fail nếu phát hiện lỗ hổng Moderate/High/Critical)*.
   - Kiểm tra tĩnh tự động (regex checks):
     - Cấm `float`/`double`/`REAL` trong `LedgerVault.Domain` và `migrations/`.
     - Cấm `.Result` / `.Wait()` trong `src/`.
     - Kiểm tra đồng bộ key `Strings/vi/Resources.resw` ↔ `Strings/en/Resources.resw`.

## Consequences
- **Tích cực:** Mọi PR/commit/phase đều có bằng chứng kiểm chứng lặp lại được bằng 1 lệnh duy nhất `pwsh scripts/verify.ps1` (hoặc `powershell -File scripts/verify.ps1`).
- **Đánh đổi:** Thời gian chạy `verify` đầy đủ dài hơn build incremental (khoảng 30–90 giây tùy CPU), nhưng loại bỏ gần như toàn bộ lỗi regression bảo mật và kiến trúc.
