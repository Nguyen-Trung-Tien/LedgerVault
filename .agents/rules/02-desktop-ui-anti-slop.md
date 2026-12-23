# Rule 02 — Desktop UI & Anti-Slop Standards (Theme: Obsidian Vault)

1. **Theme Đã Chốt — Obsidian Vault:**
   - Warm Paper (Light: `#F7F5F0` / `#FFFEFA`) & Obsidian (Dark: `#0E0F12` / `#1A1C21`) + Brand Navy/Sapphire (`#1E3A5F` / `#3B82F6`) + Micro-accent Burnished Brass (`#9A6B2F` / `#D4A55A`).
   - Toàn bộ màu, viền, radius và font đi qua `ThemeResource` trong `ObsidianVaultTheme.xaml`; **cấm hard-code HEX** trong XAML trang/control.
2. **Cấm Glassmorphism/Neumorphism lên bảng dữ liệu:** `MicaBackdrop (Base)` chỉ dùng cho Shell L1; `Acrylic` chỉ dùng cho Command Palette `Ctrl+K` / Flyout tạm thời (kèm solid fallback khi OS tắt hiệu ứng). Bảng giao dịch & form dùng `Brush.Surface.L2` solid.
3. **Bố cục bất đối xứng:** Cấm chia 4 thẻ KPI bằng nhau đại trà. Áp dụng tỷ lệ bất đối xứng (`58:42`, `65:35`, `72:28`, `62:38`) theo [docs/06-page-by-page-blueprint.md](../../docs/06-page-by-page-blueprint.md).
4. **Typography & Tabular Nums:** Mọi con số tiền tệ, %, Runway, ngày dạng cột bắt buộc bật `Typography.NumeralAlignment="Tabular"` và `NumeralStyle="Lining"`. Đảm bảo dấu tiếng Việt sắc nét ở DPI `100%–200%`.
5. **Anti-Scroll & Virtualization:**
   - Cấm double vertical scroll và cấm tràn ngang ở `MinWidth = 1024px`.
   - Danh sách `> 50` dòng bắt buộc dùng `ListView`/`ItemsRepeater` ảo hóa (cấm `StackPanel` thường).
6. **5 Trạng thái UI bắt buộc:** Mọi màn hình phải có `Loading`, `Empty`, `Error` (kèm mã lỗi i18n + Retry nếu retryable), `Partial/Degraded`, và `Populated`.
7. **Radius Scale & Border `1px` đồng bộ:**
   - `Radius.None=0px`, `Radius.XS=4px` (badge/checkbox), `Radius.SM=6px` (button/input/menu), `Radius.MD=8px` (card L2/InfoBar), `Radius.LG=12px` (modal L3/`Ctrl+K`), `Radius.Pill=999px` (progress bar).
   - Mọi Card L2, Panel, Input, Table Header và Modal dùng **`BorderThickness="1"`** (`1px`), không trộn `1.5px`/`2px` cho viền khung; nút bấm không đổi `Padding`/`BorderThickness` khi hover/pressed/loading (chống giật layout).
   - **Chống vỡ viền WinUI 3 trên Chip/Tab:** Cấm dùng `CornerRadius` pill lớn (`>= 12px` hoặc `999px`) kèm viền `1px` màu tương phản cao trên `Button`/`ToggleButton` mặc định. Filter chip & tab dùng `Radius.XS` (`4px`) với `ControlTemplate` phẳng (`UseLayoutRounding="True"`, `BackgroundSizing="InnerBorderEdge"`); trạng thái Active ưu tiên nền `Brush.Badge.BrassBg` + chữ `SemiBold` + `BorderBrush="Transparent"` (không đổi `BorderThickness`).
8. **0 Emoji Policy:** Tuyệt đối không dùng emoji trong UI/thông báo; dùng 100% `Segoe Fluent Icons`.
9. **Keyboard-First, GPU Motion & Reduced Motion:**
   - Hỗ trợ đầy đủ phím tắt (`Ctrl+K`, `Ctrl+N`, `Ctrl+S`, `Ctrl+F`, `Ctrl+L`, `Ctrl+Shift+M`, `Ctrl+,`, `F5`, `Esc`) và `AutomationProperties.Name` cho nút icon.
   - **GPU Composition mặc định:** Ưu tiên `OpacityTransition` / `Vector3Transition` (`Scale`/`Translation`) kèm `MotionPreferences.IsReducedMotion` (tự về `0ms` khi tắt `UISettings.AnimationsEnabled`).
   - **Cấm gây layout pass khi animate:** Không dùng `DispatcherTimer` lặp ngắn (`50ms`) để gán `Width`/`Height`/`Margin`; dùng `ScaleTransform.ScaleX` hoặc Composition animation. Chỉ gắn `ThemeShadow` lên lớp nổi tĩnh (Dialog/Drawer/Toast), **cấm gắn lên thẻ trong `ScrollViewer`**.
10. **Dirty State Guard:** Cảnh báo khi rời trang/đóng app mà form còn thay đổi chưa lưu.
