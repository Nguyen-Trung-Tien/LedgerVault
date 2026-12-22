# ADR-002: Async, Threading, Cancellation & Memory Lifecycle

- **Status:** Accepted
- **Date:** 2026-12-22
- **Related:** [00-project-brief.md](../00-project-brief.md), [05-design-system-ui-spec.md](../05-design-system-ui-spec.md)

## Context
Các thao tác đặc thù của `LedgerVault` như import sao kê CSV/Excel 10.000–50.000 dòng, truy vấn sổ cái SQLCipher, tính toán dự báo dòng tiền What-If 12 tháng và giải mã ảnh hóa đơn trong Receipt Vault có thể gây:
- Đóng băng UI Thread (`Not Responding`, drop frame dưới `60fps`).
- Rò rỉ RAM và giữ file handle ảnh/DB trên Windows khiến thao tác Backup hoặc xóa file thất bại.
- Sai lệch trạng thái khi người dùng chuyển trang hoặc gõ tìm kiếm liên tục.

## Decision
1. **Non-Blocking UI Thread:**
   - **Cấm tuyệt đối** `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` trong toàn bộ solution.
   - Mọi I/O, truy vấn SQLite, parse CSV/Excel, nén/giải mã ảnh và tính toán Forecast phải dùng `async`/`await` (đẩy tác vụ CPU-bound sang `Task.Run`).
   - Mọi cập nhật UI từ luồng nền đi qua `DispatcherQueue.TryEnqueue`.
2. **CancellationToken Xuyên Suốt:**
   - Toàn bộ method `async` ở tầng `Application` và `Infrastructure` bắt buộc nhận `CancellationToken ct = default`.
   - ViewModel quản lý `CancellationTokenSource` riêng cho search/filter/import/forecast; gọi `Cancel()` và `Dispose()` khi đổi truy vấn, nhấn Hủy hoặc rời trang (`OnNavigatedFrom`).
3. **Deterministic Memory & File Handle Lifecycle:**
   - Mọi `Stream`, `SqliteConnection`, `SqliteCommand`, `SqliteDataReader`, `CancellationTokenSource`, `SemaphoreSlim` phải được giải phóng qua `using` / `await using` / `IDisposable`.
   - Ảnh **Receipt Vault** giải mã sang memory stream với `DecodePixelWidth` giới hạn; không giữ `FileStream` mở dài hạn. Thumbnail dùng LRU cache cố định **`≤ 20 MB`** và xóa sạch khi `App Lock`.
   - Hủy đăng ký event handler (`-=`) khi `Page`/`ViewModel` bị unload.
   - Danh sách `> 50` dòng bắt buộc dùng UI Virtualization (`ListView` / `ItemsRepeater` ảo hóa).

## Consequences
- **Tích cực:** Giữ `0` UI freeze `> 16ms`, cuộn ổn định `60fps`, Working Set ổn định (`< 180 MB` idle, `< 350 MB` peak), không bị lỗi khóa file khi Backup/Restore.
- **Đánh đổi:** Đòi hỏi kỷ luật kiểm soát vòng đời `CancellationTokenSource` và `IDisposable` trong mọi ViewModel và Service.
