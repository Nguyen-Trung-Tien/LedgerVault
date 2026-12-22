# Rule 00 — Architecture & Layer Boundaries

1. **Clean Architecture / MVVM bắt buộc:**
   - `LedgerVault.Domain`: Chứa Entities, Value Objects (`Money`, `Currency`, `JournalEntry`), Domain Rules & Interfaces thuần C#. **CẤM TUYỆT ĐỐI** import `Microsoft.UI.*`, `Windows.*`, `Microsoft.Data.Sqlite`, `SQLitePCL.*` hay thư viện I/O/UI.
   - `LedgerVault.Application`: Chứa Application Services, DTOs, Validators, `Result<T, AppError>` và `ERROR_CODES`. Chỉ phụ thuộc `Domain`.
   - `LedgerVault.Infrastructure`: Cài đặt SQLite WAL/SQLCipher, DPAPI/Credential Manager, SafePathValidator, CSV/Excel Import, Receipt Vault encryption/compression, Backup/Export, SettingsStore.
   - `LedgerVault.App.WinUI`: Views (XAML), ViewModels (`CommunityToolkit.Mvvm` Source Generators), ResourceDictionaries (`ObsidianVaultTheme.xaml`), DI Composition Root.
2. **Error Contract:** Tầng Core/Application **cấm trả chuỗi lỗi cứng** cho UI; luôn trả `Result<T>` kèm `AppError(Code, I18nKey, ...)`.
3. **Money Precision:** **Cấm tuyệt đối** `float`, `double`, hoặc cột SQLite `REAL`. Tiền tệ dùng `long` (đơn vị nhỏ nhất) / `INTEGER`; tỷ giá, lãi suất và số lượng tài sản dùng `decimal` / `TEXT` invariant culture.
4. **Docs First:** Mọi thay đổi schema, contract hoặc UI lớn phải cập nhật tương ứng trong `docs/`.
