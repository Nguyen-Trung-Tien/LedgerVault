# Rule 00 — Architecture & Layer Boundaries

1. **Clean Architecture / MVVM & Chiều phụ thuộc bắt buộc:**
   `App.WinUI` → `Application` → `Domain`  
   `Infrastructure` → `Application` → `Domain`  
   `App.WinUI` *(Composition Root DI)* → `Infrastructure` (chỉ để đăng ký DI, View/ViewModel cấm gọi Repository trực tiếp)
   - `LedgerVault.Domain`: Chứa Entities, Value Objects (`Money`, `Currency`, `JournalEntry`), Domain Rules & Interfaces thuần C#. **CẤM TUYỆT ĐỐI** import `Microsoft.UI.*`, `Windows.*`, `Microsoft.Data.Sqlite`, `SQLitePCL.*` hay thư viện I/O/UI.
   - `LedgerVault.Application`: Chứa Application Services, DTOs, Validators, `Result<T, AppError>` và `ERROR_CODES`. Chỉ phụ thuộc `Domain`.
   - `LedgerVault.Infrastructure`: Cài đặt SQLite WAL/SQLCipher, DPAPI/Credential Manager, `SafePathValidator`, CSV/Excel Import, Receipt Vault encryption/compression, Backup/Export, `SettingsStore`.
   - `LedgerVault.App.WinUI`: Views (XAML), ViewModels (`CommunityToolkit.Mvvm` Source Generators), ResourceDictionaries (`ObsidianVaultTheme.xaml`), DI Composition Root.
2. **Chart Library Native:** Sử dụng native WinUI 3 `Canvas` charts (`AllocationBarChart`, `CashflowBarChart`, `ForecastLineChart`, `SparklineChart`) đồng bộ `ThemeResource` Obsidian Vault. **Cấm tuyệt đối `WebView2`**.
3. **Error Contract:** Tầng Core/Application **cấm trả chuỗi lỗi cứng** cho UI; luôn trả `Result<T>` kèm `AppError(Code, I18nKey, ...)`.
4. **Money Precision:** **Cấm tuyệt đối** `float`, `double`, hoặc cột SQLite `REAL`. Tiền tệ dùng `long` (đơn vị nhỏ nhất) / `INTEGER`; tỷ giá, lãi suất và số lượng tài sản dùng `decimal` / `TEXT` invariant culture.
5. **Docs First:** Mọi thay đổi schema, contract hoặc UI lớn phải cập nhật tương ứng trong `docs/`.
6. **Quy chuẩn đặt tên file:** Đặt tên file theo Domain/Feature rõ ràng (ví dụ `VaultAndLockInterfaces.cs`, `LedgerAndSecurityInterfaces.cs`); **cấm** đặt tên file mã nguồn hoặc test theo số giai đoạn phát triển (`Phase*`, `Slice*`).
