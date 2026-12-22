# ADR-002: Async, CancellationToken & Memory/Handle Lifecycle

- **Status:** Accepted
- **Date:** 2026-12-22

## Context
Trên ứng dụng Desktop WinUI 3, các tác vụ nặng như đọc CSV 10.000–50.000 dòng, chạy SQLCipher query, tính toán dự báo What-If 12 tháng và giải mã ảnh Receipt Vault có thể gây đóng băng UI Thread (`Not Responding`), rò rỉ bộ nhớ (RAM phình dần) hoặc khóa file ảnh trên Windows.

## Decision
1. **Non-blocking UI Thread:**
   - **Cấm tuyệt đối** `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` trên UI Thread hoặc trong Application/Infrastructure layer.
   - Mọi thao tác I/O, SQLite, parse CSV/Excel, nén/giải mã ảnh và tính toán Forecast phải là `async`/`await` (dùng `Task.Run` cho CPU-bound nặng).
   - Cập nhật UI từ luồng nền bắt buộc thông qua `DispatcherQueue.TryEnqueue`.
2. **CancellationToken xuyên suốt:**
   - Mọi phương thức `async` trong `Application`/`Infrastructure` bắt buộc nhận `CancellationToken ct = default`.
   - ViewModel tạo `CancellationTokenSource` riêng cho tác vụ tìm kiếm/lọc/import/forecast; hủy và `Dispose()` ngay khi người dùng đổi từ khóa, bấm Hủy hoặc rời trang (`OnNavigatedFrom`).
3. **Memory & File Handle Discipline:**
   - Mọi `Stream`, `SqliteConnection`, `SqliteCommand`, `SqliteDataReader`, `CancellationTokenSource`, `SemaphoreSlim` phải được giải phóng deterministic (`using` / `await using` / `IDisposable`).
   - Ảnh **Receipt Vault** được giải mã sang stream in-memory với `DecodePixelWidth` giới hạn; tuyệt đối không giữ `FileStream` mở dài hạn. Thumbnail dùng LRU cache cố định **`≤ 20 MB`** và xóa sạch khi khóa app (`App Lock`).
   - Hủy đăng ký event handler (`-=`) khi `Page`/`ViewModel` bị unload để tránh rò rỉ tham chiếu.

## Consequences
- **Tích cực:** Đạt KPI `0` UI freeze `> 16ms`, Working Set ổn định `< 180 MB` (idle) / `< 350 MB` (peak), không bao giờ lỗi khóa file khi người dùng backup/xóa ảnh hóa đơn.
- **Đánh đổi:** CodeViewModel và Service cần kỷ luật hơn trong quản lý `CancellationTokenSource` và vòng đời `IDisposable`.
