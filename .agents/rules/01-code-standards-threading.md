# Rule 01 — Code Standards, Threading & Resource Lifecycle

1. **Compiler Strictness:** Mọi `.csproj` kế thừa `Directory.Build.props` với:
   - `Nullable = enable`
   - `ImplicitUsings = enable`
   - `TreatWarningsAsErrors = true`
   - `EnforceCodeStyleInBuild = true`
2. **Non-blocking Async (Cấm UI Freeze):**
   - **CẤM TUYỆT ĐỐI** `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` trong toàn bộ codebase.
   - Mọi tác vụ I/O, SQLite, CSV/Excel, nén/giải mã ảnh, tính Forecast/Snowball/Avalanche chạy bất đồng bộ ngoài UI Thread.
   - Cập nhật UI từ background thread phải đi qua `DispatcherQueue.TryEnqueue`.
3. **CancellationToken bắt buộc:** Mọi hàm `async` ở `Application`/`Infrastructure` nhận `CancellationToken ct = default` và truyền xuyên suốt xuống `SqliteCommand`/`Stream`.
4. **Deterministic Disposal:** Mọi `Stream`, `SqliteConnection`, `SqliteCommand`, `SqliteDataReader`, `CancellationTokenSource`, `SemaphoreSlim` phải dùng `using` / `await using` / `IDisposable`. Hủy đăng ký event handler khi rời trang (`OnNavigatedFrom`/`Unloaded`).
5. **Memory Budget:** Ảnh Receipt Vault giải mã với `DecodePixelWidth` giới hạn, LRU cache `≤ 20 MB`, xóa sạch khi khóa app (`App Lock`).
6. **Regex Safety:** Mọi Regex từ dữ liệu người dùng (Auto-Rule Engine) bắt buộc truyền `TimeSpan.FromMilliseconds(100)` chống ReDoS.
