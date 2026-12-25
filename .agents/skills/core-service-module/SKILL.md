---
name: core-service-module
description: Implement a clean-architecture Application Service and Infrastructure repository/adapter for LedgerVault with Result<T, AppError>, CancellationToken, Double-Entry safety, and unit tests.
---

# Skill: Core Service Module

## Khi nào sử dụng
Khi thêm hoặc mở rộng một nghiệp vụ trong `LedgerVault.Domain`, `LedgerVault.Application` hoặc `LedgerVault.Infrastructure` (M1–M10).

## Quy trình bắt buộc
1. **Kiểm tra hợp đồng:** Đọc `docs/01-prd-functional-specs.md`, `docs/03-database-storage-schema.md`, và `docs/04-ipc-api-contract-errors.md`.
2. **Domain (`LedgerVault.Domain`):**
   - Không import `Microsoft.UI.*`, `Windows.*`, `Microsoft.Data.Sqlite`.
   - Tiền tệ dùng `long` (đơn vị nhỏ nhất) hoặc `Money` value object; tỷ giá/lãi suất dùng `decimal`. Cấm `float`/`double`.
3. **Application (`LedgerVault.Application`):**
   - Định nghĩa interface `I<Module>Service` với mọi hàm `async` nhận `CancellationToken ct = default`.
   - Mọi hàm trả `Result<T>` với `AppError(Code, I18nKey, ...)`; **cấm trả chuỗi lỗi cứng**.
   - Nếu có thao tác tài chính nhạy cảm, ghi thêm `IAuditLogService`.
4. **Infrastructure (`LedgerVault.Infrastructure`):**
   - 100% SQL parameterized (`SqliteParameter`).
   - Ghi DB đi qua **Single-Writer Gate** (`SemaphoreSlim(1,1)`) và dùng Optimistic Locking (`version`) cho câu lệnh `UPDATE`.
   - Đường dẫn file đi qua `SafePathValidator` / `IFileSystemGuard` (kể cả file ngoài từ Picker/Import/Export/Backup/Updater).
   - **Bất biến Double-Entry Reversal:** Mọi truy vấn tổng hợp số dư tài khoản, dòng tiền và ngân sách bắt buộc dùng `je.status IN ('POSTED', 'RECONCILED', 'REVERSED')` (chỉ loại trừ `DRAFT` và `VOIDED`) để bút toán gốc và bút toán đảo triệt tiêu về đúng `0` (tránh trừ kép).
   - **Đa tiền tệ & Import:** Mọi tổng hợp Net Worth/Tài sản/Nợ/Ngân sách dùng `base_amount_minor` hoặc quy đổi về `vault_metadata.base_currency`; khi import sao kê không gọi `Math.Abs` trước khi lưu dấu `IsInflow` và luôn ghi nhận bảng `import_batches`.
   - **Chiều Debit/Credit cho Liability & Overpayment:** Khi import sao kê, cả `Asset` lẫn `Liability` đều tuân theo `debitTarget = row.IsInflow` (quẹt thẻ `Outflow` → Credit Liability tăng nợ; trả thẻ `Inflow` → Debit Liability giảm nợ). Khi tính tổng nợ/DTI dùng `Math.Max(0L, balanceMinor)`, **cấm `Math.Abs`** vì sẽ biến số dư trả thừa thành nợ.
   - **Khớp tiền tệ tài khoản & chuyển khoản đa tiền tệ:** Mọi bút toán ghi vào `account_id` phải kiểm tra `line.Currency == account.Currency`; khi chuyển khoản đa tiền tệ chỉ yêu cầu `exchange_rate_snapshot != 1` với dòng khác `vault_metadata.base_currency`.
   - **Nguyên tử hóa luồng đa bước:** Các tác vụ ghi sổ + cập nhật trạng thái (`Recurring` post + advance, `Debt` payment + increment installment, `Budget` rollover) bắt buộc chạy trong **1 SQLite transaction** dưới `WriteGate`.
   - **An toàn bộ nhớ LRU Cache nhạy cảm:** Hàm giải mã trả dữ liệu từ cache có `CryptographicOperations.ZeroMemory` (như `ReceiptVaultService`) bắt buộc trả **bản sao phòng vệ (`ToArray()`)**, không trả tham chiếu mảng nội bộ.
   - **Tách bạch gốc và lãi/phí:** Mọi nghiệp vụ đáo hạn/tất toán sổ tiết kiệm hoặc trả nợ/trả góp bắt buộc tách phần gốc thành chuyển khoản (`ASSET↔ASSET` / `LIABILITY↔ASSET`) và chỉ ghi phần lãi/phí vào `INCOME`/`EXPENSE` để không làm sai lệch Thu nhập tháng và `Savings Rate`.
   - **Phân tích biểu thức tiền tệ an toàn:** Mọi parser biểu thức số/tiền tệ (`SmartAmountParser`) bắt buộc thuần `decimal`/`long` (cấm `eval`, `DataTable.Compute`, `float`/`double`).
   - Dùng `await using`/`using` cho mọi `SqliteConnection`/`Stream`.
5. **Unit & Integration Tests:**
   - Viết test happy-path, validation error, cân đối kế toán kép (`Σ Debit == Σ Credit`), assert số dư bằng `0` sau khi `ReverseEntryAsync`, cancellation, và optimistic lock conflict.
6. **Xác nhận:** Chạy `scripts/verify.ps1` (hoặc `dotnet build` + `dotnet test`).
