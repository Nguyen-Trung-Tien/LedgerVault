# ADR-003: SQLite WAL, SQLCipher, Double-Entry Precision & Safe Migrations

- **Status:** Accepted
- **Date:** 2026-12-22

## Context
Dữ liệu tài chính cá nhân đòi hỏi 3 bảo đảm không thể thương lượng:
1. Bảo mật tuyệt đối file dữ liệu cục bộ (bao gồm cả file WAL).
2. Độ chính xác số học tuyệt đối (không sai số dấu phẩy động).
3. An toàn khi nâng cấp schema qua các phiên bản (không mất dữ liệu người dùng).

## Decision
1. **SQLCipher AES-256 + WAL:**
   - Dùng `Microsoft.Data.Sqlite` kết hợp `SQLitePCLRaw.bundle_e_sqlcipher` (bản Stable mới nhất qua `Directory.Packages.props`).
   - Mã hóa toàn trang (`PRAGMA kdf_iter = 256000;`, `PRAGMA cipher_hmac_algorithm = HMAC_SHA512;`), áp dụng cả cho file `.db-wal`.
   - Bật `WAL`, `synchronous = NORMAL`, `foreign_keys = ON`, `busy_timeout = 5000`, và **Single-Writer Gate** (`SemaphoreSlim(1, 1)`).
2. **Double-Entry Precision (Cấm `REAL`/`float`/`double`):**
   - Toàn bộ giá trị tiền tệ lưu dưới dạng **`INTEGER`** theo đơn vị nhỏ nhất (`VND`: `1 đ`, `USD`: `1 cent`).
   - Tỷ giá, lãi suất `%/năm` và số lượng tài sản (vàng/cổ phiếu) lưu dạng **`TEXT`** invariant culture và parse bằng `decimal`.
   - Mọi `journal_entries` chỉ được `POSTED` khi `Σ Debit_base - Σ Credit_base == 0` (kiểm tra trong Domain + trước khi commit transaction).
3. **Migration Safety & Backup:**
   - Migration đánh số tăng dần, **append-only** (cấm sửa file migration cũ).
   - Trước khi chạy bất kỳ migration nào, hệ thống tự động tạo bản sao lưu `VACUUM INTO` (`backups/pre_migration_v{current}_{timestamp}.db`).
   - Sử dụng `Optimistic Locking` (`version` column) để chống ghi đè đồng thời.

## Consequences
- **Tích cực:** An toàn dữ liệu cấp độ ngân hàng cá nhân, zero floating-point drift, không mất dữ liệu khi migration lỗi hoặc mất điện.
- **Đánh đổi:** Cần quy ước rõ `currency_exponent` cho từng loại tiền tệ và không thể mở trực tiếp file `ledger.db` bằng công cụ SQLite thông thường (chỉ mở được bằng công cụ hỗ trợ SQLCipher + đúng Master Key).
