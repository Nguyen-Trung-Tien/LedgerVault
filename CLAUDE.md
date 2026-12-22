# CLAUDE.md — LedgerVault

Luôn đọc và tuân thủ đầy đủ hệ thống quản trị tại [AGENTS.md](AGENTS.md), thư mục `docs/`, `.agents/rules/` và `.agents/skills/` (`core-service-module`, `desktop-ui-feature`, `db-migration-safe`, `i18n-sync`, `desktop-qa-memory-audit`).

## Tóm tắt nhanh
- **Stack:** C# `.NET 10 LTS` + WinUI 3 (Windows App SDK Stable) + `CommunityToolkit.Mvvm` + SQLite WAL/SQLCipher (`LOCAL_EMBEDDED`, `STANDARD_USER`).
- **Theme:** **Obsidian Vault** (`Warm Paper` / `Obsidian` + `Navy/Sapphire` + `Burnished Brass`).
- **Packaging:** `Self-Contained + MSIX App Installer` (`docs/adr/ADR-001-topology-dotnet10-packaging.md`).
- **Rules cứng:**
  - `LedgerVault.Domain` cấm import WinUI/SQLite.
  - Cấm `float`/`double`/`REAL` cho tiền tệ; bắt buộc `long`/`INTEGER` (đơn vị nhỏ nhất) và `decimal`/`TEXT`.
  - Cấm `.Result`/`.Wait()`, bắt buộc `CancellationToken` & `IDisposable`.
  - Bắt buộc `Directory.Packages.props` + `NuGetAudit` (`NU1902;NU1903;NU1904` fail build).
  - Bắt buộc `Result<T, AppError>` + `i18n` (`vi`/`en`), 0 Emoji, `tabular-nums`, UI Virtualization `> 50` dòng, 5 trạng thái UI.
- **Verify:** Chạy `scripts/verify.ps1` trước khi hoàn tất mỗi task (từ Phase 1 trở đi).
