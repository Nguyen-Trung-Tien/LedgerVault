# ADR-003: Storage, SQLite WAL, SQLCipher Encryption & Migration Safety

- **Status:** Accepted
- **Date:** 2026-12-22
- **Related:** [02-security-privilege-rbac.md](../02-security-privilege-rbac.md), [03-database-storage-schema.md](../03-database-storage-schema.md)

## Context
Dữ liệu sổ cái tài chính cá nhân đòi hỏi độ tin cậy và bảo mật nghiêm ngặt:
- Mã hóa toàn bộ dữ liệu tại nghỉ (bao gồm file `.db-wal`).
- Không xảy ra sai số dấu phẩy động khi cộng trừ số tiền và quy đổi ngoại tệ.
- Không mất dữ liệu người dùng khi cài lại Windows hoặc nâng cấp schema DB.

## Decision
1. **SQLite WAL + SQLCipher AES-256:**
   - Dùng `Microsoft.Data.Sqlite` + `SQLitePCLRaw.bundle_e_sqlcipher` (bản Stable mới nhất qua `Directory.Packages.props`).
   - Cấu hình kết nối bắt buộc: `PRAGMA journal_mode=WAL;`, `PRAGMA synchronous=NORMAL;`, `PRAGMA foreign_keys=ON;`, `PRAGMA busy_timeout=5000;`, `PRAGMA kdf_iter=256000;`, `PRAGMA cipher_hmac_algorithm=HMAC_SHA512;`.
   - Điều phối ghi bằng **Single-Writer Gate** (`SemaphoreSlim(1, 1)`) để ngăn lỗi `SQLITE_BUSY` khi tác vụ nền chạy song song.
2. **Bảo vệ Master Key bằng DPAPI + Recovery Key Độc Lập:**
   - Master Key 256-bit lưu cục bộ được bọc bằng **Windows DPAPI** (`CurrentUser`) / Credential Manager.
   - Khi khởi tạo Vault, bắt buộc sinh **Recovery Key** độc lập để khôi phục Master Key nếu cài lại Windows/đổi máy; file backup `.lvbackup` được mã hóa bằng mật khẩu riêng qua `Argon2id` (hoặc `PBKDF2`).
3. **Độ chính xác tiền tệ (Cấm tuyệt đối `REAL`/`float`/`double`):**
   - Toàn bộ số tiền lưu dạng **`INTEGER`** theo đơn vị nhỏ nhất (`VND`: `1 đ`, `USD`: `1 cent`).
   - Tỷ giá (`exchange_rate_snapshot`), lãi suất và số lượng tài sản lưu dạng **`TEXT`** invariant culture và parse bằng `decimal`.
   - Bất biến kế toán kép: `Σ Debit_base - Σ Credit_base == 0` trước khi commit `POSTED`.
4. **Migration Safety & User Config Resilience:**
   - Migration đánh số tăng dần, **append-only** (cấm sửa/xóa migration cũ).
   - Tự sao lưu trước migration bằng `VACUUM INTO` (`backups/pre_migration_v{current}_{timestamp}.db`).
   - Áp dụng **Optimistic Locking** (`version` column).
   - User Config JSON có `schemaVersion` và tự khôi phục về mặc định an toàn kèm sao lưu file lỗi khi JSON hỏng.

## Consequences
- **Tích cực:** An toàn dữ liệu tài chính cục bộ cấp cao, không sai số làm tròn, chống mất dữ liệu khi migration lỗi hoặc cài lại Windows.
- **Đánh đổi:** Không mở được file `ledger.db` bằng SQLite viewer thông thường (chỉ mở bằng công cụ hỗ trợ SQLCipher với đúng khóa).
