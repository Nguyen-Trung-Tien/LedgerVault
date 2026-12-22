# ADR-001: Desktop Topology, .NET 10 LTS Runtime & Security Policy

- **Status:** Accepted
- **Date:** 2026-12-22
- **Related:** [00-project-brief.md](../00-project-brief.md), [02-security-privilege-rbac.md](../02-security-privilege-rbac.md)

## Context
`LedgerVault` là ứng dụng quản lý tài chính cá nhân chạy hoàn toàn cục bộ trên Windows 11 (`LOCAL_EMBEDDED`, `INFRA_MODE: NONE`, `PRIVILEGE_MODE: STANDARD_USER`). Các ràng buộc cốt lõi:
- Không phụ thuộc server bên ngoài hay quyền Administrator.
- Không sử dụng runtime đã EOL (`.NET 8`/`9`) hoặc bản Preview/STS.
- Chặn sớm lỗ hổng chuỗi cung ứng NuGet ngay trong quá trình build.
- Chốt rõ chiến lược phân phối và cập nhật bản vá bảo mật runtime cho máy người dùng cuối.

## Decision
1. **Desktop Topology (`LOCAL_EMBEDDED`):**
   - Clean Architecture 4 lớp trong 1 tiến trình duy nhất: `LedgerVault.Domain`, `LedgerVault.Application`, `LedgerVault.Infrastructure`, `LedgerVault.App.WinUI`.
   - Background worker nội bộ (Import CSV/Excel, Forecast What-If, Auto-Rule, Recurring Radar) chạy bất đồng bộ cùng SQLite WAL/SQLCipher.
2. **Runtime & UI Stack:**
   - **`.NET 10 LTS` (Latest Stable LTS)** + **WinUI 3 (Windows App SDK Stable)**.
   - Biểu đồ native **`LiveCharts2` (`LiveChartsCore.SkiaSharpView.WinUI`) + `SkiaSharp`** — **cấm tuyệt đối `WebView2`**.
3. **Dependency Security Policy:**
   - Bắt buộc **Central Package Management (`Directory.Packages.props`)**.
   - Bật `NuGetAudit=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=moderate`, fail build trên `NU1902;NU1903;NU1904` trong `Directory.Build.props`.
   - Cổng `verify` chạy `dotnet list package --vulnerable --include-transitive`.
4. **Packaging & Runtime Update Strategy:**
   - Chọn **`Self-Contained + MSIX App Installer`** (x64 & ARM64).
   - Ứng dụng tự mang theo runtime `.NET 10 LTS` & Windows App SDK tương thích, chạy hoàn toàn dưới `STANDARD_USER`, lưu dữ liệu tại `%LOCALAPPDATA%\LedgerVault\`.
   - Cập nhật qua **MSIX App Installer / `winget`**. Nhóm phát triển có trách nhiệm đóng gói và phát hành bản cập nhật mới ngay khi `.NET 10 LTS` có bản vá CVE.

## Alternatives Considered
- **Framework-Dependent Deployment:** Gói cài nhẹ hơn và tận dụng Windows Update cho runtime, nhưng rủi ro lỗi thiếu `.NET 10` runtime hoặc xung đột phiên bản Windows App SDK trên máy người dùng không có quyền Admin.
- **Tauri / Electron / WebView2:** Tốn thêm 100–250 MB RAM, Cold Start chậm hơn và khó hòa nhập chất liệu Windows 11 Mica/Acrylic.

## Consequences
- **Tích cực:** Cài đặt 1 chạm, bảo mật chuỗi cung ứng tự động, không xung đột runtime, gỡ cài đặt sạch sẽ.
- **Đánh đổi:** Dung lượng gói cài đặt lớn hơn (`~70–100 MB`) và đòi hỏi quy trình phát hành định kỳ để cập nhật bản vá runtime.
