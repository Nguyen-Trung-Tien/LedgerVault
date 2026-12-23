# LedgerVault — Design System & Desktop UI Specification

> **Theme Đã Chốt (Bước 0.5):** **Phương án B — `Obsidian Vault`**  
> **Backbone:** `Editorial Elevated Surfaces (Mica Base Chrome + Warm Paper Light / Obsidian Dark)`  
> **Accent:** `Private Wealth Ledger (Deep Navy / Sapphire + Burnished Brass micro-accent)`

---

## 1. Bảng Design Tokens chính thức (WCAG AA ≥ 4.5:1)

Mọi màu sắc bắt buộc truy xuất qua `ThemeResource` / `ResourceDictionary` (`ObsidianVaultTheme.xaml`) — **cấm hard-code mã HEX trong XAML page/control**.

| Token Key | Light Mode ("Warm Paper") | Dark Mode ("Obsidian") | Window Inactive (Light / Dark) | Mục đích |
| :--- | :--- | :--- | :--- | :--- |
| `Brush.Canvas` | `#F7F5F0` | `#0E0F12` | `#F2F0EC` / `#16171B` | Nền vùng nội dung chính (L0) |
| `Brush.Surface.L1` | `#EFECE6` | `#141519` | `#EDEBE6` / `#191B20` | TitleBar & Navigation Pane (Mica Base tint) |
| `Brush.Surface.L2` | `#FFFEFA` | `#1A1C21` | `#FAF9F5` / `#1A1C21` | Card, DataGrid, Chart container (Solid!) |
| `Brush.Surface.L3` | `#FFFFFF` | `#23262E` | `#FFFFFF` / `#23262E` | Dialog, Flyout, `Ctrl+K` Command Palette |
| `Brush.Border.Hairline` | `#DFD9CE` | `#2D313B` | `#E3DDD3` / `#282B33` | Viền mảnh `1px` phân tách card/hàng |
| `Brush.Border.Strong` | `#C7BFAE` | `#3F4554` | `#D1CABC` / `#343945` | Focus ring, Ledger double-line total rule |
| `Brush.Text.Primary` | `#1C1917` | `#EDEAE4` | `#44403C` / `#C7C3BA` | Chữ chính, tiêu đề, số tiền |
| `Brush.Text.Secondary` | `#57534E` | `#A39E93` | `#78716C` / `#858076` | Nhãn phụ, ngày giờ, ghi chú |
| `Brush.Accent.Brand` | `#1E3A5F` | `#3B82F6` | `#78716C` / `#64748B` | Primary CTA, active nav indicator |
| `Brush.Accent.Signature` | `#9A6B2F` | `#D4A55A` | `#8B7E6A` / `#8C7F66` | **Burnished Brass**: Reconcile Lock, Vault badge, Net Worth milestone *(không dùng cho chữ nhỏ trên nền sáng quá nhạt)* |
| `Brush.Status.Income` | `#166534` | `#4ADE80` | Giảm bão hòa 25% | Thu nhập, dòng tiền dương, lãi |
| `Brush.Status.Expense` | `#9F1239` | `#FB7185` | Giảm bão hòa 25% | Chi tiêu, dòng tiền âm, cảnh báo nợ |
| `Brush.Status.Warning` | `#9A5B13` | `#EAB308` | Giảm bão hòa 25% | Burn rate cao, hóa đơn sắp hạn |
| `Brush.Status.Transfer` | `#1E40AF` | `#7DD3FC` | Giảm bão hòa 25% | Chuyển khoản nội bộ, thông tin |

---

## 2. Quy tắc Chất liệu, Elevation & Anti-Slop

1. **Cấm bọc Glassmorphism/Neumorphism lên bảng giao dịch lớn:** Toàn bộ `ListView`/`DataGrid`, form nhập liệu và `Receipt Vault Viewer` bắt buộc nằm trên **`Brush.Surface.L2` solid**.
2. **Mica & Acrylic:**
   - Shell (TitleBar + Sidebar L1) dùng `MicaBackdrop (Base)`.
   - Command Palette (`Ctrl+K`) và Flyout tạm thời dùng `DesktopAcrylic` (`TintOpacity = 0.88`).
   - **Solid Fallback bắt buộc:** Tự động chuyển sang màu solid `Brush.Surface.L1` khi `UISettings.AdvancedEffectsEnabled == false`, bật Energy Saver hoặc chạy qua Remote Desktop.
3. **Ledger Double-Line Rule:** Các dòng tổng cộng kế toán dùng viền kép mảnh (`1px` trên, `1px + 2px gap + 1px` dưới bằng `Brush.Border.Strong`) để giữ dấu ấn sổ cái tài chính cao cấp.
4. **Cấm chia 4 thẻ KPI bằng nhau đại trà:** Mọi màn hình chính áp dụng bố cục **bất đối xứng** (`58:42`, `65:35`, `72:28` hoặc `60:40`) có điểm neo thị giác rõ ràng.
5. **Elevation:** Tối đa 2 cấp — L2 dùng `1px` border + subtle top inner highlight (`#FFFFFF` 4% ở Dark Mode); L3 (Dialog/Palette) dùng `ThemeShadow` (`Z = 40px`).
6. **0 Emoji Policy:** **Tuyệt đối không dùng emoji** trong UI, tiêu đề, menu, empty state hay thông báo. Dùng **100% Fluent System Icons** (`FontIcon` với glyph `Segoe Fluent Icons`).

---

## 3. Typography & Multi-DPI (`100%–200%`)

- **UI & Dấu tiếng Việt:** `Segoe UI Variable Text` (native WinUI 3, hint sắc nét trên màn hình DPI `100%–200%`).
- **Tiêu đề Hero / Net Worth Display (tùy chọn bundle local):** `Be Vietnam Pro` (fallback `Segoe UI Variable Display`).
- **Bắt buộc `tabular-nums`:** Mọi số tiền, phần trăm, số tháng Runway, lãi suất và ngày tháng dạng cột **phải đặt `Typography.NumeralAlignment="Tabular"` và `NumeralStyle="Lining"`**.
- **Scale chuẩn:**
  - `Hero Metric`: `30px / 36px SemiBold` (tracking `-0.02em`)
  - `Page Title`: `20px / 28px SemiBold`
  - `Section Title`: `14px / 20px SemiBold`
  - `Ledger Total Row`: `14px / 20px SemiBold`
  - `Body / Table Cell`: `13px / 20px Regular`
  - `Micro / Label`: `11px / 16px Medium`

---

## 4. Animation & Reduced Motion

- Easing mặc định: `CubicEase (0.22, 1, 0.36, 1)`.
- Thời lượng chuẩn:
  - Tab indicator slide: `160ms`
  - Drawer / Inspector panel: `220ms`
  - Vault switch / Unlock fade-scale: `240ms`
  - State swap / Toast: `120ms`
- **Tôn trọng OS setting:** Kiểm tra `UISettings.AnimationsEnabled`. Khi người dùng tắt hiệu ứng chuyển động trên Windows, toàn bộ thời lượng ép về `0ms`.

---

## 5. Cửa sổ, Scroll, Virtualization & Single-Instance

1. **Custom TitleBar chuẩn Windows 11:** `ExtendsContentIntoTitleBar = true`, chiều cao `40px`, hiển thị tên app, bộ chọn **Vault hiện tại** (có badge màu Brass), nút **Privacy Mask** (ẩn/hiện toàn bộ số tiền nhanh), và ô kích hoạt `Ctrl+K`. Chừa đúng vùng kéo (`DragRectangles`) và 3 nút caption hệ thống.
2. **Kích thước tối thiểu & An toàn màn hình phụ:**
   - `MinWidth = 1024px`, `MinHeight = 680px`.
   - Khôi phục tọa độ `(x, y, width, height)` từ `settings.json` qua `DisplayArea.GetFromRect`. Nếu màn hình phụ đã bị tháo khiến cửa sổ nằm ngoài vùng hiển thị, tự động căn giữa về `DisplayArea.Primary` với kích thước hợp lệ.
3. **Cấm Double Vertical Scroll & Tràn ngang:** Mỗi trang chỉ có **1 vùng cuộn dọc chính** (không lồng `ScrollViewer` ngoài `ListView` ảo hóa). Cấm thanh cuộn ngang ngoài ý muốn ở độ rộng `1024px`.
4. **UI Virtualization bắt buộc:** Mọi danh sách **`> 50` dòng** (Transactions, Import Preview, Asset Valuations, Audit Logs) bắt buộc dùng `ItemsRepeater`/`ListView` với `ItemsStackPanel` ảo hóa — **cấm dùng `StackPanel` thường**.
5. **Single-Instance Lock:** Sử dụng `AppInstance.FindOrRegisterForKey("LedgerVault.Main")` của Windows App SDK; khi người dùng mở lại app, chuyển hướng kích hoạt (`RedirectActivationToAsync`) và đưa cửa sổ hiện tại lên trước.

---

## 6. Bảng phím tắt toàn cục (Keyboard-First)

| Phím tắt | Hành động | Phạm vi |
| :--- | :--- | :--- |
| `Ctrl+K` | Mở **Command Palette** (tìm nhanh ví, danh mục, giao dịch, điều hướng) | Toàn cục |
| `Ctrl+N` | Tạo nhanh giao dịch mới (New Transaction) | Toàn cục |
| `Ctrl+S` | Lưu form đang mở / Ghi sổ giao dịch | Form / Dialog / Drawer |
| `Ctrl+F` | Đưa con trỏ vào ô tìm kiếm của trang hiện tại | Danh sách / Sổ cái |
| `Ctrl+L` | Khóa ứng dụng ngay lập tức (App Lock) | Toàn cục |
| `Ctrl+Shift+M` | Bật/tắt **Privacy Mask** (che mờ mọi con số `••••••`) | Toàn cục |
| `Ctrl+,` | Mở màn hình Settings & Backup | Toàn cục |
| `F5` | Làm mới dữ liệu & chạy lại tính toán trang hiện tại | Toàn cục |
| `Esc` | Đóng Dialog / Drawer / Command Palette / Hủy chỉnh sửa | Toàn cục |

---

## 7. Thư viện Biểu đồ Native (Chốt cứng — CẤM WebView2)

- **Thư viện bắt buộc:** **Native WinUI 3 `Canvas` Charts** (`AllocationBarChart`, `CashflowBarChart`, `ForecastLineChart`, `SparklineChart`) không phụ thuộc trình duyệt ngoài.
- **Lý do & Phạm vi:** Render native trực tiếp trong WinUI 3 visual tree, đồng bộ hoàn toàn bảng màu `Obsidian Vault` (`Brush.Accent.Brand`, `Brush.Accent.Signature`, `Brush.Status.*`), mượt `60fps` trên các biểu đồ Net Worth Sparkline, Cashflow Trend, Burn Rate, What-If Forecast và Asset Mix.
- **CẤM TUYỆT ĐỐI `WebView2`:** Không nhúng trình duyệt web/HTML/JS chart library vào ứng dụng nhằm tránh phình RAM (`+100–250 MB`), chậm Cold Start và lệch chất liệu Windows 11.

---

## 8. Radius Scale, Border `1px`, Trạng thái Nút & Bộ Modal

### 8.1 Radius Scale đồng bộ (Cấm bo góc tùy hứng)
| Token | Giá trị | Áp dụng cho |
| :--- | :--- | :--- |
| `Radius.None` | `0px` | Thanh chia bảng, Ledger Double-Line Rule |
| `Radius.XS` | `4px` | Badge/Tag nhỏ, ô checkbox, tooltip nội tuyến |
| `Radius.SM` | `6px` | Button, TextBox, ComboBox, Menu item |
| `Radius.MD` | `8px` | Card container L2, InfoBar, Filter chip bar |
| `Radius.LG` | `12px` | Modal Dialog L3, Command Palette (`Ctrl+K`) |
| `Radius.Pill` | `999px` | Thanh tiến độ (ProgressBar), chỉ báo trạng thái nhỏ |

### 8.2 Border `1px` thống nhất
- Mọi Card L2, Panel, Table Header, Input và Modal dùng **`BorderThickness="1"`** (`1px` — không trộn lẫn `1.5px`/`2px` cho viền khung).
- Viền bình thường: `Brush.Border.Hairline`; viền hover/active/focus: `Brush.Border.Strong` hoặc `Brush.Accent.Brand` (focus ring ngoài dùng `FocusVisualPrimaryBrush`, không đổi độ dày border nội tại).

### 8.3 Trạng thái nút chống giật layout (Anti-Layout-Shift)
| Trạng thái | Quy tắc hiển thị |
| :--- | :--- |
| **Default** | `BorderThickness="1"`, kích thước (`MinHeight="32"`, padding) cố định |
| **Hover** | Đổi sắc nền/viền tinh tế (`120ms`), **không đổi `Padding`/`BorderThickness`/`FontWeight`** |
| **Pressed** | Giảm nhẹ độ sáng nền, scale tối đa `0.985` bằng `RenderTransform` (không ảnh hưởng layout pass) |
| **Focused** | Hiện focus ring bằng `FocusVisual` chuẩn WCAG AA (không đẩy phần tử kế cận) |
| **Disabled** | `Opacity="0.45"`, giữ nguyên vị trí & kích thước |
| **Loading** | Giữ nguyên `Width`/`Height` ban đầu của nút, thay icon/text bằng `ProgressRing` (`14×14px`) nội tuyến và chặn double-click |

### 8.4 Bộ Modal chuẩn (`ContentDialog` — L3, 0 Emoji)
| Loại Modal | Icon Fluent (`FontIcon`) | Màu điểm nhấn | Nút mặc định / Hủy |
| :--- | :--- | :--- | :--- |
| **Confirm (Thường)** | `Info` / `CheckMark` | `Brush.Accent.Brand` | `Enter` = Xác nhận / `Esc` = Hủy |
| **Confirm (Nguy hiểm — Xóa Vault / Reversal / Hủy thay đổi)** | `Warning` / `Delete` | `Brush.Status.Expense` | **`Esc` = Hủy (mặc định focus an toàn)**; nút chính màu đỏ yêu cầu chủ động click |
| **Alert / Error** | `ErrorBadge` | `Brush.Status.Warning` / `Expense` | Hiển thị `I18nKey` + mã lỗi + nút `Sao chép chi tiết` / `Thử lại` (nếu retryable) |
| **Success** | `CompletedSolid` | `Brush.Status.Income` | Tự focus nút `Đóng` (`Enter`/`Esc`) |

- Ưu tiên dùng `InfoBar` hoặc Toast nội bộ không chặn thao tác cho các thông báo lưu thành công ngắn; chỉ dùng Modal **Success** cho cột mốc quan trọng (Tạo Vault kèm Recovery Key, Khôi phục Backup thành công).

