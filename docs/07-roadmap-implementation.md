# LedgerVault — Implementation Roadmap (Phase 1 → Phase 5)

> Mọi Phase đều phải vượt qua cổng chất lượng `verify` (build `TreatWarningsAsErrors`, test, `NuGetAudit`, i18n check) trước khi chuyển sang Phase tiếp theo.

---

## Phase 1 — Foundation, Solution Scaffold, Security Core & Shell UI
**Phạm vi:**
- Khởi tạo Solution `LedgerVault.sln` theo Clean Architecture (`Domain`, `Application`, `Infrastructure`, `App.WinUI`, `Tests.Unit`, `Tests.Integration`).
- Thiết lập `Directory.Build.props` (`Nullable=enable`, `TreatWarningsAsErrors=true`, `NuGetAudit`), `Directory.Packages.props` (Central Package Management — `.NET 10 LTS`, WinUI 3 Stable, SQLCipher mới nhất).
- Cài đặt `SqliteConnectionFactory` (WAL + SQLCipher + Single-Writer Gate + `PRAGMA`), `MigrationRunner` (Pre-migration backup + `0001_initial_schema.sql` + idempotent seed), `DpapiKeyStore`, `SafePathValidator`, `SettingsStore`.
- Khởi tạo Shell WinUI 3 với Theme **Obsidian Vault** (`ObsidianVaultTheme.xaml`, Mica Base, solid fallback, Custom TitleBar, Single-Instance Lock, `DisplayArea` window bounds restore, i18n `vi`/`en`, `Ctrl+K` Command Palette skeleton, Lock Screen PIN/Windows Hello).

**DoD đo lường được:**
- `dotnet build` & `dotnet test` xanh với `0` warning, `0` lỗ hổng `NU1902–NU1904`.
- Cold Start `< 1.5s`, chuyển đổi Light/Dark & `vi`/`en` trực tiếp không lỗi.
- Unit test chứng minh tạo Vault mới sinh file `ledger.db` mã hóa (không đọc được header plaintext `"SQLite format 3"`).

---

## Phase 2 — Double-Entry Core, Accounts, Ledger & Receipt Vault (M1, M9)
**Phạm vi:**
- `IAccountService`, `ICategoryService`, `ILedgerService` (Standard, Transfer, Split, Reconcile Lock, Reversal Entry, Optimistic Locking).
- `IReceiptVaultService` (magic bytes, nén ảnh, tách EXIF, mã hóa AES-256-GCM, LRU cache `≤ 20 MB`, giải phóng stream đầy đủ).
- Trang `AccountsPage`, `TransactionsPage` (DataGrid ảo hóa `60fps`, Ledger Double-Line Rule, Detail Inspector, Dirty State Guard), `ReceiptVaultPage`.

**DoD đo lường được:**
- 100% unit test bất biến `Σ Debit == Σ Credit` và chặn sửa giao dịch `RECONCILED`.
- Benchmark cuộn 50.000 dòng giao dịch ổn định `60fps`, query `< 120ms`.
- Memory Audit mở/đóng 100 ảnh hóa đơn liên tiếp không rò rỉ Working Set (`< 200 MB` sau GC).

---

## Phase 3 — Import Wizard, Auto-Rule Engine & Budgeting (M2, M3, M7)
**Phạm vi:**
- `IStatementImportService` (CSV/Excel streaming, Template ánh xạ cột động, Deduplication `import_hash`, `IProgress` + `CancellationToken`, xử lý `IO_FILE_LOCKED`).
- `IAutoRuleService` (Regex timeout `100ms`, dry-run preview).
- `IBudgetService` (Envelope, Burn Rate, Rollover) & `IRecurringService` (Radar nhắc lịch nền nhẹ).
- Trang `ImportWizardPage`, `BudgetsPage`, `RecurringPage`.

**DoD đo lường được:**
- Import **10.000 dòng CSV < 3 giây** ngoài UI Thread, `0` UI freeze.
- Import lại cùng file bỏ qua `100%` dòng trùng lặp.
- Regex độc hại (ReDoS test case) bị ngắt đúng `100ms` và trả `IMPORT_REGEX_TIMEOUT`.

---

## Phase 4 — Financial Health, Forecast, Debts & Assets (M4, M5, M6, M8)
**Phạm vi:**
- `IFinancialHealthService` (Runway, Savings Rate, DTI, Net Worth trend).
- `IForecastService` (Dự báo 3–12 tháng, What-If Simulator).
- `IDebtService` (Credit Card statement/due date, Installments, Snowball vs Avalanche).
- `IAssetValuationService` (Tiết kiệm tính lãi đáo hạn, Vàng, Chứng khoán, P&L).
- Trang `DashboardPage`, `ForecastPage`, `DebtsPage`, `AssetsPage`.

**DoD đo lường được:**
- Unit test đối chiếu công thức Runway, Savings Rate (bao gồm `Income == 0`), DTI, Snowball vs Avalanche khớp bảng tính tham chiếu tới từng đồng.
- Tính lại What-If 12 tháng `< 150ms`.

---

## Phase 5 — Multi-Vault Backup, PDF/Excel Export, QA Audit & MSIX Release (M10)
**Phạm vi:**
- Hoàn thiện `IBackupExportService` (`.lvbackup` mã hóa Argon2id/PBKDF2 + kiểm tra SHA-256 + xuất PDF/Excel tiếng Việt).
- `SettingsPage` đầy đủ (quản lý Vault, `audit_logs` viewer, cập nhật MSIX).
- Kiểm thử tổng thể Multi-DPI (`100%–200%`), tháo màn hình phụ, Keyboard-only WCAG 2.1 AA, QA Memory Audit cuối cùng.
- Cấu hình đóng gói **Self-Contained + MSIX App Installer** (x64 & ARM64).

**DoD đo lường được:**
- Round-trip Backup → Xóa thử trên môi trường test → Restore toàn vẹn `100%` dữ liệu & ảnh Receipt Vault.
- Cài đặt sạch trên máy Windows 11 tài khoản `STANDARD_USER` thành công, không yêu cầu quyền Admin.
- Vượt qua toàn bộ checklist trong [desktop-qa-memory-audit](../.agents/skills/desktop-qa-memory-audit/SKILL.md).

---

## Danh mục ADR

- [ADR-001: Topology, .NET 10 LTS, NuGetAudit & Self-Contained MSIX Auto-Update](adr/ADR-001-topology-dotnet10-packaging.md)
- [ADR-002: Async, CancellationToken & Memory Lifecycle](adr/ADR-002-async-cancellation-memory-lifecycle.md)
- [ADR-003: SQLite WAL, SQLCipher, Double-Entry Precision & Safe Migrations](adr/ADR-003-sqlite-wal-sqlcipher-precision-migrations.md)
- [ADR-004: 1-Command Dev & Automated Verify Gate](adr/ADR-004-dev-and-verify-gate.md)
