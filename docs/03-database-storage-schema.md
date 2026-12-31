# LedgerVault — Database & Local Storage Schema

> **Engine:** SQLite 3 + **SQLCipher (AES-256)**  
> **File per Vault:** `%LOCALAPPDATA%\LedgerVault\vaults\{vaultId}\ledger.db`  
> **Quy tắc tiền tệ tối thượng:** Bắt buộc dùng **`INTEGER`** (đơn vị tiền tệ nhỏ nhất: VND = `1 đ`, USD = `1 cent`) hoặc **`TEXT`** chuẩn `decimal` (cho tỷ giá/số lượng tài sản). **CẤM TUYỆT ĐỐI `REAL` / `float` / `double`**.

---

## 1. Cấu hình PRAGMA bắt buộc khi mở kết nối

Mỗi khi mở kết nối SQLite/SQLCipher, `SqliteConnectionFactory` bắt buộc thực thi theo đúng thứ tự:

```sql
-- 1. Khóa mã hóa SQLCipher (phải chạy đầu tiên)
PRAGMA key = @key;
PRAGMA kdf_iter = 256000;
PRAGMA cipher_hmac_algorithm = HMAC_SHA512;

-- 2. Độ bền, đồng thời & toàn vẹn quan hệ
PRAGMA journal_mode = WAL;
PRAGMA synchronous = NORMAL;
PRAGMA foreign_keys = ON;
PRAGMA busy_timeout = 5000;
PRAGMA temp_store = MEMORY;
```

- **Optimistic Locking:** Mọi bảng nghiệp vụ chính có cột `version INTEGER NOT NULL DEFAULT 1`. Câu lệnh `UPDATE` bắt buộc kèm `WHERE id = @id AND version = @expectedVersion`, nếu `rowsAffected == 0` trả lỗi `CONFLICT_OPTIMISTIC_LOCK`.
- **Single-Writer Gate:** Tất cả thao tác ghi đi qua `SemaphoreSlim(1, 1)` trong phạm vi tiến trình để tránh contention `SQLITE_BUSY` với Background Worker.

---

## 2. Mermaid ERD (Sơ đồ thực thể quan hệ)

```mermaid
erDiagram
    VAULT_METADATA {
        TEXT id PK "UUIDv7"
        TEXT name
        TEXT base_currency "DEFAULT 'VND' (VND|USD)"
        INTEGER base_currency_exponent "0 for VND, 2 for USD"
        TEXT created_at "ISO-8601 UTC"
        TEXT updated_at "ISO-8601 UTC"
    }

    ACCOUNTS ||--o{ JOURNAL_LINES : "posts"
    JOURNAL_ENTRIES ||--|{ JOURNAL_LINES : "contains (sum=0)"
    JOURNAL_ENTRIES ||--o{ RECEIPTS : "attaches"
    JOURNAL_ENTRIES ||--o| JOURNAL_ENTRIES : "reverses"
    ACCOUNTS ||--o| DEBT_PROFILES : "has details"
    ACCOUNTS ||--o{ ASSET_VALUATIONS : "tracks history"
    CATEGORIES ||--o{ BUDGET_ENVELOPES : "allocated in"
    CATEGORIES ||--o{ JOURNAL_LINES : "classifies"
    CATEGORIES ||--o{ AUTO_RULES : "assigns"
    IMPORT_TEMPLATES ||--o{ IMPORT_BATCHES : "uses"
    IMPORT_BATCHES ||--o{ JOURNAL_ENTRIES : "imports"
    RECURRING_RULES ||--o{ JOURNAL_ENTRIES : "generates"
    FORECAST_SCENARIOS ||--o{ SCENARIO_ITEMS : "models"

    ACCOUNTS {
        TEXT id PK "UUIDv7"
        TEXT name
        TEXT type "ASSET|LIABILITY|EQUITY|INCOME|EXPENSE"
        TEXT sub_type "CASH|BANK|CREDIT_CARD|SAVINGS|INVESTMENT|GOLD|LOAN"
        TEXT currency "VND|USD"
        INTEGER currency_exponent "0 for VND, 2 for USD"
        INTEGER is_liquid "0|1 (tinh cho Runway)"
        INTEGER is_archived "0|1"
        INTEGER version
        TEXT created_at "ISO-8601 UTC"
        TEXT updated_at "ISO-8601 UTC"
    }

    CATEGORIES {
        TEXT id PK
        TEXT parent_id FK
        TEXT name
        TEXT kind "INCOME|EXPENSE"
        INTEGER is_essential "0|1 (tinh cho Emergency Runway)"
        TEXT icon_key
        TEXT color_token
        INTEGER sort_order
    }

    JOURNAL_ENTRIES {
        TEXT id PK
        TEXT entry_date "YYYY-MM-DD"
        TEXT description
        TEXT status "DRAFT|POSTED|RECONCILED|REVERSED|VOIDED"
        TEXT entry_type "STANDARD|TRANSFER|SPLIT|OPENING|REVERSAL|ADJUSTMENT"
        TEXT reversed_entry_id FK
        TEXT import_batch_id FK
        TEXT recurring_rule_id FK
        TEXT import_hash UK "SHA-256 deduplication"
        TEXT notes
        INTEGER version
        TEXT created_at
        TEXT updated_at
    }

    JOURNAL_LINES {
        TEXT id PK
        TEXT entry_id FK
        TEXT account_id FK
        TEXT category_id FK
        TEXT direction "DEBIT|CREDIT"
        INTEGER amount_minor "So nguyen >= 0"
        TEXT currency
        INTEGER base_amount_minor "Quy doi base_currency >= 0"
        TEXT exchange_rate_snapshot "Decimal string invariant (exact, cam float)"
        TEXT memo
    }

    BUDGET_ENVELOPES {
        TEXT id PK
        TEXT month_key "YYYY-MM"
        TEXT category_id FK
        INTEGER allocated_minor
        INTEGER rollover_enabled "0|1"
        INTEGER rollover_carry_minor
        INTEGER version
    }

    DEBT_PROFILES {
        TEXT account_id PK_FK
        INTEGER credit_limit_minor
        INTEGER statement_day "1..28"
        INTEGER due_day "1..28"
        TEXT annual_interest_rate_text "Decimal string e.g. 18.5"
        INTEGER minimum_payment_minor
        INTEGER total_installments
        INTEGER paid_installments
        TEXT maturity_date "YYYY-MM-DD"
    }

    ASSET_VALUATIONS {
        TEXT id PK
        TEXT account_id FK
        TEXT valuation_date "YYYY-MM-DD"
        TEXT quantity_text "Decimal string"
        INTEGER unit_price_minor
        INTEGER total_value_minor
        TEXT source "MANUAL|MATURITY_CALC"
    }

    RECURRING_RULES {
        TEXT id PK
        TEXT name
        TEXT frequency "WEEKLY|MONTHLY|QUARTERLY|YEARLY"
        INTEGER interval_count
        INTEGER day_of_month "1..31"
        TEXT next_due_date "YYYY-MM-DD"
        INTEGER remind_days_before
        TEXT entry_template_json
        INTEGER is_active "0|1"
        INTEGER version
    }

    AUTO_RULES {
        TEXT id PK
        TEXT name
        INTEGER priority
        TEXT match_field "DESCRIPTION|REF_CODE|AMOUNT"
        TEXT match_operator "CONTAINS|EQUALS|REGEX|RANGE"
        TEXT match_pattern
        TEXT target_category_id FK
        TEXT target_tags_json
        INTEGER is_enabled "0|1"
    }

    IMPORT_TEMPLATES {
        TEXT id PK
        TEXT name
        TEXT delimiter
        TEXT encoding
        TEXT date_format
        TEXT decimal_separator
        TEXT column_map_json
        INTEGER skip_header_rows
    }

    IMPORT_BATCHES {
        TEXT id PK
        TEXT template_id FK
        TEXT source_file_name
        TEXT source_file_sha256
        INTEGER total_rows
        INTEGER imported_rows
        INTEGER skipped_duplicates
        INTEGER error_rows
        TEXT imported_at
    }

    RECEIPTS {
        TEXT id PK
        TEXT entry_id FK
        TEXT relative_path "receipts/{yyyy}/{MM}/{uuid}.bin"
        TEXT original_mime
        INTEGER original_size_bytes
        INTEGER stored_size_bytes
        TEXT sha256
        INTEGER is_encrypted "0|1"
        TEXT created_at
    }

    FORECAST_SCENARIOS {
        TEXT id PK
        TEXT name
        INTEGER horizon_months "3|6|12"
        INTEGER safety_buffer_minor
        INTEGER is_baseline "0|1"
        TEXT updated_at
    }

    SCENARIO_ITEMS {
        TEXT id PK
        TEXT scenario_id FK
        TEXT name
        TEXT kind "INCOME|EXPENSE|INSTALLMENT"
        INTEGER amount_minor
        TEXT start_month "YYYY-MM"
        INTEGER duration_months
    }

    AUDIT_LOGS {
        TEXT id PK
        TEXT occurred_at
        TEXT event_code
        TEXT entity_type
        TEXT entity_id
        TEXT metadata_json "Khong chua PII/secret"
    }

    SCHEMA_MIGRATIONS {
        INTEGER version PK
        TEXT name
        TEXT applied_at
        TEXT checksum_sha256
    }

    SAVINGS_PROFILES {
        TEXT account_id PK, FK
        INTEGER principal_minor
        TEXT annual_rate_text
        TEXT early_rate_text
        INTEGER term_months
        TEXT start_date "YYYY-MM-DD"
        TEXT maturity_date "YYYY-MM-DD"
        TEXT rollover_mode "NONE|PRINCIPAL_ONLY|PRINCIPAL_AND_INTEREST"
        TEXT payout_account_id FK
        TEXT status "ACTIVE|SETTLED"
        INTEGER version
        TEXT created_at
        TEXT updated_at
    }

    EXCHANGE_RATES {
        TEXT id PK
        TEXT base_currency "VND|USD"
        TEXT quote_currency "USD|VND"
        TEXT rate_text "Decimal major-per-major"
        TEXT as_of_date "YYYY-MM-DD"
        TEXT source "MANUAL|TRANSACTION|SYSTEM_DEFAULT"
        TEXT created_at
    }
```

---

## 3. Ràng buộc toàn vẹn & Indexes quan trọng

1. **Indexes hiệu năng (mục tiêu `< 120ms` trên 50.000 dòng):**
   - `idx_journal_entries_date_status ON journal_entries(entry_date DESC, status)`
   - `idx_journal_entries_date_created_status ON journal_entries(entry_date DESC, created_at DESC, status)` *(Migration `0003`)*
   - `idx_journal_entries_import_hash ON journal_entries(import_hash) WHERE import_hash IS NOT NULL AND status != 'VOIDED'` *(Migration `0003`)*
   - `idx_journal_lines_entry ON journal_lines(entry_id)`
   - `idx_journal_lines_account ON journal_lines(account_id, category_id)`
   - `idx_budget_month_category ON budget_envelopes(month_key, category_id) UNIQUE`
   - `idx_asset_valuations_acc_date ON asset_valuations(account_id, valuation_date DESC)`
   - `idx_savings_profiles_status_maturity ON savings_profiles(status, maturity_date)` *(Migration `0002`)*
   - `idx_exchange_rates_pair_date ON exchange_rates(quote_currency, base_currency, as_of_date DESC, created_at DESC)` *(Migration `0003`)*
   - `idx_receipts_entry_id ON receipts(entry_id)` *(Migration `0003`)*
   - `idx_audit_logs_occurred ON audit_logs(occurred_at DESC)`
2. **Triggers bảo vệ Append-Only cho `audit_logs`:**
   ```sql
   CREATE TRIGGER trg_audit_logs_no_update
   BEFORE UPDATE ON audit_logs
   BEGIN
       SELECT RAISE(ABORT, 'audit_logs is append-only');
   END;

   CREATE TRIGGER trg_audit_logs_no_delete
   BEFORE DELETE ON audit_logs
   BEGIN
       SELECT RAISE(ABORT, 'audit_logs is append-only');
   END;
   ```
3. **Kiểu dữ liệu cấm:** Quy tắc kiểm tra tự động (code review & migration check) từ chối mọi cột khai báo `REAL`, `FLOAT`, `DOUBLE` trong toàn bộ script migration.
4. **Quy tắc Đa tiền tệ & `exchange_rate_snapshot`:**
   - Bảng `vault_metadata` khóa cứng `base_currency` cho từng Vault (mặc định `'VND'`, `base_currency_exponent = 0`).
   - Mọi `journal_line` có `currency == base_currency` lưu `exchange_rate_snapshot = '1'`.
   - Mọi giao dịch **khác tiền tệ gốc** (ví dụ chi/tài khoản `USD` trong Vault `VND`) **bắt buộc lưu `exchange_rate_snapshot`** dạng `TEXT` chuẩn `decimal` invariant culture (ví dụ `'25450.00'`), tuyệt đối **cấm `float`/`double`/`REAL`**.
   - `base_amount_minor` được tính và chụp lại tại thời điểm ghi sổ (`amount_minor * exchange_rate_snapshot` quy đổi về `base_currency_exponent`, làm tròn `MidpointRounding.AwayFromZero`). Thay đổi tỷ giá thị trường sau này **không làm sai lệch báo cáo lịch sử hay Net Worth quá khứ**.

---

## 4. Chiến lược Migration an toàn & Tự sao lưu

1. **Append-Only Migrations:** Mỗi migration là một file đánh số tuần tự (`0001_initial_schema.sql`, `0002_...sql`) nhúng dạng embedded resource, **cấm sửa migration đã phát hành**.
2. **Pre-Migration Backup bắt buộc:** Trước khi áp dụng bất kỳ migration mới nào (`db.version < latest.version`), `MigrationRunner` tự động tạo bản snapshot:
   `backups/pre_migration_v{current}_{yyyyMMddHHmmss}.db` bằng `VACUUM INTO` (giữ tối đa 5 bản gần nhất).
3. **Atomic Transaction:** Mỗi file migration chạy trong `BEGIN IMMEDIATE; ... INSERT INTO schema_migrations ...; COMMIT;`. Lỗi bất kỳ tự động `ROLLBACK;` và khôi phục trạng thái an toàn.
4. **Seed Idempotent:** Danh mục mặc định (`Ăn uống`, `Nhà ở`, `Di chuyển`, `Lương`, `Chuyển khoản`...) dùng `INSERT OR IGNORE` với ID cố định, an toàn khi chạy lặp lại.

---

## 5. User Config JSON (`settings.json`)

Lưu tại `%LOCALAPPDATA%\LedgerVault\config\settings.json` (tuyệt đối **không chứa mật khẩu, PIN hash hay khóa DB**):

```json
{
  "schemaVersion": 1,
  "language": "vi",
  "themeMode": "System",
  "lastVaultId": null,
  "autoLockMinutes": 5,
  "window": {
    "x": 120,
    "y": 80,
    "width": 1360,
    "height": 840,
    "isMaximized": false
  },
  "privacyMaskEnabled": false,
  "lastBackupReminderUtc": null
}
```

- **Tự khôi phục khi hỏng:** Khi parse JSON thất bại hoặc `schemaVersion` không hợp lệ, `SettingsStore` đổi tên file cũ thành `settings.corrupt.{timestamp}.json`, ghi log cảnh báo và tự tái tạo cấu hình mặc định (ghi atomic qua file `.tmp` + `File.Replace`).
