# Rule 04 — Git Workflow & Quality Gates

1. **Conventional Commits:** Mọi commit theo định dạng `<type>(<scope>): <summary>` (`feat`, `fix`, `docs`, `refactor`, `test`, `chore`, `perf`, `security`).
2. **Verify Gate bắt buộc (`verify`):** Trước khi hoàn tất bất kỳ task hoặc phase nào (từ Phase 1 trở đi), bắt buộc chạy và pass:
   - `pwsh scripts/verify.ps1` *(hoặc `powershell -File scripts/verify.ps1`)* gồm đủ 4 cổng:
     - **Build:** `dotnet build LedgerVault.sln -c Release` (`TreatWarningsAsErrors=true`, `NuGetAudit` fail trên `NU1902;NU1903;NU1904`)
     - **`NuGetAudit`:** `dotnet list LedgerVault.sln package --vulnerable --include-transitive`
     - **`i18n:check`:** Kiểm tra đồng bộ key 1-1 giữa `Strings/vi/Resources.resw` ↔ `Strings/en/Resources.resw` (không thiếu key, không chuỗi rỗng)
     - **Test:** `dotnet test LedgerVault.sln -c Release --no-build`
     - *(kèm kiểm tra tĩnh: cấm `float`/`double`/`REAL` trong Domain/migrations, cấm `.Result`/`.Wait()`, cấm tham chiếu `WebView2`)*.
3. **Không commit file nhạy cảm:** `.gitignore` bắt buộc loại trừ `*.db`, `*.db-wal`, `*.db-shm`, `*.lvbackup`, `receipts/`, `logs/`, `settings.json`, chứng chỉ ký số (`*.pfx`, `*.cer`).
4. **PR/Task Scope nhỏ & rõ:** Mỗi thay đổi đi kèm unit test tương ứng và cập nhật tài liệu nếu đổi contract/schema.
5. **Đặt tên file theo Domain (Cấm nhãn tạm):** Tuyệt đối không đặt tên file mã nguồn, migration SQL, interface hay file test theo nhãn tiến độ/ưu tiên/kiểm toán tạm thời (`Phase1`, `Slice2`, `P0`, `P1`, `Audit`, `ProductionHardening`, `Hotfix`). Luôn dùng tên mô tả đúng miền nghiệp vụ bền vững (ví dụ: `0003_exchange_rates_and_indexes.sql`, `FxRateInterfaces.cs`, `MultiCurrencyAndIntegrityTests.cs`).
