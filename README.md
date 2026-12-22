# LedgerVault

**Personal Wealth & Cashflow OS** — Windows 11 Native Desktop Application built with `.NET 10 LTS`, WinUI 3, and local-first **AES-256 SQLCipher** encryption.

> **Core Principles:** Zero Cloud Dependency · Local-First Encrypted Storage · Strict Integer Minor-Unit Accounting (zero `float`/`double`/`REAL` for money) · `STANDARD_USER` runtime · Obsidian Vault Design System (`vi` / `en`).

---

## Screenshots & Demo

<!-- Replace the placeholders below with actual Light Mode, Dark Mode, and Demo GIF captures -->

| Light Mode (Warm Paper) | Dark Mode (Obsidian) |
| :---: | :---: |
| `![LedgerVault Light Mode](docs/assets/screenshot-light.png)` | `![LedgerVault Dark Mode](docs/assets/screenshot-dark.png)` |

### Demo Walkthrough
<!-- `![LedgerVault Demo](docs/assets/demo.gif)` -->
*Demo GIF placeholder — add recording under `docs/assets/demo.gif`.*

---

## Implemented Features (Current Codebase)

### Working End-to-End Today
- **Encrypted SQLite WAL + SQLCipher Storage:** Per-vault AES-256 database bootstrap, append-only SHA-256 checksummed migrations with automatic pre-migration backup (`VACUUM INTO`), and idempotent baseline seed data.
- **Vault Lock, Recovery Key & Multi-Vault (Slice 1):**
  - Create, switch, rename, and delete isolated vaults (each with its own SQLCipher DB, VMK, base currency `VND`/`USD`, Recovery Key envelope, and PIN state; deleting the last remaining vault is blocked).
  - 6-digit PIN hashed with `PBKDF2-HMAC-SHA512` (DPAPI-protected) with progressive lockout backoff after 5 failed attempts, Windows Hello verification, and one-time Recovery Key display/unlock.
- **Transactional Double-Entry Ledger Engine (`LedgerService`):**
  - Enforces `Σ Debit == Σ Credit` in integer minor units before write, single-writer gate (`SemaphoreSlim`), optimistic locking (`version`), `Reconcile Lock` against direct edits/voids, reversal entries with double-reversal/void-after-reversal guards, and atomic `audit_logs`.
- **Foundation Dashboard & Runtime Diagnostics:**
  - Live encryption badge, schema version, WAL journal mode, DB size, integrity check (`PRAGMA integrity_check`), correlation ID, Serilog rolling log viewer, working-set RAM readout, and instant Light/Dark + `vi`/`en` switching.
- **Adaptive Obsidian Vault Shell & Reusable UI System:**
  - Custom 40px TitleBar with Mica backdrop fallback (solid inactive fallback), `MinWidth = 1024px` clamping with safe multi-monitor bounds restore, `Ctrl+K` Command Palette, `Ctrl+L` Lock shortcut, `Ctrl+Shift+M` Privacy Mask toggle.
  - Unified `Radius` scale (`XS`/`SM`/`MD`/`LG`), `1px` hairline styles (`Button`, `TextBox`, `PasswordBox`, `ComboBox`, `NumberBox`, `ContentDialog`), anti-jitter `LoadingButton`, and 4-variant `DialogService` (`ConfirmDialog` Standard/Danger, `AlertDialog`, `SuccessFeedback`, `InfoBar`).
  - Phase 3 shared controls ready for upcoming slices: `EmptyState`, `ErrorState`, `PageHeader`, `ProgressBanner`, `VirtualizedDataGrid`, `CurrencyInput`, `LedgerDoubleLineRule`, `SkeletonBlock`, `StatusBadge`, `LocaleFormatter`, and `NativeChartPalette`.

### Navigation Shell Ready (Roadmap Slices 2–10)
The following modules currently route to a localized `PlaceholderPage` shell pending full vertical slice implementation:
- `Transactions & Ledger` · `Accounts & Wallets` · `Envelope Budgets` · `Forecast & What-If` · `Cards & Debts` · `Recurring & Subscriptions` · `Assets & Net Worth` · `Statement Import (CSV)` · `Receipt Vault` · `About & Updates` · `Settings`.

---

## Tech Stack & Architecture

**Clean Architecture** (`Domain` → `Application` → `Infrastructure` → `App.WinUI`) verified by automated architecture tests (`LedgerVault.Tests.Architecture`).

| Layer / Area | Technology |
| :--- | :--- |
| **Runtime & UI** | C# `.NET 10 LTS` · WinUI 3 (`Microsoft.WindowsAppSDK 2.7.2`) · Self-Contained `win-x64` / `win-arm64` |
| **Presentation Pattern** | MVVM (`CommunityToolkit.Mvvm 8.4.2`) · DI (`Microsoft.Extensions.DependencyInjection 10.0.16`) |
| **Storage & Encryption** | `Microsoft.Data.Sqlite.Core 10.0.16` · `SQLitePCLRaw.bundle_e_sqlcipher 2.1.11` (WAL + AES-256) |
| **Secrets & Logging** | `System.Security.Cryptography.ProtectedData` (DPAPI) · `Serilog` rolling file logs with PII/secret masking |
| **Charts (Prepared)** | `NativeChartPalette` synchronized with Obsidian Vault tokens (prepared for `LiveCharts2` / `SkiaSharp`, zero WebView2) |
| **Theme & Localization** | **Obsidian Vault** (`Warm Paper` Light / `Obsidian` Dark + `Navy/Sapphire` + `Burnished Brass`) · `vi` / `en` (`95` synced keys) |
| **Testing** | `xUnit 2.9.3` (`Unit`, `Integration`, `Architecture`) · `Microsoft.NET.Test.Sdk 18.13.0` |

---

## Quick Start & Commands

### Prerequisites
- **OS:** Windows 11 (`x64` or `ARM64`)
- **SDK:** `.NET 10 SDK` (`10.0.4xx` or newer)
- **Developer Mode:** Recommended for local WinUI 3 debugging (`Settings → System → For developers`).

### Run in 1 Command
```powershell
# Quick launch via wrapper
.\run.cmd

# Or via dev script
.\scripts\dev.ps1
```

### Build & Test
```powershell
dotnet build LedgerVault.sln -c Release -p:Platform=x64
dotnet test tests\LedgerVault.Tests.Unit\LedgerVault.Tests.Unit.csproj -c Release
dotnet test tests\LedgerVault.Tests.Integration\LedgerVault.Tests.Integration.csproj -c Release
dotnet test tests\LedgerVault.Tests.Architecture\LedgerVault.Tests.Architecture.csproj -c Release
```

### Full Quality Gate (`verify.ps1`)
Runs preflight checks, Release build (`TreatWarningsAsErrors`, `NuGetAudit`), transitive vulnerability scan, `i18n:check` (`vi` ↔ `en`), SQL migration type check (no `REAL`/`FLOAT`/`DOUBLE`), static hygiene checks (no `.Result`/`.Wait()`, no `float`/`double` in `Domain`, no `WebView2`), and all 3 test projects:
```powershell
.\scripts\verify.ps1
```

### Publish Self-Contained Release (`win-x64`)
```powershell
dotnet publish src\LedgerVault.App.WinUI\LedgerVault.App.WinUI.csproj `
  -c Release -r win-x64 -p:Platform=x64 `
  --self-contained true `
  -o artifacts\publish\win-x64
```

### Targeted Audit Scripts
```powershell
.\.agents\skills\desktop-qa-memory-audit\scripts\check-audit.ps1
.\.agents\skills\desktop-ui-feature\scripts\check-xaml-tokens.ps1
.\.agents\skills\i18n-sync\scripts\check-i18n-sync.ps1
.\.agents\skills\db-migration-safe\scripts\check-migration-types.ps1
```

---

## Security & Data Privacy

- **Local-First Encryption:** Each vault uses an isolated SQLCipher AES-256 database in WAL mode. Plaintext `"SQLite format 3"` headers are never written to disk.
- **DPAPI Key Protection:** Vault master keys and PIN verifier records are protected using Windows DPAPI (`CurrentUser` scope) via `DpapiKeyStore` and `DpapiSecretStorePort`.
- **PIN Lockout & Recovery Key:** PINs are derived with `PBKDF2-HMAC-SHA512` (210,000 iterations) and compared with `CryptographicOperations.FixedTimeEquals`. Five failed attempts trigger progressive lockout backoff (`30s` → `120s` → `600s` → `1800s`). Each new vault generates an independent Recovery Key envelope displayed only once at creation.
- **Backup / Migration Safety:** Before applying pending migrations to an existing DB, `MigrationRunner` creates an encrypted snapshot via `VACUUM INTO` and keeps the latest 5 backups. Cryptographic backup envelope primitives are implemented in `VaultCryptoService` and covered by integration tests.
- **Sensitive Data Hygiene:** Serilog output masks keys, PINs, secrets, and amounts via `SensitiveDataMasker`. Key/PIN buffers are cleared with `CryptographicOperations.ZeroMemory` after use. Path access is validated with `SafePathValidator` / `FileSystemGuard`.

---

## CI/CD & Release Process

- **CI ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)):** Runs on `push` to `main`/`develop` and PRs targeting `main`. Executes `.\scripts\verify.ps1` on `windows-latest` with `.NET 10 LTS`, NuGet caching keyed by `Directory.Packages.props`, and TRX artifact upload on failure.
- **Release ([`.github/workflows/release.yml`](.github/workflows/release.yml)):** Triggered by pushing a SemVer tag (`v*.*.*`) or manually via `workflow_dispatch`:
  ```powershell
  git tag v1.0.0
  git push origin v1.0.0
  ```
  The workflow re-runs `.\scripts\verify.ps1`, publishes self-contained `win-x64`, optionally signs the executable with Authenticode, packages `LedgerVault-<tag>-win-x64.zip` + `SHA256SUMS.txt`, and publishes a GitHub Release.
- **Dependabot ([`.github/dependabot.yml`](.github/dependabot.yml)):** Weekly checks for `nuget` and `github-actions` updates.

### Optional Code Signing Secrets
Never commit `.pfx` certificates. To enable Authenticode signing in `release.yml`, add these GitHub Repository Secrets:

| Secret Name | Description |
| :--- | :--- |
| `SIGNING_CERT_BASE64` | Base64-encoded contents of your code-signing `.pfx` certificate |
| `SIGNING_CERT_PASSWORD` | Password protecting the `.pfx` certificate |

If either secret is unset, `release.yml` skips signing cleanly with a warning.

---

## Documentation

- [docs/00-project-brief.md](docs/00-project-brief.md) · [docs/01-prd-functional-specs.md](docs/01-prd-functional-specs.md)
- [docs/02-security-privilege-rbac.md](docs/02-security-privilege-rbac.md) · [docs/03-database-storage-schema.md](docs/03-database-storage-schema.md)
- [docs/04-ipc-api-contract-errors.md](docs/04-ipc-api-contract-errors.md) · [docs/05-design-system-ui-spec.md](docs/05-design-system-ui-spec.md)
- [docs/06-page-by-page-blueprint.md](docs/06-page-by-page-blueprint.md) · [docs/07-roadmap-implementation.md](docs/07-roadmap-implementation.md)
- [CHANGELOG.md](CHANGELOG.md) · [AGENTS.md](AGENTS.md)
