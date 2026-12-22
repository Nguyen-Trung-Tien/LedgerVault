# LedgerVault — Security, Key Management & Dependency Policy

> **Privilege Mode:** `STANDARD_USER` (cấm yêu cầu quyền Administrator)  
> **Infra Mode:** `NONE` (Local-First, không có backend server)  
> **Roles:** `SINGLE_OWNER` (cô lập dữ liệu theo Multi-Vault độc lập)

---

## 1. Kiến trúc mã hóa dữ liệu (At-Rest Encryption)

### 1.1 SQLCipher AES-256 cho toàn bộ Vault
- Mỗi Vault lưu trữ tại `%LOCALAPPDATA%\LedgerVault\vaults\{vaultId}\ledger.db`.
- Mã hóa **toàn trang (full-database encryption)** bằng **SQLCipher (`SQLitePCLRaw.bundle_e_sqlcipher`)** bao gồm cả dữ liệu bảng, index, metadata và file nhật ký **`ledger.db-wal`**.
- **Cấu hình mật mã bắt buộc:**
  - KDF: `PBKDF2-HMAC-SHA512` (`PRAGMA kdf_iter = 256000;`)
  - Cipher: `AES-256-CBC` với `HMAC-SHA512` kiểm tra toàn vẹn trang (`PRAGMA cipher_hmac_algorithm = HMAC_SHA512;`).
  - **Cấm tuyệt đối** ghi khóa SQLCipher ra log, exception message, file JSON, hay command line arguments.

### 1.2 Bảo vệ Master Key bằng Windows DPAPI + **Recovery Key Độc Lập**
- Khi tạo Vault mới, hệ thống sinh **Master Key (VMK) ngẫu nhiên 256-bit** (`RandomNumberGenerator.GetBytes(32)`).
- **Lớp 1 — Phiên cục bộ (Windows DPAPI / Credential Manager):** VMK được bọc (wrap) bởi `ProtectedData.Protect` (`DataProtectionScope.CurrentUser`) + entropy riêng theo `vaultId`, lưu vào Windows Credential Manager (`LedgerVault/VaultKey/{vaultId}`) hoặc file key blob đã mã hóa DPAPI.
- **Lớp 2 — Recovery Key (Khôi phục khi cài lại Windows / đổi máy):**
  - Ngay lúc khởi tạo Vault, hệ thống sinh **Recovery Key 256-bit** độc lập (dạng **8 nhóm × 6 ký tự Base32** có checksum, ví dụ `XXXX-XXXX-...` hoặc 24 từ khóa khôi phục chuẩn).
  - Recovery Key được dùng để dẫn xuất **Key-Encryption-Key (KEK)** thông qua **`Argon2id`** (fallback `PBKDF2-HMAC-SHA512 ≥ 310.000` vòng lặp + salt 16 byte), sau đó bọc lại VMK bằng **`AES-256-GCM`** và lưu thành `vault.recovery.envelope` (nằm cạnh `ledger.db`).
  - **UX bắt buộc:** Màn hình tạo Vault chỉ hiển thị Recovery Key **một lần duy nhất**, kèm nút Sao chép/In PDF giấy khôi phục và checkbox xác nhận *"Tôi đã lưu Recovery Key ở nơi an toàn ngoài máy tính này"*.
  - Hỗ trợ luồng **"Xoay vòng Recovery Key" (Rotate)** trong Settings (giải mã VMK bằng khóa cũ/DPAPI → tạo Recovery Key mới → ghi lại `vault.recovery.envelope` nguyên tử + ghi `audit_logs`).
- Xóa sạch buffer VMK/KEK khỏi bộ nhớ ngay sau khi mở kết nối DB hoặc bọc khóa bằng `CryptographicOperations.ZeroMemory(keyBytes)`.

### 1.3 Mã hóa File Backup (`.lvbackup`) bằng Mật khẩu riêng
- Khi xuất `.lvbackup`, người dùng **bắt buộc nhập mật khẩu sao lưu riêng** (tối thiểu 10 ký tự; **không phụ thuộc Windows DPAPI**, không mặc định dùng PIN 6 số).
- Dẫn xuất khóa sao lưu bằng **`Argon2id`** *(tối ưu: `m=65536 KiB`, `t=3`, `p=4`; fallback `PBKDF2-HMAC-SHA512` nếu môi trường giới hạn)* + salt ngẫu nhiên 16 byte.
- Đóng gói và mã hóa toàn bộ snapshot (`VACUUM INTO` của `ledger.db` + `receipts/` + `manifest.json` kèm SHA-256) bằng **`AES-256-GCM`**. File `.lvbackup` khôi phục được trọn vẹn trên **bất kỳ máy Windows 11 nào hoặc sau khi cài lại Windows** chỉ bằng mật khẩu sao lưu (hoặc Recovery Key của Vault).

### 1.4 Mã hóa Receipt Vault
- Mặc định mỗi ảnh hóa đơn trong `receipts/{vaultId}/` được mã hóa bằng **`AES-256-GCM`** với DEK dẫn xuất từ Master Key của Vault (hoặc lưu nguyên vẹn trong gói `.lvbackup` mã hóa khi backup).
- Khi người dùng bấm "Mở bằng ứng dụng ngoài", giải mã ra file tạm duy nhất trong `%LOCALAPPDATA%\LedgerVault\temp\` và dọn sạch khi đóng/khóa ứng dụng.

---

## 2. Khóa ứng dụng (App Lock: PIN & Windows Hello)

- **PIN (6 chữ số):**
  - Băm bằng `PBKDF2-SHA512` (≥ `210.000` vòng lặp) + salt ngẫu nhiên 16 byte riêng cho mỗi Vault.
  - So sánh bằng `CryptographicOperations.FixedTimeEquals` chống timing attack.
  - **Chống dò mã:** Sai 5 lần liên tiếp kích hoạt backoff lũy tiến (`30s → 2m → 10m → 30m`). Không xóa dữ liệu người dùng.
- **Windows Hello:** Tích hợp qua `Windows.Security.Credentials.UI.UserConsentVerifier` để mở khóa nhanh khi máy có sinh trắc học/PIN Windows.
- **Auto-Lock:** Tự động khóa cửa sổ và xóa cache ảnh giải mã khi:
  - Không thao tác quá thời gian cấu hình (mặc định `5 phút`, tùy chọn `1/5/15/30 phút/Không`).
  - Máy tính chuyển sang Sleep/Lock Session (`SystemEvents.SessionSwitch`).
  - Người dùng nhấn phím tắt khóa nhanh (`Ctrl+L`).

---

## 3. Chống lỗ hổng cốt lõi (Path Traversal, SQLi, File Safety)

### 3.1 Chống Path Traversal (`Path.GetFullPath()`)
Mọi thao tác đọc/ghi liên quan đến Receipt Vault, CSV Import, Backup/Restore và Export phải đi qua `SafePathValidator`:
1. Chuẩn hóa bằng `Path.GetFullPath(candidatePath)`.
2. Kiểm tra `normalized.StartsWith(allowedRootNormalized + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)`.
3. Chặn ký tự null (`\0`), NTFS alternate data streams (`:`), tên thiết bị dành riêng (`CON`, `NUL`, `AUX`, `PRN`).
4. Chỉ chấp nhận file có phần mở rộng trong allowlist và kiểm tra **magic bytes** (VD: JPEG `FF D8 FF`, PNG `89 50 4E 47`, PDF `%PDF-`).

### 3.2 Parameterized Queries 100%
- **Cấm tuyệt đối** nối chuỗi SQL từ input người dùng, tên cột template CSV, hay mô tả giao dịch.
- Mọi truy vấn `Microsoft.Data.Sqlite` bắt buộc dùng `SqliteParameter` (`@param`).
- Các tham số `ORDER BY` hoặc tên cột động phải ánh xạ qua `allowlist` enum/dictionary cố định.

### 3.3 `audit_logs` Append-Only
Ghi lại không thể sửa/xóa (chỉ `INSERT`, chặn `UPDATE`/`DELETE` bằng SQLite trigger) cho các thao tác nhạy cảm:
- Tạo/Mở/Đổi tên/Xóa Vault.
- Khóa/Mở khóa kỳ đối soát (`RECONCILE_LOCK` / `RECONCILE_UNLOCK`).
- Tạo bút toán đảo (`REVERSAL`) hoặc void giao dịch đã ghi sổ (`VOID`).
- Import CSV hàng loạt (lưu tên file hash, số dòng thành công/bỏ qua/lỗi).
- Đổi PIN, bật/tắt Windows Hello, Xuất/Khôi phục Backup.

---

## 4. Ma trận quyền truy cập tệp (File Permission Matrix — 4 Tier)

| Tier | Thư mục / Tệp | Quyền tối đa | Ghi chú |
| :--- | :--- | :--- | :--- |
| **Tier 1 — Read-Only App Package** | Thư mục cài đặt MSIX | Read/Execute | Cấm ghi DB, config hay log vào thư mục cài đặt |
| **Tier 2 — Vault Data (Private)** | `%LOCALAPPDATA%\LedgerVault\vaults\{id}\` | Read/Write (`STANDARD_USER`) | Chứa `ledger.db`, `-wal`, `-shm`, `receipts/` (đã mã hóa AES-256) |
| **Tier 3 — User Config & Logs** | `%LOCALAPPDATA%\LedgerVault\config\` & `logs\` | Read/Write (`STANDARD_USER`) | `settings.json` (không chứa secret), log xoay vòng tối đa 10 MB, ẩn PII/số tiền |
| **Tier 4 — User-Selected External** | File CSV/Excel/Backup/Export ngoài app | Chỉ truy cập đường dẫn người dùng chọn qua FilePicker/Drop | Xác thực qua `SafePathValidator`; không quét toàn bộ ổ đĩa |

---

## 5. Quản trị Dependency & Bảo mật Chuỗi cung ứng (`NuGetAudit`)

### 5.1 Central Package Management (`Directory.Packages.props`)
- Bắt buộc bật `<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>`.
- Chỉ dùng phiên bản **Stable mới nhất** (cấm gói `preview`, `alpha`, `beta`, `rc`).
- Khai báo tập trung mọi package (`CommunityToolkit.Mvvm`, `Microsoft.Data.Sqlite`, `SQLitePCLRaw.bundle_e_sqlcipher`, `Microsoft.WindowsAppSDK`, `ClosedXML`/`CsvHelper`, test framework...) tại gốc repository.

### 5.2 Cấu hình `NuGetAudit` trong `Directory.Build.props`
```xml
<Project>
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <NuGetAudit>true</NuGetAudit>
    <NuGetAuditMode>all</NuGetAuditMode>
    <NuGetAuditLevel>moderate</NuGetAuditLevel>
    <WarningsAsErrors>$(WarningsAsErrors);NU1902;NU1903;NU1904</WarningsAsErrors>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
  </PropertyGroup>
</Project>
```
- Cổng `verify` bắt buộc chạy:
  ```powershell
  dotnet list LedgerVault.sln package --vulnerable --include-transitive
  ```
- Bất kỳ lỗ hổng mức `Moderate`, `High`, hoặc `Critical` (`NU1902`, `NU1903`, `NU1904`) đều làm **fail build**.

### 5.3 Kiểm soát cập nhật runtime `.NET 10 LTS`
- Theo [ADR-001](adr/ADR-001-topology-dotnet10-packaging.md), ứng dụng đóng gói **Self-Contained + MSIX App Installer** để đảm bảo độc lập và chạy ổn định trên mọi máy Windows 11, đồng thời có quy trình kiểm tra bản vá `.NET 10 LTS` hàng tháng và phát hành gói MSIX cập nhật kèm nhắc người dùng trong phần Settings.
