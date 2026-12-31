# Changelog

All notable changes to **LedgerVault** are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.4.0] - 2026-12-31

### Financial Engine, Fluent UI Polish, Accessibility & Security Hardening
- **Refunds, Transfer Fees & Ledger/Category Guards:**
  - Added `IVaultClock` (`SystemVaultClock`) separating user-local financial calendar dates from UTC audit timestamps.
  - Added **Refund** mode (`DR Asset / CR Expense`) and optional **Transfer Fee** (`DR Expense / CR FromAccount`) inside `QuickTransactionDialog`.
  - Blocked posting into archived accounts (`LEDGER_ACCOUNT_ARCHIVED`) and blocked mutating/voiding system `OPENING` or `REVERSAL` entries (`LEDGER_SYSTEM_ENTRY_LOCKED`) in `LedgerService`.
  - Hardened `CategoryService` with full ancestor cycle detection, parent-child `Kind` matching, kind-change lock when in use, and `audit_logs` on Create/Update/Delete.
- **Migration `0004_debt_days_and_investment_lots.sql`, Debt 1–31, Savings & Crypto Precision:**
  - Relaxed `debt_profiles.statement_day` and `due_day` from `1..28` to `1..31` (auto-clamped per month), added `investment_trades` table (strictly `INTEGER`/`TEXT`), added `IsUnpayable` payoff detection, set `MinimumPaymentMinor = 0` on paid-off cards, preserved credit overpayments in `AvailableCreditMinor`, auto-created `EXPENSE` offset accounts for debt interest, and logged debt payments to `audit_logs`.
  - Updated `AssetService` to compute expected savings interest from live `CurrentBalanceMinor`, prevented `UpsertSavingsProfileAsync` from resurrecting `SETTLED` profiles, and increased investment/crypto quantity precision to **8 decimal places** (`0.########`).
- **Budgets, Forecast, Financial Health & VN Bank Statement Import:**
  - Added parent-child category tree rollup (without double-counting dedicated child envelopes), future-month `DayOfMonth = 0`, and non-negative burn-rate clamping in `BudgetService`.
  - Added maturing savings cashflows, Month-0 remaining-flow projection (eliminating double-counting), and `WriteGate` synchronization in `ForecastService`.
  - Improved `FinancialHealthService` Runway (completed-months average + negative liquid clamp), DTI (active positive-balance debts + 3-month completed income fallback), and Net Worth 6-month curve (preserving refund net cashflow).
  - Upgraded `StatementImportService` with RFC-4180 multiline CSV parsing, UTF-16/Win-1258/Win-1252 encoding detection, raw `decimal` XLSX number extraction, parenthesized negative amounts `(500,000)`, currency suffixes (`VND`/`đ`/`USD`), timestamped dates, and per-rule regex error isolation.
  - Upgraded `SmartAmountParser` to support VN decimal commas on USD (`"10,50"`), reject ambiguous VND decimals (`"1.5"`), and support `"x"`/`"X"` multipliers (`"50k x 2"`).
- **Fluent UI Motion, WCAG AA Contrast, Charts, Smart Inputs & 100% Icon A11y:**
  - Added GPU `ScalarTransition`/`Vector3Transition` slide-in/out + `Esc`/focus handling on `AsymmetricSplitView`, GPU Composition pulse animation on `SkeletonBlock` (respecting `IsReducedMotion`), and maximized window restore in `MainWindow`.
  - Upgraded `LedgerPrimaryButtonStyle` (`#047857`) & `LedgerDangerButtonStyle` (`#BE123C`) to WCAG AA contrast with `ControlTemplate` `VisualStateManager` states; fixed `ErrorState` wrapping, `SettingsPage` double-scroll/shortcuts/restore cache invalidation, `AppLock` live countdown, `Logs`/`PaginationBar` cached-frame lifecycle, `Dashboard` full Privacy Mask (hiding progress bars & charts), `Accounts`/`Budgets` dynamic `BaseCurrency`, and `PlaceholderPage` fallback CTA.
  - Polished all 4 native Canvas charts (deduplicated `ActualThemeChanged`, rounded `AllocationBarChart` ends, `ForecastLineChart` Y-axis ticks & 20×20 hit targets, localized empty hints), fixed `SmartDateInput`/`SmartMonthInput`/`SmartNumberInput`/`LoadingButton`, added `Clipboard.Flush()` on `ErrorFallbackPage`, and achieved **100% `AutomationProperties.Name` coverage** (`a11yMissing=0`) on all icon buttons.
- **Security Hardening & Concurrency:**
  - Hardened `SafePathValidator` against UNC (`\\server\share`), Win32 device (`\\.\`), drive-relative (`C:foo`), multi-dot reserved names (`CON.tar.gz`), and `ReparsePoint` symlinks/junctions.
  - Added HTTPS GitHub host allowlist and pre-launch SHA-256 re-verification (anti-TOCTOU) in `AppUpdateService`; single-row lookup + decrypted SHA-256 verification in `ReceiptVaultService`; recursive `StructureValue`/`SequenceValue`/exception masking in `SensitiveDataMasker`; `Volatile.Read`/`Volatile.Write` in `SettingsStore` and disposal-safe `BackgroundTaskRunner`.
- **Verification:** **139/139 tests PASS** (`5` Architecture, `108` Unit, `26` Integration), `Release win-x64` build `0 Warning, 0 Error`, `vi=738 / en=738` i18n parity.

## [1.3.2] - 2026-12-31

### Vault Creation, UI/UX Stability & In-App Release Notes
- **Full Create Vault Flow in Settings & TitleBar:** Upgraded `SettingsPage` Vault Management dialog to support base currency (`VND`/`USD`), bilingual starter wallet templates (Personal / Family / Empty), mandatory 6-digit PIN + confirmation with shake validation, inline `NoticeStrip` errors, one-time Recovery Key modal with `Clipboard.Flush()` + save acknowledgment, and immediate vault switching; added quick **Create New Vault...** entry to the TitleBar vault switcher menu.
- **UI/UX Stability & Security Fixes (12 P0 items):**
  - Added shared `DialogService` `SemaphoreSlim` mutex (`ShowExclusiveAsync`/`TryShowExclusiveAsync`) eliminating dual-`ContentDialog` `COMException` crashes on rapid `Ctrl+N`/`Ctrl+K`.
  - Guarded `CurrencyInput` quick-chip arithmetic against `long` `OverflowException`.
  - Fixed `Ctrl+K` Command Palette keyboard flow (auto-focus `searchBox`, `SelectedIndex = 0`, `Up`/`Down`/`Enter` navigation, focus restoration).
  - Tracked and disposed evicted cached page ViewModels in `MainWindow.ClearPageCache()`, and fixed `OnAppWindowClosing` async bounds persistence race.
  - Rendered PDF receipt previews in-memory via `Windows.Data.Pdf.PdfDocument` and scrubbed `%TEMP%\LedgerVaultPdfPreview\` on lock, vault switch, startup, and window close.
  - Moved `TransactionsPage` Date, Account, and debounced (`250ms`) Search filtering into SQL (`ListJournalEntriesPagedAsync` with `WITH paged` CTE) and synced Inspector lines on mutations/Privacy Mask/vault switch.
  - Isolated action/mutation errors to `ToastNotificationService` across `Categories`, `Budgets`, `ReceiptVault`, `Debts`, `Assets`, and `Forecast` so single-action failures never wipe loaded pages behind full-screen `ErrorState`.
  - Fixed data-loss & hardcoded VND bugs on `DebtsPage` (prefill existing profile & preserve installments), `AssetsPage` (prefill `Quantity`/`UnitPrice` & hide valuation actions on Cash/Bank/Savings), and `ForecastPage` (load persisted `HorizonMonths`/`SafetyBufferMinor`, bind `BaseCurrency`, style negative ending balances).
- **End-User Release Notes & Single-Latest AboutPage:** Rewrote `releases/v1.3.2.md`, `releases/v1.3.1.md`, and `releases/releases.json` in plain end-user language; simplified `AboutPage` to display only the single latest release version with live `ActualThemeChanged` and cached-frame lifecycle fixes; codified both rules via `/learn` in `version-release-templates/SKILL.md` and `04-git-quality-gates.md`.

## [1.3.1] - 2026-12-31

### Critical Financial, Integrity & Security Hardening (Hotfix)
- **Canonical FX Engine & Mark-to-Market Net Worth (Migration `0003_exchange_rates_and_indexes.sql`):** Introduced `exchange_rates` table, `CurrencyConverter`, and `FxRateService` enforcing a single **major-per-major** FX rate convention across `AccountService`, `LedgerService`, `FinancialHealthService`, `AssetService`, `DebtService`, `RecurringService`, `QuickTransactionDialog`, `TransactionsViewModel`, and `StatementImportService` (eliminating 100x–250x multi-currency valuation errors and hardcoded `"VND"` defaults). Switched Net Worth & Liquid Assets calculation to Mark-to-Market (`native_balance_minor * latest_fx_rate`), eliminating permanent ghost balances on zeroed FX accounts.
- **Savings Settlement Idempotency & Currency Guard:** Blocked settling an already-`SETTLED` savings book (`SAVINGS_ALREADY_SETTLED`), enforced SQL-level payout account currency matching (`VALIDATION_CURRENCY_MISMATCH`), added deterministic `import_hash` cycle protection against double-clicks, and disabled the Settle button in `AssetsPage` for settled deposits.
- **Double-Entry & Lifecycle Safety:** Preserved `SPLIT` lines verbatim when editing structured Debt Payment entries (principal + interest) in `QuickTransactionDialog` so principal is never rewritten as expense; blocked archiving non-zero-balance accounts (`LEDGER_ACCOUNT_NON_ZERO_BALANCE`) so assets/liabilities cannot vanish from Net Worth; merged `RecurringService.PostOccurrenceAsync` entry insertion and `next_due_date` advancement into a single atomic SQLite transaction.
- **Statement Import Deduplication & Atomic Batch:** Passed target account currency and ID into `PreviewCsvAsync`, upgraded SHA-256 deduplication to include `accountScope`, `refCode`, or per-day occurrence sequence `#seq` (preserving legitimate identical same-day purchases while still deduplicating re-imports), excluded `VOIDED` entries from `idx_journal_entries_import_hash`, made `CommitImportAsync` all-or-nothing in a single SQLite transaction, and added `RollbackImportBatchAsync`.
- **Atomic Backup/Restore, Anti-Tamper Lockout & ZIP-Bomb Guard:** Upgraded `BackupRestoreService.RestoreEncryptedBackupAsync` to capture a WAL-consistent `VACUUM INTO` snapshot plus VMK/envelope/receipts rollback staging and verify `PRAGMA quick_check(1)` before committing (automatically rolling back on mid-flight IO failure), invalidated `DatabaseBootstrapper` cache after restore, added bounded streaming ZIP extraction (256 MB/entry, 1 GB total) and streaming SHA-256 hashing; hardened `AppLockService` with monotonic `Environment.TickCount64` lockout tracking and mirrored lockout state inside `pin.v1`.
- **In-App Release Log & Verification:** Backfilled `v1.3.0` and added `v1.3.1` to `releases/releases.json`, upgraded Settings → About (`AboutPage`) to render the full bilingual release history (`v1.3.1 → v1.0.0`), synchronized `vi`/`en` `.resw` keys, and verified **105/105 passing tests** (`5` Architecture, `77` Unit, `23` Integration) with `0` warnings in `Release win-x64`.

## [1.3.0] - 2026-12-25

### Release Highlights
1. **Complete Savings Account Lifecycle (Migration `0002`):** Added append-only `savings_profiles` schema, integrated Savings configuration right inside wallet creation (`AccountsPage`), added Expected Savings Interest KPI and maturity tracking on `AssetsPage`, and implemented atomic settlement supporting **Maturity Withdraw**, **Rollover Principal Only**, **Rollover Principal + Interest**, and **Early Settlement** — strictly separating principal (`TRANSFER`) from interest income (`INCOME`: `Lãi tiết kiệm`) so monthly income and `Savings Rate` stay accurate.
2. **Smart Input System (Zero `NumberBox`):** Built pure `decimal`/`long` `SmartAmountParser` supporting Vietnamese/English shorthands (`50k`, `1.5tr`, `2ty`, `3m`) and arithmetic expressions (`150k+30k`, `2tr/4`); upgraded `CurrencyInput` with live preview, `Enter`/`LostFocus` auto-resolve, and quick-add chips; replaced all **20/20** raw `NumberBox` instances with `SmartNumberInput` (`decimal`-backed, no `NaN`, comma/dot friendly, `−`/`+` steppers, preset chips); added `SmartMonthInput` (`ForecastPage`) and `AutoSuggestBox` description history + `Today`/`Yesterday` chips (`QuickTransactionDialog`).
3. **Batch Wallet Builder:** Replaced static checkboxes with a dedicated `BatchCreateWalletsDialog` featuring grouped templates (Banks, E-Wallets & Cash, Cards & Loans, Savings & Assets), quick search, select-group, inline `Exists` duplicate detection, per-row smart opening balance / currency / Debt or Savings configuration, and partial-success commit reporting.

### Workflow Remakes & Fixes
- **Core Accounting & Multi-Currency:** Fixed inverted Liability Debit/Credit routing on credit card statement imports, enabled cross-currency (`USD ↔ VND`) transfers in `Guards` and `LedgerService`, enforced account currency matching, converted Snowball/Avalanche/DTI/Recurring summaries to `base_currency`, and fixed `Math.Abs` overpayment bugs.
- **Transactions, Debts, Recurring, Forecast & Receipts:** Added SQL server-side paging (`ListJournalEntriesPagedAsync`), full `POSTED` Edit mode + Split Transaction UI + FX Transfer UI in `QuickTransactionDialog`, Debt Edit & 1-tap `RecordDebtPaymentAsync` (principal/interest split + installment increment), Recurring Edit/Pause/Resume + Category selector, Forecast trailing completed-months average baseline + `WriteGate` + `StartMonth`, safe Receipt PDF opening, and defensive LRU cache copying (`ToArray()`).
- **Opening-Balance Wallet Deletion & Zero-Flicker UI:** Allowed cleanly deleting accounts that only contain auto-generated `OPENING` entries (while still blocking accounts with real transactions), fixed duplicate error reporting in `AccountsViewModel`, upgraded `BatchObservableCollection<T>.ReplaceAll` to minimal in-place diff (`Replace`/`Add`/`Remove`) eliminating list flicker/scroll jumps, switched `AccountsViewModel` notifications to floating `ToastNotificationService`, and added `ActualThemeChanged` redraws to all 3 native Canvas charts.

### Quality, i18n & Upgrade Safety
- **Database Upgrade:** Automatic `VACUUM INTO` pre-migration backup upgrades `v1 → v2` (`0002_savings_profiles.sql`) in place with zero data loss.
- **Tests & Build:** Expanded suite to **95/95 passing** (`73` Unit, `18` Integration, `4` Architecture), `0` warnings, `0` errors across all projects including `LedgerVault.App.WinUI` (`win-x64`).
- **Localization:** Synchronized **694** `vi`/`en` resource keys (`diff=0`, `missingFromResw=0`).
- **Agent Guardrails (`/learn`):** Updated `core-service-module`, `desktop-ui-feature`, `winui-layout-scroll-audit`, and `i18n-sync` skills.

## [1.2.0] - 2026-12-24

### Stability, Accounting & Security Hardening (Before / After)
- **Double-Entry Reversal Accuracy:** Fixed double-subtraction on reversed entries across `AccountService`, `FinancialHealthService`, and `BudgetService` (`je.status IN ('POSTED', 'RECONCILED', 'REVERSED')`) so original + reversal always net to exact `0`.
- **Cross-Machine Backup v2 & 256-Bit Recovery:** `.lvbackup` v2 packages now bundle the vault master key inside the password-encrypted ZIP and automatically re-wrap it into local DPAPI on restore; upgraded new Recovery Keys to full 256-bit entropy (backward-compatible with legacy 64-bit keys) and wired DPAPI re-wrap on Recovery Key unlock.
- **End-to-End Silent Auto-Update:** Added background update check + TitleBar badge, graceful `ForceExitForUpdate()` before silent install, Inno Setup `[Run]` `skipifnotsilent` auto-relaunch, and automatic `CleanupDownloadedInstallersAsync()` on startup to delete `LedgerVault-Setup-*.exe` after installation completes.
- **Memory & File Guard Hygiene:** Wired `IFileSystemGuard` / `ISafePathValidator` across external Import, Backup/Restore, CSV/Excel/PDF Export, Receipt source, and Installer launch paths; enforced `ZeroMemory` in `finally` for all VMK buffers; cleared Receipt LRU cache on `AppLockService.LockAsync` and window close; persisted PIN lockout state across restarts; added CSV formula-injection neutralization and `VerifyPinOnlyAsync` for vault deletion.
- **Multi-Currency & Signed Statement Import:** Preserved inflow/outflow sign (`IsInflow`) in `StatementImportService`, populated `import_batches`, added `RefCodeColumnIndex`, and computed multi-currency Net Worth, Assets, Debts, and Essential Runway using `base_amount_minor`.
- **PRD M1 Compliance:** Removed Force-Delete on accounts with entries (Archive-only with `LEDGER_ACCOUNT_HAS_ENTRIES`).

### UI, Workflows & Blueprint Completions
- **Transactions:** Added Edit entry (for `POSTED`), Unlock reconciliation (`Unreconcile`, with `RECONCILE_UNLOCK` audit log), Split line atomic updates, and `offset` pagination.
- **Forecast & Categories:** Fixed `ToggleSwitch` infinite simulation loop on `ForecastPage`; added multi-scenario CRUD (`ScenarioCombo`, create/delete non-baseline scenarios); added parent/child category hierarchy (`parent_id`) in `CategoriesPage` and FK protection against `auto_rules`/child categories.
- **Shell, Theme Obsidian Vault & i18n:** Fixed dead `ErrorState` "Copy details" button, `Ctrl+K` Command Palette double-click navigation, TitleBar Privacy Mask toggle + `Ctrl+,` / `Ctrl+S` shortcuts, `_appWindow.Closing` dirty-state guard, dynamic P&L brush (`PnlBrushConverter`), formatted Import Preview currency, and `ThemeService.ResolveColor` on `RecurringPage` calendar; subscribed 6 ViewModels to `MaskChanged`/`LanguageChanged`/`ActiveVaultChanged` (`IDisposable`) and implemented `IPageShortcutTarget` across data pages; synchronized `585` `vi`/`en` keys.

### Refactored & Verified
- Renamed 6 legacy Phase/Slice-numbered interface and test files to Clean Architecture domain names (`LedgerAndSecurityInterfaces.cs`, `VaultAndLockInterfaces.cs`, `ImportBudgetRecurringInterfaces.cs`, `WealthForecastReceiptInterfaces.cs`, `VaultAndLockIntegrationTests.cs`, `WealthAndBudgetServiceTests.cs`).
- Updated `.github/workflows/release.yml` to probe Inno Setup `7 → 6` and sign `LedgerVault-Setup-*.exe` when signing secrets are configured.
- Expanded test suite to **68/68 passing** (`52` Unit, `12` Integration, `4` Architecture) with `0` warnings and `0` NuGet vulnerabilities.

## [1.1.0] - 2026-12-23

### Highlights
1. **Backup v2 & Report Exports:** ZIP v2 archives with SHA-256 `manifest.json` and `receipts/`, 10-character minimum password, backup list/delete management, native save/open pickers, plus Excel (`.xlsx`) and PDF export (`ClosedXML`, `QuestPDF`).
2. **Statement Import & Receipt Vault Upgrades:** Added `.xlsx` import, `Windows-1258` encoding, VN/US localized number parsing, `import_templates` CRUD, image magic-byte validation, automatic resize/compression/EXIF stripping, and `ZeroMemory` cleanup.
3. **Native Calendars & Smart Currency Input:** Embedded WinUI `CalendarView` in `RecurringPage`, `BudgetsPage`, and `TransactionsPage`; upgraded `CurrencyInput` with live thousand-separator formatting (`VND`/`USD`/`EUR`), currency unit badge, and readable magnitude hints.

### Other Improvements
- **Accounts & Wallets:** Added 20 wallet presets, starter wallet bundle, "Save & add another", hidden system `INCOME`/`EXPENSE` offset accounts, and Force Delete with typed-name confirmation.
- **Categories & Viewport Density:** Restructured `CategoriesPage` into dual Expense | Income columns with inline Essential toggle; fixed-viewport layouts across `AccountsPage`, `BudgetsPage`, `ForecastPage`, and `SettingsPage`.
- **Vault Security:** Mandatory 6-digit PIN on vault creation, concise 16-character Recovery Key (`XXXX-XXXX-XXXX-XXXX`, backward-compatible with legacy 56-character keys), Forgot PIN reset via Recovery Key, and confirmed vault deletion.
- **Dashboard Quick Actions:** Added 1-tap quick actions bar for expense, income, transfer, and new wallet creation.
- **Localization:** Synchronized `501` `vi`/`en` resource keys.

### Fixed
- Fixed `BackupRestoreService` `WriteGate` re-entrancy deadlock during backup audit logging.
- Fixed missing `NavigationView` on startup when `AskVaultOnStartup` is enabled without a PIN, and localized the `Settings` nav item on `NavView.Loaded`.
- Fixed `FilterChipBar` status-switching flicker (`ToggleButton` → plain `Button`) and `BudgetsPage` "Set limit" button loading all Expense categories.
- Replaced clipped `Brush.Border.Specular` gradient borders with solid `1px` `Brush.Border.Hairline`, synchronized `Radius.SM=6 / MD=8 / LG=12`, added `LedgerBadgeStyle`, and fixed stretched/clipped badges across `StatusBadge`, `MetricKpiCard`, `TransactionsPage`, `AccountsPage`, `AboutPage`, `PaginationBar`, `ReceiptVaultPage`, `SettingsPage`, and `ToastHostControl`.
- Cleaned packaged `Assets` allowlist to the 3 runtime files and restored a valid `installer/assets/setup-icon.ico`.

### Upgrade Safety from v1.0.0
- Direct in-place upgrade preserves all vaults in `%LocalAppData%\LedgerVault\vaults\`.
- Existing PINs and legacy 56-character Recovery Keys remain compatible.

## [1.0.0] - 2026-12-22

### Added
- **Foundation & Encrypted Storage (Phase 1):**
  - Clean Architecture solution (`Domain`, `Application`, `Infrastructure`, `App.WinUI`) targeting `.NET 10 LTS` and WinUI 3 (`WindowsAppSDK 2.7.2`, self-contained `win-x64`/`win-arm64`).
  - Central Package Management (`Directory.Packages.props`) with `NuGetAudit` and `TreatWarningsAsErrors`.
  - SQLite WAL + SQLCipher AES-256 database bootstrapper, append-only SHA-256 checksummed migrations with automatic pre-migration `VACUUM INTO` backups, and idempotent seed runner.
  - Serilog rolling file diagnostics with correlation IDs and PII/secret masking (`SensitiveDataMasker`).
- **Core Security & Double-Entry Engine (Phase 2):**
  - Typed `Result<T, AppError>` contract, `ErrorCatalog`, `ErrorCodes`, and input `Guards`.
  - `DpapiKeyStore`, `DpapiSecretStorePort`, `VaultCryptoService` (Recovery Key envelope & encrypted backup primitives), `SafePathValidator`, and `FileSystemGuard`.
  - `BackgroundTaskRunner` and transactional double-entry `LedgerService` enforcing `Σ Debit == Σ Credit` in integer minor units, single-writer gate, optimistic locking, `Reconcile Lock`, reversal entries, and atomic `audit_logs`.
- **Obsidian Vault Design System & Shell (Phase 3):**
  - Light (`Warm Paper`) and Dark (`Obsidian`) theme tokens with inactive window fallbacks, `Navy/Sapphire` brand accent, and `Burnished Brass` signature accent.
  - Adaptive `MainWindow` with custom 40px TitleBar, Mica backdrop fallback, `MinWidth = 1024px` clamping, safe multi-monitor bounds restore, `Ctrl+K` Command Palette, `Ctrl+L` Lock shortcut, and `Ctrl+Shift+M` Privacy Mask button.
  - Bilingual `vi`/`en` localization (`95` synchronized keys) and reusable UI/shared controls (`LoadingButton`, `CurrencyInput`, `StatusBadge`, `SkeletonBlock`, `LedgerDoubleLineRule`, `EmptyState`, `ErrorState`, `PageHeader`, `ProgressBanner`, `VirtualizedDataGrid`, `LocaleFormatter`, `NativeChartPalette`).
- **Vault Lock, Recovery Key & Multi-Vault (Phase 4 — Slice 1):**
  - Isolated multi-vault creation, switching, renaming, and deletion (`VND` / `USD` base currencies).
  - 6-digit PIN (`PBKDF2-HMAC-SHA512`, 210,000 iterations, DPAPI-protected) with progressive lockout backoff after 5 failed attempts, Windows Hello integration, and one-time Recovery Key unlock modal.
- **CI/CD & Quality Gates (Phase 5):**
  - GitHub Actions CI (`.github/workflows/ci.yml`), Release packaging & optional Authenticode signing (`.github/workflows/release.yml`), and Dependabot (`.github/dependabot.yml`).
  - `.\run.cmd`, `.\scripts\dev.ps1`, `.\scripts\preflight.ps1`, and `.\scripts\verify.ps1` verification gate.
  - Automated test suite: `21` Unit, `5` Integration, and `4` Architecture tests.

### Changed
- **Post-Phase 5 Audit & UI/UX Polish:**
  - Standardized `Radius` scale and `1px` hairline styles for `Button`, `TextBox`, `PasswordBox`, `ComboBox`, `NumberBox`, and `ContentDialog` across Light and Dark modes (`ObsidianVaultTheme.xaml`).
  - Upgraded `DialogService` to support all 4 standardized modal/feedback variants (`ConfirmAsync` Standard/Danger, `AlertAsync`, `ShowSuccessAsync`, `ShowInfoBar`) with unified Obsidian Vault styling.
  - Fixed seamless border joining on `CurrencyInput` (`6,0,0,6` / `0,6,6,0`) and applied `LedgerButtonStyle` / `LedgerComboBoxStyle` / `LedgerPasswordBoxStyle` across `DashboardPage`, `LogsDiagnosticsPage`, `AppLockPage`, and `MainWindow`.
  - Localized `PlaceholderPage` description using `Placeholder.Description` (`vi`/`en`).

### Fixed
- Prevented `VoidEntryAsync` in `LedgerService` from overwriting already `REVERSED`/`VOIDED` entries (returns `ErrorCodes.LedgerAlreadyReversed`).
- Wired `AppLockPage` to `ViewModel.VaultUnlocked` so unlocking navigates back to `DashboardPage`.
- Fixed race condition on rapid vault switching in `AppLockViewModel` via `_lockStateCts` and clean `PeriodicTimer` cancellation via `_lockoutCts`.
- Implemented `IDisposable` on `VaultService` to release `_registryGate` (`SemaphoreSlim`), blocked deleting the last remaining vault, and persisted `LastVaultId` after deleting the active vault.
- Unsubscribed `Loaded`/`Unloaded`/`Closed` handlers on `DashboardPage`, `LogsDiagnosticsPage`, and `MainWindow`; removed unused `_motion` field in `MainWindow`.

### Known Scope Notes
- Vertical Slices 2–10 (`Transactions`, `Accounts & Wallets`, `Envelope Budgets`, `Forecast & What-If`, `Cards & Debts`, `Recurring`, `Assets & Net Worth`, `Statement Import`, `Receipt Vault`) and `LiveCharts2`/`SkiaSharp` charts currently use `PlaceholderPage` shells and are planned for post-`1.0.0` releases.
