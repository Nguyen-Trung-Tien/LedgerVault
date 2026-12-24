# Rule 03 — Security, Permissions & Dependency Audit

1. **Privilege Mode:** `STANDARD_USER` — cấm yêu cầu UAC/Administrator; cấm ghi DB/config/log vào thư mục cài đặt ứng dụng (Unpackaged + Inno Setup `PrivilegesRequired=lowest`).
2. **AI Agent File Permission Matrix (4 Tier — Khóa cứng trong Repo):**
   | Tier | Quyền hạn | Đường dẫn áp dụng | Quy tắc |
   | :--- | :--- | :--- | :--- |
   | **Tier 1** | **Read / Write** | `src/`, `docs/`, `tests/`, `Strings/` | Được phép tạo/sửa code, tài liệu, test và tài nguyên ngôn ngữ theo đúng rules & skills |
   | **Tier 2** | **Create-Only** | `database/migrations/` | Chỉ được phép tạo file migration mới đánh số tăng dần; **CẤM sửa hoặc xóa** file migration đã tồn tại |
   | **Tier 3** | **Read-Only** | `.agents/rules/`, `Directory.Build.props`, `Directory.Packages.props`, CI configs (`.github/workflows/`) | Chỉ đọc tham chiếu; **mọi thay đổi bắt buộc có xác nhận rõ ràng của người dùng** |
   | **Tier 4** | **Deny-All** | `.env`, `.env.local`, `*.pfx`, `*.snk`, `*.db`, private keys (`*.key`, `*.pem`) | **CẤM đọc, ghi, sửa, xóa hoặc commit** dữ liệu/khóa/DB thật dưới mọi hình thức |
3. **Runtime OS File Permission Matrix:**
   - App Install Dir (Inno Setup `PrivilegesRequired=lowest`): Read/Execute only.
   - `%LOCALAPPDATA%\LedgerVault\vaults\{id}\`: Read/Write (`STANDARD_USER`), mã hóa SQLCipher AES-256 + `vault.recovery.envelope`.
   - `%LOCALAPPDATA%\LedgerVault\config\` & `logs\`: Read/Write (`STANDARD_USER`), **cấm lưu secret/PII**.
   - File ngoài người dùng chọn qua Picker/Drop: chỉ truy cập qua `SafePathValidator`.
4. **Secrets, DPAPI, Recovery Key & Backup:**
   - Master Key 256-bit bọc cục bộ bằng Windows DPAPI (`DataProtectionScope.CurrentUser`) / Credential Manager **VÀ** bọc độc lập bởi **Recovery Key** (`Argon2id`/`PBKDF2` + `AES-256-GCM`) để khôi phục khi cài lại Windows hoặc đổi máy.
   - File Backup `.lvbackup` mã hóa bằng **mật khẩu riêng** (`Argon2id`/`PBKDF2` + `AES-256-GCM`), không phụ thuộc DPAPI.
   - Zero memory (`CryptographicOperations.ZeroMemory`) trong khối `finally` ở mọi nơi cầm VMK (DB, ReceiptVault, Backup, Recovery). Khi khóa app (`AppLockService.LockAsync`) hoặc đổi Vault bắt buộc gọi `IReceiptVaultService.ClearMemoryCache()`. Cấm ghi key/PIN/Recovery Key ra log hoặc JSON.
   - Khôi phục `.lvbackup` v2 và mở khóa bằng Recovery Key bắt buộc re-wrap VMK vào `IKeyStore.SaveVaultKeyAsync` của máy đích để đảm bảo độc lập DPAPI.
   - Xác thực PIN cho thao tác nhạy cảm (xóa Vault) phải dùng `VerifyPinOnlyAsync`, cấm dùng `VerifyPinAndUnlockAsync`.
5. **Input & Query Hardening:**
   - 100% Parameterized Queries (`SqliteParameter`); cấm nối chuỗi SQL.
   - 100% thao tác đường dẫn file đi qua `SafePathValidator` (`Path.GetFullPath()` + root check + allowlist ext + magic bytes).
   - Mọi thao tác nhạy cảm ghi `audit_logs` (append-only).
6. **Central Package Management & `NuGetAudit`:**
   - Đồng bộ version Stable tại `Directory.Packages.props` (cấm Preview/Alpha/Beta/RC).
   - `Directory.Build.props` bật `NuGetAudit=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=moderate`, fail trên `NU1902;NU1903;NU1904`.
   - Cổng `verify` bắt buộc chạy `dotnet list package --vulnerable --include-transitive`.
