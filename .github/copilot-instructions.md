# GitHub Copilot Instructions — LedgerVault

Always follow [AGENTS.md](AGENTS.md), `docs/`, `.agents/rules/`, and `.agents/skills/` (`core-service-module`, `desktop-ui-feature`, `db-migration-safe`, `i18n-sync`, `desktop-qa-memory-audit`) when generating or editing code in this repository.

- **Stack:** C# `.NET 10 LTS` + WinUI 3 (Windows App SDK Stable) + `CommunityToolkit.Mvvm` + SQLite WAL/SQLCipher (`LOCAL_EMBEDDED`, `STANDARD_USER`, `Self-Contained + MSIX App Installer`).
- **Theme:** **Obsidian Vault** (Warm Paper / Obsidian + Navy/Sapphire + Burnished Brass). Use `ThemeResource` tokens from `ObsidianVaultTheme.xaml`, `tabular-nums`, asymmetric layouts, UI virtualization (>50 rows), 5 UI states, and **0 Emoji** (`Segoe Fluent Icons` only).
- **Precision & Invariants:** Never use `float`, `double`, or SQLite `REAL`. Use `long`/`INTEGER` minor units and `decimal`/`TEXT`. Enforce `Σ Debit == Σ Credit` and `RECONCILED` lock.
- **Async & Memory:** Never use `.Result`/`.Wait()`. Pass `CancellationToken` everywhere and dispose streams/DB handles (`using`/`await using`). Keep Receipt Vault image LRU cache ≤ 20 MB.
- **Security & Dependencies:** Use `Directory.Packages.props` + `NuGetAudit` (fail on `NU1902;NU1903;NU1904`), parameterized SQL only, `SafePathValidator`, Windows DPAPI + SQLCipher AES-256, and append-only `audit_logs`.
- **Errors & i18n:** Return `Result<T, AppError>` with `ERROR_CODES` mapped 1-1 to `Strings/vi/Resources.resw` and `Strings/en/Resources.resw`.
