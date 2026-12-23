# ADR-001: Topology, .NET 10 LTS, NuGetAudit & Packaging/Auto-Update Strategy

- **Status:** Accepted
- **Date:** 2026-12-22

## Context
LedgerVault là ứng dụng tài chính cá nhân chạy hoàn toàn cục bộ trên Windows 11 (`LOCAL_EMBEDDED`, `INFRA_MODE: NONE`, `PRIVILEGE_MODE: STANDARD_USER`). Ứng dụng yêu cầu:
- Độ ổn định dài hạn, tránh runtime đã EOL (`.NET 8`/`9`) hoặc bản Preview/STS.
- Quản trị lỗ hổng phụ thuộc chặt chẽ (`NuGetAudit`).
- Không yêu cầu người dùng cuối phải tự cài `.NET Runtime` thủ công, đồng thời có cơ chế cập nhật bảo mật runtime rõ ràng.

## Decision
1. **Topology:** `LOCAL_EMBEDDED` — Clean Architecture 4 lớp (`LedgerVault.Domain`, `LedgerVault.Application`, `LedgerVault.Infrastructure`, `LedgerVault.App.WinUI`) chạy trong một tiến trình duy nhất cùng SQLite WAL/SQLCipher và background worker nội bộ.
2. **Runtime:** Bắt buộc **`.NET 10 LTS` (Latest Stable LTS)** + **WinUI 3 (Windows App SDK Stable)**. Cấm dùng `.NET 8/9` hoặc gói Preview/RC.
3. **Dependency Security:**
   - Sử dụng **Central Package Management (`Directory.Packages.props`)**.
   - Bật `NuGetAudit=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=moderate` và cấu hình fail build trên `NU1902;NU1903;NU1904` trong `Directory.Build.props`.
   - Chạy `dotnet list package --vulnerable --include-transitive` trong cổng `verify`.
4. **Packaging & Runtime Update Strategy (Đã chốt):** **`Unpackaged Self-Contained + Inno Setup (win-x64)`** kèm **GitHub Releases Auto-Updater (`AppUpdateService`)**:
   - Cô lập phiên bản `.NET 10 LTS` & Windows App SDK đóng gói kèm theo app, tránh xung đột với máy người dùng.
   - Hỗ trợ cài đặt `PrivilegesRequired=lowest` (không yêu cầu Admin) và cập nhật tự động kiểm tra SHA-256 (`SHA256SUMS.txt` / GitHub asset digest) qua GitHub Releases.
   - Chạy hoàn toàn dưới quyền `STANDARD_USER`, dữ liệu tách biệt sạch sẽ tại `%LOCALAPPDATA%\LedgerVault\` (không bao giờ bị xóa khi nâng cấp hoặc gỡ cài đặt).

## Consequences
- **Tích cực:** Cài đặt một chạm, không lỗi thiếu runtime, bảo mật chuỗi cung ứng tự động chặn CVE ngay lúc build, cập nhật sạch sẽ/gỡ cài đặt không để rác hệ thống.
- **Đánh đổi:** Dung lượng gói cài đặt lớn hơn (`~70–100 MB` thay vì `~15 MB` Framework-Dependent). Vì không tự nhận Windows Update cho runtime, **nhóm phát triển bắt buộc** rà soát và phát hành lại gói MSIX khi `.NET 10 LTS` có bản vá bảo mật.
