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
   - Đường dẫn file đi qua `SafePathValidator`.
   - Dùng `await using`/`using` cho mọi `SqliteConnection`/`Stream`.
5. **Unit Tests:**
   - Viết test happy-path, validation error, cân đối kế toán kép (`Σ Debit == Σ Credit`), cancellation, và optimistic lock conflict.
6. **Xác nhận:** Chạy `scripts/verify.ps1` (hoặc `dotnet build` + `dotnet test`).
