# LedgerVault

**Personal Wealth & Cashflow OS** — Windows 11 Native Desktop Application (Local-First, AES-256 SQLCipher).

- **Stack:** C# `.NET 10 LTS` + WinUI 3 (Windows App SDK Stable) + MVVM (`CommunityToolkit.Mvvm`) + SQLite WAL/SQLCipher + native chart palette (prepared for `LiveCharts2` / `SkiaSharp`, zero embedded browser)
- **Theme:** **Obsidian Vault** (`Warm Paper` / `Obsidian` + `Navy/Sapphire` + `Burnished Brass`)
- **Packaging:** `Self-Contained + MSIX App Installer` (`STANDARD_USER`, zero cloud dependency)
- **Completed Milestones:**
  - Phase 1 — Solution Scaffold, Build Hygiene, DI/Logging, SQLCipher WAL & Migrations
  - Phase 2 — Error Catalog, Guards, DPAPI `SecretStorePort`, Recovery Key & Backup Crypto, `FileSystemGuard`, `BackgroundTaskRunner`, Transactional `LedgerService`
  - Phase 3 — Obsidian Vault Design System, Adaptive Window Shell, i18n (`vi`/`en`), Reusable UI & Shared Controls
  - Phase 4 — Slice 1 (`Vault Lock, Recovery Key & Multi-Vault`)
  - Phase 5 — Security/Architecture/Hygiene Audit & Release Self-Contained Publish Gate *(Slices 2–10 remain on roadmap)*

## Prerequisites

- **OS:** Windows 11 (x64 or ARM64)
- **SDK:** `.NET 10 SDK` (`10.0.4xx` or newer)
- **Windows Developer Mode:** Recommended for local WinUI 3 debugging and MSIX testing (`Settings → System → For developers → Developer Mode`).

## Common Commands

### 1. Run the Desktop App (Dev)
```powershell
.\scripts\dev.ps1
```

### 2. Run Full Quality Gate (`verify`)
Runs preflight checks, Release build (`TreatWarningsAsErrors=true`, `NuGetAudit`), vulnerability scan (`--include-transitive`), `i18n:check` (`vi` ↔ `en`), migration SQL type check, static hygiene checks, and all Unit / Integration / Architecture tests:
```powershell
.\scripts\verify.ps1
```

### 3. Run Security & UI Audits
```powershell
.\.agents\skills\desktop-qa-memory-audit\scripts\check-audit.ps1
.\.agents\skills\desktop-ui-feature\scripts\check-xaml-tokens.ps1
.\.agents\skills\i18n-sync\scripts\check-i18n-sync.ps1
.\.agents\skills\db-migration-safe\scripts\check-migration-types.ps1
```

### 4. Build Release Self-Contained Package (`win-x64`)
```powershell
dotnet publish src\LedgerVault.App.WinUI\LedgerVault.App.WinUI.csproj `
  -c Release -r win-x64 -p:Platform=x64 `
  --self-contained true `
  -o artifacts\publish\win-x64
```

## CI/CD & Release Process

- **Continuous Integration** ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)):
  - Runs on `push` to `main`/`develop` and every `pull_request` targeting `main`.
  - Executes `.\scripts\verify.ps1` on `windows-latest` with `.NET 10 LTS`, NuGet caching keyed by `Directory.Packages.props`, minimal `contents: read` permissions, and TRX artifact upload on failure.
- **Continuous Delivery** ([`.github/workflows/release.yml`](.github/workflows/release.yml)):
  - Triggered by pushing a SemVer tag (`v*.*.*`, e.g. `v0.2.0`) or manually via `workflow_dispatch`.
  - Re-runs `.\scripts\verify.ps1`, publishes self-contained `win-x64`, generates `SHA256SUMS.txt`, and creates a GitHub Release with auto-generated notes.
- **Dependency Updates** ([`.github/dependabot.yml`](.github/dependabot.yml)):
  - Checks both `nuget` and `github-actions` weekly to keep dependencies free of CVEs.

### Optional Code Signing Secrets
Never commit `.pfx` certificates to the repository. To enable Authenticode signing in `release.yml`, configure these GitHub Repository Secrets:

| Secret Name | Description |
| :--- | :--- |
| `SIGNING_CERT_BASE64` | Base64-encoded contents of your code-signing `.pfx` certificate |
| `SIGNING_CERT_PASSWORD` | Password protecting the `.pfx` certificate |

If either secret is unset, `release.yml` safely skips signing and emits a workflow warning.

## Documentation

- [docs/00-project-brief.md](docs/00-project-brief.md)
- [docs/01-prd-functional-specs.md](docs/01-prd-functional-specs.md)
- [docs/02-security-privilege-rbac.md](docs/02-security-privilege-rbac.md)
- [docs/03-database-storage-schema.md](docs/03-database-storage-schema.md)
- [docs/04-ipc-api-contract-errors.md](docs/04-ipc-api-contract-errors.md)
- [docs/05-design-system-ui-spec.md](docs/05-design-system-ui-spec.md)
- [docs/06-page-by-page-blueprint.md](docs/06-page-by-page-blueprint.md)
- [docs/07-roadmap-implementation.md](docs/07-roadmap-implementation.md)
- [AGENTS.md](AGENTS.md)
