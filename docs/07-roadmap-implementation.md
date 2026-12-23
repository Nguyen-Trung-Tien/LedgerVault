# LedgerVault — Implementation Roadmap (Phase 1 → Phase 5)

> Mọi Phase đều phải vượt qua cổng chất lượng `verify` (build `TreatWarningsAsErrors`, test, `NuGetAudit`, i18n check) trước khi chuyển sang Phase tiếp theo.

---

## Phase 1 — Solution Scaffold, Build Hygiene & Packaging Skeleton
**Phạm vi:**
- Khởi tạo Solution `LedgerVault.sln` theo Clean Architecture (`Domain`, `Application`, `Infrastructure`, `App.WinUI`, `Tests.Unit`, `Tests.Integration`).
- Thiết lập `Directory.Build.props` (`Nullable=enable`, `TreatWarningsAsErrors=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=moderate`, fail build trên `NU1902;NU1903;NU1904`) và `Directory.Packages.props` (Central Package Management — `.NET 10 LTS`, WinUI 3 Stable, SQLCipher, `ClosedXML`, `QuestPDF`).
- Dựng khung CI/verify 1 lệnh (`dotnet build`, `dotnet test`, `dotnet list package --vulnerable --include-transitive`, kiểm tra đồng bộ i18n `vi`/`en`).

**DoD đo lường được:**
- `dotnet build` & `dotnet test` xanh với `0` warning, `0` lỗ hổng `NU1902–NU1904`.
- Cấm hoàn toàn tham chiếu `WebView2` và kiểu `float`/`double` cho tiền tệ.

---

## Phase 2 — Security Core, SQLite WAL/SQLCipher & Safe Storage
**Phạm vi:**
- Cài đặt `SqliteConnectionFactory` (`WAL`, `synchronous=NORMAL`, `foreign_keys=ON`, `busy_timeout=5000`, Single-Writer Gate, SQLCipher AES-256).
- Cài đặt `MigrationRunner` (tự sao lưu `.db` trước migration, `0001_initial_schema.sql` append-only, seed idempotent).
- Cài đặt `DpapiKeyStore`, sinh/xác minh **Recovery Key**, `SafePathValidator` (`Path.GetFullPath()`), `SettingsStore` JSON có `schemaVersion` và tự khôi phục khi hỏng.

**DoD đo lường được:**
- Unit test chứng minh tạo Vault mới sinh file `ledger.db` mã hóa (không đọc được header plaintext `"SQLite format 3"`).
- Unit test chứng minh path traversal (`..\`) bị chặn `100%` và migration hỏng tự rollback/giữ nguyên backup.

---

## Phase 3 — WinUI 3 Shell, `Obsidian Vault` Theme & System Screens
**Phạm vi:**
- Triển khai `ObsidianVaultTheme.xaml` (Warm Paper Light / Obsidian Dark, Window Inactive, `MicaBackdrop Base` + Solid Fallback khi tắt Transparency/Energy Saver/RDP, `tabular-nums`, Radius Scale, `BorderThickness=1`, 0 Emoji).
- Custom TitleBar (`40px`, Vault selector, Privacy Mask, `Ctrl+K` trigger), Single-Instance Lock, khôi phục vị trí cửa sổ an toàn qua `DisplayArea.GetFromRect`.
- Đồng bộ i18n `vi`/`en`, Command Palette (`Ctrl+K`) skeleton và 3 màn hình hệ thống (`Logs & Diagnostics`, `About & Updates`, `Error / Permission Fallback`).

**DoD đo lường được:**
- Cold Start `< 1.5s`, chuyển đổi Light/Dark & `vi`/`en` trực tiếp không giật/lỗi.
- Không có double scroll dọc và không tràn ngang ở ngưỡng `MinWidth = 1024px` (`100%–200%` DPI).

---

## Phase 4 — 10 Independent Vertical Slices (Theo thứ tự phụ thuộc)

Mỗi Slice bao gồm đầy đủ **Domain → Application Service (`Result<T, AppError>`) → Infrastructure Repository → WinUI 3 Page/ViewModel (5 UI states) → Unit/Integration Tests**.

| Thứ tự | Vertical Slice | Phụ thuộc | DoD đo lường được |
| :--- | :--- | :--- | :--- |
| **Slice 1** | **Vault Lock, Recovery Key & Multi-Vault** (`AppLockPage`, tạo/chuyển Vault tách biệt `base_currency`, PIN/Windows Hello, Recovery Key, DPAPI) | Phase 2–3 | Mở/khóa đúng với PIN & Windows Hello; khôi phục Vault bằng Recovery Key thành công; chuyển Vault không rò rỉ dữ liệu chéo. |
| **Slice 2** | **Accounts & Multi-Wallet** (`AccountsPage`, đa ví Tiền mặt/Ngân hàng/Thẻ tín dụng/Tiết kiệm/Đầu tư, số dư đầu kỳ, ẩn/lưu trữ ví, VND/USD) | Slice 1 | CRUD đa ví chính xác theo đơn vị tiền tệ nhỏ nhất; lưu trữ ví không làm mất lịch sử giao dịch. |
| **Slice 3** | **Double-Entry Ledger & Transactions** (`TransactionsPage`, nhập nhanh `Ctrl+N`, chuyển khoản nội bộ, Split Transaction, `Reconcile Lock`, `exchange_rate_snapshot`, Ledger Double-Line Rule) | Slice 2 | `100%` test bất biến `Σ Debit == Σ Credit`; chặn sửa giao dịch `RECONCILED`; cuộn **50.000 dòng ổn định `60fps`**, query `< 120ms`. |
| **Slice 4** | **Bank Statement Import & Auto-Rule Engine** (`ImportWizardPage`, kéo thả CSV/Excel, Template ánh xạ cột động, Deduplication `import_hash`, regex timeout `100ms`, chạy nền + nút Hủy, `IO_FILE_LOCKED`) | Slice 3 | Import **10.000 dòng CSV < 3s** ngoài UI Thread (`0` freeze); import lại file bỏ qua `100%` trùng; ReDoS bị ngắt đúng `100ms` (`IMPORT_REGEX_TIMEOUT`). |
| **Slice 5** | **Envelope Budgeting & Burn Rate** (`BudgetsPage`, ngân sách theo tháng, `Burn Rate` ngày, cảnh báo vượt ngưỡng, `Rollover`) | Slice 3 | Công thức `Burn Rate` & `Rollover` khớp `100%` bảng tính tham chiếu; cảnh báo đổi đúng ngưỡng màu semantic. |
| **Slice 6** | **Recurring & Subscription Radar** (`RecurringPage`, chi phí định kỳ, nhắc trước ngày đến hạn, 1 chạm ghi sổ thành giao dịch thật) | Slice 3 | 1 chạm tạo đúng bút toán kép idempotent (không ghi trùng cùng kỳ); nhắc lịch không gây chặn UI Thread. |
| **Slice 7** | **Credit Card, Installment & Debt Manager** (`DebtsPage`, ngày chốt sao kê, hạn thanh toán, lịch trả góp, vay/cho vay, `Snowball` vs `Avalanche`) | Slice 2–3 | Lịch trả nợ `Snowball` vs `Avalanche` khớp từng đồng với dữ liệu mẫu; ngày chốt/hạn thanh toán xử lý đúng tháng thiếu ngày (`28/29/30`). |
| **Slice 8** | **Net Worth & Asset Tracker** (`AssetsPage`, sổ tiết kiệm tự tính lãi đáo hạn, vàng, chứng khoán/quỹ mở cập nhật giá thủ công, biểu đồ tài sản ròng lịch sử) | Slice 2–3 | Tính lãi đáo hạn và P&L khớp tham chiếu; biểu đồ native WinUI `Canvas` render mượt `60fps` không dùng `WebView2`. |
| **Slice 9** | **Cashflow Forecast & What-If Simulator** (`ForecastPage`, dự báo 3–12 tháng, mô phỏng kịch bản What-If không ghi đè dữ liệu thật, cảnh báo tháng âm tiền) | Slice 6, 7, 8 | Tính lại What-If 12 tháng `< 150ms`; hủy/reset kịch bản đảm bảo `0` thay đổi trong bảng giao dịch thật. |
| **Slice 10** | **Financial Health Dashboard, Receipt Vault & Encrypted Backup** (`DashboardPage`, `ReceiptVaultPage`, `SettingsPage`: `Runway`/`Savings Rate`/`DTI`/`Net Worth`, nén/mã hóa ảnh AES-256-GCM LRU `≤ 20 MB`, backup `.lvbackup` `Argon2id`/`PBKDF2`, xuất PDF/Excel) | Slice 1–9 | Test công thức `Income == 0` an toàn; mở/đóng **100 ảnh hóa đơn liên tiếp** không rò rỉ Working Set (`< 200 MB` sau GC); round-trip Backup → Restore toàn vẹn `100%`. |

---

## Phase 5 — Multi-DPI QA, Memory/Security Audit & MSIX Release
**Phạm vi:**
- Kiểm thử tổng thể Multi-DPI (`100%–200%`), tháo màn hình phụ, Keyboard-only WCAG 2.1 AA, Dark/Light/Inactive Window, Reduced Motion và Solid Fallback.
- Chạy audit đầy đủ theo [desktop-qa-memory-audit](../.agents/skills/desktop-qa-memory-audit/SKILL.md) (Memory/Handle leak, `audit_logs`, `NuGetAudit`, không lộ secret).
- Đóng gói **Unpackaged Self-Contained + Inno Setup (`win-x64`)** kèm kiểm tra cập nhật tự động qua GitHub Releases (`SHA-256`).

**DoD đo lường được:**
- Cài đặt sạch trên máy Windows 11 tài khoản `STANDARD_USER` thành công, không yêu cầu quyền Admin.
- Vượt qua `100%` checklist QA, hiệu năng, bảo mật và cổng `verify`.

---

## Danh mục ADR

- [ADR-001: Topology, .NET 10 LTS, NuGetAudit & Self-Contained MSIX Auto-Update](adr/ADR-001-topology-dotnet10-packaging.md)
- [ADR-002: Async, CancellationToken & Memory Lifecycle](adr/ADR-002-async-cancellation-memory-lifecycle.md)
- [ADR-003: SQLite WAL, SQLCipher, Double-Entry Precision & Safe Migrations](adr/ADR-003-sqlite-wal-sqlcipher-precision-migrations.md)
- [ADR-004: 1-Command Dev & Automated Verify Gate](adr/ADR-004-dev-and-verify-gate.md)
