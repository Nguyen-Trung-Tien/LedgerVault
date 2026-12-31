# LedgerVault — Application Service Contract & Error Dictionary

> **Nguyên tắc vàng:** Tầng Core / Application **cấm trả chuỗi thông báo lỗi cứng bằng tiếng Việt/Anh** cho UI. Mọi phương thức công khai trả về **`Result<T, AppError>`** kèm mã lỗi chuẩn `ERROR_CODE` ánh xạ `1-1` sang `i18n` key trong `Strings/{lang}/Resources.resw`.

---

## 1. Cấu trúc `Result<T, AppError>`

```csharp
public readonly record struct AppError(
    string Code,
    string I18nKey,
    IReadOnlyDictionary<string, string>? Details = null,
    bool IsRetryable = false);

public sealed record Result<T>
{
    public bool IsSuccess { get; init; }
    public T? Value { get; init; }
    public AppError? Error { get; init; }

    public static Result<T> Ok(T value) => new() { IsSuccess = true, Value = value };
    public static Result<T> Fail(AppError error) => new() { IsSuccess = false, Error = error };
}
```

- Lỗi nghiệp vụ dự kiến (validation, file khóa, trùng lặp, xung đột phiên bản) **không ném Exception** để điều khiển luồng — luôn trả `Result.Fail`.
- `OperationCanceledException` được xử lý riêng ở ranh giới ViewModel để hủy tác vụ sạch sẽ mà không hiện hộp thoại lỗi giả.

---

## 2. Từ điển `ERROR_CODES` (Ánh xạ 1-1 sang i18n key)

| Nhóm | `Code` | `I18nKey` | Ngữ cảnh / Hành động gợi ý |
| :--- | :--- | :--- | :--- |
| **IO** | `IO_FILE_NOT_FOUND` | `Error.IO.FileNotFound` | Đường dẫn CSV/Backup/Receipt không tồn tại |
| **IO** | `IO_FILE_LOCKED` | `Error.IO.FileLocked` | File đang bị Excel/ứng dụng khác mở; hiển thị nút "Thử lại" |
| **IO** | `IO_DISK_FULL` | `Error.IO.DiskFull` | Không đủ dung lượng lưu backup hoặc ảnh hóa đơn |
| **IO** | `IO_PATH_TRAVERSAL` | `Error.IO.PathTraversal` | Đường dẫn vượt khỏi thư mục cho phép (`SafePathValidator`) |
| **IO** | `IO_FILE_TOO_LARGE` | `Error.IO.FileTooLarge` | Ảnh/PDF vượt giới hạn `15 MB` |
| **IO** | `IO_IMAGE_DECODE_FAILED` | `Error.IO.ImageDecodeFailed` | File ảnh hỏng hoặc sai magic bytes |
| **OS_PERM** | `OS_PERM_DENIED` | `Error.OsPerm.Denied` | Không có quyền đọc/ghi file người dùng chọn |
| **OS_PERM** | `OS_PERM_HELLO_UNAVAILABLE` | `Error.OsPerm.HelloUnavailable` | Máy không hỗ trợ hoặc chưa cài Windows Hello |
| **DB** | `DB_BUSY` | `Error.Db.Busy` | SQLite vượt quá `busy_timeout=5000ms` (Retryable) |
| **DB** | `DB_CORRUPT` | `Error.Db.Corrupt` | Kiểm tra toàn vẹn DB thất bại; hướng dẫn khôi phục Backup |
| **DB** | `DB_MIGRATION_FAILED` | `Error.Db.MigrationFailed` | Migration bị lỗi & đã tự động rollback; giữ bản sao lưu trước migration |
| **DB** | `DB_CONSTRAINT_VIOLATION` | `Error.Db.Constraint` | Vi phạm khóa ngoại hoặc ràng buộc duy nhất |
| **VALIDATION** | `VALIDATION_REQUIRED` | `Error.Validation.Required` | Thiếu trường bắt buộc |
| **VALIDATION** | `VALIDATION_INVALID_AMOUNT` | `Error.Validation.InvalidAmount` | Số tiền không hợp lệ, âm hoặc vượt phạm vi `long` |
| **VALIDATION** | `VALIDATION_INVALID_DATE` | `Error.Validation.InvalidDate` | Ngày sai định dạng |
| **VALIDATION** | `VALIDATION_CURRENCY_MISMATCH` | `Error.Validation.CurrencyMismatch` | Khác tiền tệ mà thiếu tỷ giá quy đổi |
| **LEDGER** | `LEDGER_UNBALANCED` | `Error.Ledger.Unbalanced` | Bút toán kép có `Σ Debit != Σ Credit` |
| **LEDGER** | `LEDGER_RECONCILED_LOCKED` | `Error.Ledger.ReconciledLocked` | Không thể sửa/xóa trực tiếp giao dịch đã đối soát |
| **LEDGER** | `LEDGER_ACCOUNT_HAS_ENTRIES` | `Error.Ledger.AccountHasEntries` | Không thể xóa tài khoản đã có phát sinh (chỉ `Archive`) |
| **LEDGER** | `LEDGER_ACCOUNT_NON_ZERO_BALANCE` | `Error.Ledger.AccountNonZeroBalance` | Không thể lưu trữ tài khoản vẫn còn số dư khác `0` |
| **LEDGER** | `LEDGER_ALREADY_REVERSED` | `Error.Ledger.AlreadyReversed` | Giao dịch đã có bút toán đảo trước đó |
| **LEDGER** | `SAVINGS_ALREADY_SETTLED` | `Error.Savings.AlreadySettled` | Sổ tiết kiệm đã tất toán hoặc đã xử lý đáo hạn cho kỳ này |
| **IMPORT** | `IMPORT_SCHEMA_INVALID` | `Error.Import.SchemaInvalid` | Thiếu cột ánh xạ bắt buộc trong CSV/Excel |
| **IMPORT** | `IMPORT_EMPTY_FILE` | `Error.Import.EmptyFile` | File không có dòng dữ liệu hợp lệ |
| **IMPORT** | `IMPORT_REGEX_TIMEOUT` | `Error.Import.RegexTimeout` | Auto-Rule Regex vượt timeout `100ms` |
| **CRYPTO** | `CRYPTO_KEY_UNAVAILABLE` | `Error.Crypto.KeyUnavailable` | Không đọc được Master Key từ DPAPI/Credential Manager |
| **CRYPTO** | `CRYPTO_DECRYPT_FAILED` | `Error.Crypto.DecryptFailed` | Sai mật khẩu backup hoặc file `.lvbackup` bị chỉnh sửa |
| **CRYPTO** | `CRYPTO_INVALID_RECOVERY_KEY` | `Error.Crypto.InvalidRecoveryKey` | Recovery Key sai checksum hoặc không mở được `vault.recovery.envelope` |
| **CRYPTO** | `CRYPTO_INVALID_PIN` | `Error.Crypto.InvalidPin` | PIN không đúng (trả kèm `Details["retryAfterSeconds"]`) |
| **CRYPTO** | `CRYPTO_LOCKED_OUT` | `Error.Crypto.LockedOut` | Đang trong thời gian chờ sau 5 lần nhập sai PIN |
| **CONFLICT** | `CONFLICT_OPTIMISTIC_LOCK` | `Error.Conflict.OptimisticLock` | Bản ghi đã bị thay đổi bởi tác vụ khác (`version` lệch) |
| **CONFLICT** | `CONFLICT_DUPLICATE_NAME` | `Error.Conflict.DuplicateName` | Tên ví/Vault/Template đã tồn tại |
| **INTERNAL** | `INTERNAL_UNEXPECTED` | `Error.Internal.Unexpected` | Lỗi không lường trước (ghi stack trace nội bộ vào log, chỉ hiển thị mã lỗi + correlation ID cho người dùng) |

---

## 3. Danh sách toàn bộ Application Services (`LedgerVault.Application`)

Tất cả các phương thức bất đồng bộ bắt buộc nhận `CancellationToken ct = default`.

| Service Interface | Module | Trách nhiệm chính |
| :--- | :--- | :--- |
| `IVaultService` | M10 | Tạo/mở/đổi tên/đóng/xóa Vault, chuyển đổi Vault đang hoạt động |
| `IAppLockService` | M10 | Thiết lập/xác minh PIN (PBKDF2 + backoff), Windows Hello, quản lý trạng thái khóa/tự khóa |
| `IBackupExportService` | M10 | Sao lưu `.lvbackup` mã hóa, khôi phục có kiểm tra toàn vẹn, xuất báo cáo PDF/Excel |
| `IAccountService` | M1 | CRUD tài khoản/ví đa loại, tính số dư thời gian thực, `Archive` tài khoản |
| `IFxRateService` | M1/M4 | Quản lý bảng tỷ giá chuẩn `major/major` (`exchange_rates`) và quy đổi đa tiền tệ |
| `ICategoryService` | M1/M3 | CRUD danh mục cha/con, cờ `is_essential` cho Runway |
| `ILedgerService` | M1 | Ghi sổ giao dịch thường/chuyển khoản/Split, kiểm tra cân đối `Σ Debit = Σ Credit`, đối soát (`Reconcile`), tạo `Reversal Entry`, truy vấn phân trang/lọc |
| `IStatementImportService` | M2 | Đọc CSV/Excel streaming, quản lý Template ánh xạ cột động, phát hiện trùng (`import_hash`), thực thi batch import có `IProgress<ImportProgress>` |
| `IAutoRuleService` | M2 | CRUD bộ luật tự động, chạy thử (dry-run) và gán danh mục/tag an toàn (Regex timeout `100ms`) |
| `IBudgetService` | M3 | Phân bổ ngân sách phong bì theo tháng, tính `Burn Rate`, `projected_month_end`, `Rollover` |
| `IFinancialHealthService` | M4 | Tính Emergency Runway, Savings Rate, DTI, xu hướng Net Worth theo khoảng thời gian |
| `IForecastService` | M5 | Tạo dự báo dòng tiền 3–12 tháng, CRUD kịch bản **What-If**, phát hiện tháng âm tiền |
| `IDebtService` | M6 | Quản lý thông tin thẻ tín dụng, lịch trả góp, sổ vay/cho vay, mô phỏng **Snowball vs Avalanche** |
| `IRecurringService` | M7 | CRUD quy tắc định kỳ/đăng ký, quét kỳ sắp hạn & quá hạn, ghi sổ nhanh hoặc `Skip` |
| `IAssetValuationService` | M8 | Quản lý tài sản (Tiết kiệm tính lãi đáo hạn, Vàng, Chứng khoán), ghi lịch sử định giá & tính P&L |
| `IReceiptVaultService` | M9 | Xác thực magic bytes + `SafePathValidator`, nén ảnh/tách EXIF, mã hóa AES-256-GCM, nạp/giải phóng stream LRU cache |
| `ISettingsService` | Hệ thống | Đọc/ghi `settings.json` có `schemaVersion`, atomic write, tự khôi phục khi JSON hỏng |
| `IAuditLogService` | Bảo mật | Ghi append-only & truy vấn lịch sử `audit_logs` |
