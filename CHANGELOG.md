# Changelog

All notable changes to **LedgerVault** are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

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
