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
   - Dùng `ThemeResource` từ `ObsidianVaultTheme.xaml` (Warm Paper/Obsidian + Navy/Sapphire + Burnished Brass). Cấm hard-code mã HEX.
   - Bảng giao dịch/form nằm trên `Brush.Surface.L2` solid (cấm Glassmorphism/Neumorphism).
   - Bố cục bất đối xứng (`58:42`, `65:35`, `72:28`, `62:38`); cấm chia 4 thẻ bằng nhau.
   - **0 Emoji** — dùng 100% `Segoe Fluent Icons`.
3. **Typography & Số liệu:**
   - Mọi số tiền, %, Runway, cột số bật `Typography.NumeralAlignment="Tabular"` và `NumeralStyle="Lining"`.
4. **Hiệu năng & Layout:**
   - Cấm double vertical scroll; cấm tràn ngang ở `1024px`.
   - Danh sách `> 50` dòng bắt buộc dùng `ListView`/`ItemsRepeater` ảo hóa.
   - Mọi hiệu ứng chuyển động tôn trọng `UISettings.AnimationsEnabled`.
5. **5 Trạng thái UI & Guard:**
   - Triển khai đủ `Loading`, `Empty`, `Error` (kèm mã lỗi i18n + nút Retry nếu retryable), `Partial`, `Populated`.
   - Triển khai **Dirty State Guard** nếu có form chỉnh sửa.
6. **Keyboard & A11y:**
   - Hỗ trợ `Ctrl+K`, `Ctrl+N`, `Ctrl+S`, `Ctrl+F`, `Esc` và gắn `AutomationProperties.Name` cho nút icon.
   - Dọn `CancellationTokenSource` & event handler khi rời trang (`OnNavigatedFrom`).
