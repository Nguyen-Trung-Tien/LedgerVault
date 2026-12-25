---
name: desktop-ui-feature
description: Build or update a WinUI 3 Page, Drawer, Dialog, or ViewModel following LedgerVault's Obsidian Vault theme, asymmetric layout, tabular-nums, 5 UI states, virtualization, and keyboard shortcuts.
---

# Skill: Desktop UI Feature (Obsidian Vault)

## Khi nào sử dụng
Khi tạo mới hoặc chỉnh sửa màn hình/component trong `LedgerVault.App.WinUI`.

## Quy trình bắt buộc
1. **Đọc spec trước khi code:** Kiểm tra `docs/05-design-system-ui-spec.md` và `docs/06-page-by-page-blueprint.md`.
2. **Theme & Anti-Slop:**
   - Dùng `ThemeResource` từ `ObsidianVaultTheme.xaml` (Warm Paper/Obsidian + Navy/Sapphire + Burnished Brass). Cấm hard-code mã HEX hoặc `Windows.UI.Color.FromArgb` trong C# code-behind (phải dùng `ThemeService.ResolveColor` / `ThemeService.ResolveBrush`).
   - Bảng giao dịch/form nằm trên `Brush.Surface.L2` solid (cấm Glassmorphism/Neumorphism).
   - Bố cục bất đối xứng (`58:42`, `65:35`, `72:28`, `62:38`); cấm chia 4 thẻ bằng nhau.
   - **0 Emoji** — dùng 100% `Segoe Fluent Icons`.
   - Cấm so sánh business logic trên chuỗi đã dịch (phải so sánh trên enum/code như `DueBucketCode`).
3. **Typography & Số liệu:**
   - Mọi số tiền, %, Runway, cột số bật `Typography.NumeralAlignment="Tabular"` và `NumeralStyle="Lining"`.
4. **Hiệu năng & Layout:**
   - Cấm double vertical scroll; cấm tràn ngang ở `1024px`.
   - Danh sách `> 50` dòng bắt buộc dùng `ListView`/`ItemsRepeater` ảo hóa.
   - Mọi hiệu ứng chuyển động tôn trọng `UISettings.AnimationsEnabled`.
5. **5 Trạng thái UI & Guard:**
   - Triển khai đủ `Loading`, `Empty`, `Error` (kèm mã lỗi i18n + nút Retry nếu retryable), `Partial`, `Populated`.
   - Triển khai **Dirty State Guard** nếu có form chỉnh sửa.
6. **Keyboard, Sync & A11y:**
   - Hỗ trợ `Ctrl+K`, `Ctrl+N`, `Ctrl+S`, `Ctrl+F`, `Ctrl+,`, `Ctrl+Shift+M`, `F5`, `Esc` và gắn `AutomationProperties.Name` cho nút icon.
   - Mọi ViewModel hiển thị số tiền bắt buộc subscribe `PrivacyMaskService.MaskChanged`, `LocalizationService.LanguageChanged`, `IVaultService.ActiveVaultChanged` và hủy trong `Dispose()`.
   - Mọi Page hiển thị dữ liệu tài chính bắt buộc implement `IPageShortcutTarget` (`OnRefreshShortcut`) để Quick Transaction (`Ctrl+N`) làm mới trang hiện tại.
   - Khi dùng `ToggleSwitch.Toggled` trong `DataTemplate`, bắt buộc kiểm tra `currentlyEnabled == newValue` và guard cờ loading/binding để tránh vòng lặp reload vô hạn.
   - Dọn `CancellationTokenSource` & event handler khi rời trang (`OnNavigatedFrom` / `Unloaded`).
7. **Zero-Flash Smooth Navigation & Collection Batching:**
   - **Cấm fade-in kiểu `ContentFrame.Opacity = 0.0` trước `Navigate()`:** Luôn dùng WinUI 3 native `EntranceNavigationTransitionInfo` (tôn trọng `MotionPreferences.IsReducedMotion` → `SuppressNavigationTransitionInfo`) để GPU compositor chuyển cảnh mượt không chớp khung rỗng.
   - **Bắt buộc `NavigationCacheMode.Enabled` + Cache Eviction bảo mật:** Mọi trang chính đặt `NavigationCacheMode = NavigationCacheMode.Enabled` (kết hợp `ContentFrame.CacheSize="14"`). Không gọi `ViewModel.Dispose()` trong `OnUnloaded`/`OnNavigatedFrom` của trang được cache, không tự hủy `Loaded`/`Unloaded`, chỉ đăng ký lại `LanguageChanged` trong `OnLoaded` và gỡ trong `OnUnloaded`. Khi khóa app hoặc đổi Vault, `MainWindow` bắt buộc gọi `ClearPageCache()` (`CacheSize = 0; CacheSize = 14`) để không rò rỉ UI state của Vault cũ.
   - **Bắt buộc Stale-While-Revalidate (`_hasLoadedOnce`):** ViewModel chỉ set `IsLoading = true` ở lần tải đầu tiên (`if (!_hasLoadedOnce) IsLoading = true;`), sau đó làm mới ngầm không nháy skeleton khi quay lại trang; reset `_hasLoadedOnce = false` khi `ActiveVaultChanged` bắn sự kiện.
   - **Bắt buộc `BatchObservableCollection<T>.ReplaceAll(...)`:** Cấm dùng `ObservableCollection<T>` với vòng lặp `.Clear()` + `foreach Add()` (gây `N+1` layout pass mỗi lần nạp danh sách); dùng `BatchObservableCollection<T>.ReplaceAll(...)` để phát duy nhất 1 sự kiện `Reset`.
8. **Thông báo 2 Lớp & Đa ngôn ngữ `NavigationView`:**
   - **Cấm dùng `<InfoBar>` mặc định của WinUI 3:** Thông báo kết quả thao tác tức thời (lưu, xóa, nhập sao kê, lỗi hành động) bắt buộc dùng `ToastNotificationService` (floating `ToastHostControl` góc dưới-phải, không đẩy layout); cảnh báo/ghi chú ngữ cảnh cố định trên trang hoặc dialog bắt buộc dùng `<shared:NoticeStrip>` chuẩn Obsidian Vault (`Info` / `Success` / `Warning` / `Error`).
   - **Cấm `NavigationView.IsSettingsVisible="True"`:** `NavigationView.SettingsItem` nội bộ tự ghi đè chữ `"Settings"` theo ngôn ngữ Windows khi template áp dụng lại hoặc đổi `PaneDisplayMode`. Luôn đặt `IsSettingsVisible="False"` và khai báo tường minh `NavigationViewItem` (`Tag="settings"`) trong `FooterMenuItems` để `LocalizationService` dịch chuẩn `vi` ↔ `en`.
   - **Cấu hình theo loại tài khoản ngay lúc tạo:** Dialog tạo ví/tài khoản phải tự mở rộng các trường đặc thù khi chọn `CreditCard`, `Loan` (hạn mức, APR, ngày sao kê/đến hạn, trả góp) hoặc `Savings` (lãi suất, kỳ hạn, ngày gửi, tái tục) và lưu hồ sơ liên kết ngay trong cùng luồng.
   - **Bộ Smart Inputs chuẩn:** Ưu tiên dùng `CurrencyInput` (viết tắt `k`/`tr`/`tỷ` + phép tính `+-*/`), `SmartNumberInput` (`decimal`-backed, không `NaN`, thay `NumberBox` thô), `SmartMonthInput` (chọn `yyyy-MM` kèm preset), và `SmartDateInput` (hiển thị theo ngôn ngữ `vi`/`en`, xuất ISO `yyyy-MM-dd`, thay `CalendarDatePicker` thô).
   - **Batch Builder chuẩn hóa:** Mọi dialog tạo hàng loạt phải có tìm kiếm/phân nhóm mẫu, badge phát hiện bản ghi đã tồn tại (chống tạo trùng rác), cho phép sửa trực tiếp thông số từng dòng (dùng `CurrencyInput`/`SmartNumberInput`), xử lý độc lập từng dòng (`partial success`) và hiển thị báo cáo tổng kết rõ số thành công/bỏ qua/lỗi.
