# Rule 04 — Git Workflow & Quality Gates

1. **Conventional Commits:** Mọi commit theo định dạng `<type>(<scope>): <summary>` (`feat`, `fix`, `docs`, `refactor`, `test`, `chore`, `perf`, `security`).
2. **Verify Gate bắt buộc:** Trước khi hoàn tất bất kỳ task hoặc phase nào (từ Phase 1 trở đi), bắt buộc chạy và pass:
   - `pwsh scripts/verify.ps1` *(hoặc `powershell -File scripts/verify.ps1`)* gồm:
     - `dotnet build LedgerVault.sln -c Release` (`TreatWarningsAsErrors=true`, `NuGetAudit`)
     - `dotnet test LedgerVault.sln -c Release --no-build`
     - `dotnet list LedgerVault.sln package --vulnerable --include-transitive`
     - Kiểm tra tĩnh: cấm `float`/`double`/`REAL`, cấm `.Result`/`.Wait()`, đồng bộ key `i18n` `vi` ↔ `en`.
3. **Không commit file nhạy cảm:** `.gitignore` bắt buộc loại trừ `*.db`, `*.db-wal`, `*.db-shm`, `*.lvbackup`, `receipts/`, `logs/`, `settings.json`, chứng chỉ ký số (`*.pfx`, `*.cer`).
4. **PR/Task Scope nhỏ & rõ:** Mỗi thay đổi đi kèm unit test tương ứng và cập nhật tài liệu nếu đổi contract/schema.
