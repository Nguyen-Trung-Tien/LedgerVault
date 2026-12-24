# LedgerVault — AI Agent Governance Entrypoint

**Dự án:** `LedgerVault` — Personal Wealth & Cashflow OS (Windows 11 Native, Local-First, AES-256)  
**Stack:** C# `.NET 10 LTS` + WinUI 3 (Windows App SDK Stable) + MVVM (`CommunityToolkit.Mvvm`) + SQLite WAL/SQLCipher  
**Theme Đã Chốt:** **Obsidian Vault** (Warm Paper `#F7F5F0` / Obsidian `#0E0F12` + Navy `#1E3A5F` / Sapphire `#3B82F6` + Burnished Brass `#9A6B2F` / `#D4A55A`)  
**Packaging:** `Unpackaged Self-Contained + Inno Setup (win-x64) + GitHub Releases Auto-Updater` ([ADR-001](docs/adr/ADR-001-topology-dotnet10-packaging.md))

## Nguồn sự thật (Đọc trước khi sửa code)
- **Tài liệu kiến trúc (`docs/`):**
  - [docs/00-project-brief.md](docs/00-project-brief.md)
  - [docs/01-prd-functional-specs.md](docs/01-prd-functional-specs.md)
  - [docs/02-security-privilege-rbac.md](docs/02-security-privilege-rbac.md)
  - [docs/03-database-storage-schema.md](docs/03-database-storage-schema.md)
  - [docs/04-ipc-api-contract-errors.md](docs/04-ipc-api-contract-errors.md)
  - [docs/05-design-system-ui-spec.md](docs/05-design-system-ui-spec.md)
  - [docs/06-page-by-page-blueprint.md](docs/06-page-by-page-blueprint.md)
  - [docs/07-roadmap-implementation.md](docs/07-roadmap-implementation.md)
- **Luật bắt buộc (`.agents/rules/`):**
  - [00-architecture.md](.agents/rules/00-architecture.md)
  - [01-code-standards-threading.md](.agents/rules/01-code-standards-threading.md)
  - [02-desktop-ui-anti-slop.md](.agents/rules/02-desktop-ui-anti-slop.md)
  - [03-security-permissions.md](.agents/rules/03-security-permissions.md)
  - [04-git-quality-gates.md](.agents/rules/04-git-quality-gates.md)
- **Skills chuyên biệt (`.agents/skills/`):**
  - `core-service-module` | `desktop-ui-feature` | `db-migration-safe` | `i18n-sync` | `desktop-qa-memory-audit` | `version-release-templates` | `winui-layout-scroll-audit`

## Lệnh đỏ không bao giờ được vượt
1. **CẤM `float`/`double`/`REAL`** cho tiền tệ (chỉ dùng `INTEGER`/`long` đơn vị nhỏ nhất hoặc `TEXT`/`decimal`).
2. **CẤM `.Result`/`.Wait()`** — mọi I/O, DB, CSV, ảnh, Forecast chạy `async` kèm `CancellationToken`.
3. **CẤM hard-code lỗi/UI text/HEX** — dùng `Result<T, AppError>`, `i18n` (`vi`/`en`), và `ThemeResource` Obsidian Vault.
4. **CẤM Emoji** trong UI (100% `Segoe Fluent Icons`) và **CẤM Glassmorphism** lên bảng giao dịch lớn.
5. **BẮT BUỘC `NuGetAudit`** + Central Package Management (`Directory.Packages.props`), fail trên `NU1902;NU1903;NU1904`.
6. **CẤM nối chuỗi SQL**, **CẤM bỏ qua `SafePathValidator`**, **CẤM ghi secret/key/PIN ra log hoặc JSON**.
