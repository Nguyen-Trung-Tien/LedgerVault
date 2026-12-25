---
name: winui-layout-scroll-audit
description: Audit and fix WinUI 3 scrolling, clipping, responsive split stacking, nested ListView/MaxHeight traps, embedded Frame double-headers, chip/ToggleButton border aliasing, and silent C#-to-RESW i18n gaps in LedgerVault.
---

# Skill: WinUI 3 Layout, Scroll & Border Audit

## Khi nào sử dụng
Khi người dùng báo giao diện bị cắt không cuộn được, cuộn chồng chéo (nested/double scroll), bảng bị đẩy mất `PaginationBar`, vỡ viền trên chip/button, hoặc sau khi thêm/sửa nhiều trang trong `LedgerVault.App.WinUI`.

## 8 lỗi thực tế bắt buộc kiểm tra

1. **`ListView` / `ItemsRepeater` đặt trong `StackPanel` (mất cuộn & mất ảo hóa):**
   - Triệu chứng: danh sách giãn vô hạn, đẩy `PaginationBar` ra ngoài màn hình, không có thanh cuộn.
   - Cách sửa: đổi `StackPanel` → `<Grid>` với `RowDefinitions="*, Auto"` (list ở `Row=0`, `PaginationBar` ở `Row=1`).

2. **`FillViewport="True"` + `AsymmetricSplitView(CompactMode="StackVertically")`:**
   - Triệu chứng: khi thu hẹp cửa sổ dưới `CollapseWidth`, panel thứ 2 bị cắt/đè do `Row="Auto"` nằm ngoài `ScrollViewer`.
   - Cách sửa: đảm bảo `AdaptivePageShell.AllowStackedFallbackScroll="True"` và `AsymmetricSplitView` tự đăng ký với `AdaptivePageShell` khi `Loaded`; đặt `MinHeight="180"` cho các `ScrollViewer` danh sách con.

3. **Nested scroll (`MaxHeight` trên `ListView` nằm trong trang đã cuộn ngoài):**
   - Triệu chứng: con lăn chuột bị kẹt giữa scroll bảng con và scroll trang ngoài.
   - Cách sửa: bỏ `MaxHeight`, tắt scrollbar nội bộ (`ScrollViewer.VerticalScrollBarVisibility="Disabled"`) và dùng `PaginationBar.Slice(...)` (mặc định 10–20 dòng/trang).

4. **Trang con nhúng trong `Frame` (`SettingsPage.LogsFrame` / `AboutFrame`):**
   - Triệu chứng: trang con không có `ScrollViewer` (bị cắt cứng khi `FillViewport="True"`) hoặc lộ 2 lớp `PageHeader`/padding chồng nhau.
   - Cách sửa: trang nội dung tĩnh (`AboutPage`) phải có root `ScrollViewer`; trang có toolbar (`LogsDiagnosticsPage`) dùng `SetEmbeddedMode(true)` (`CompactPadding=true`, `ShowHeader=false` nhưng vẫn giữ `HeaderActions` qua `PageHeader.ShowTitleBlock`).

5. **Inspector / panel phụ inline thiếu `ScrollViewer`:**
   - Triệu chứng: chế độ `OverlayDrawer` (hẹp) cuộn được nhưng chế độ inline (rộng) bị cắt khi bút toán nhiều dòng.
   - Cách sửa: bọc nội dung `SecondaryContent` trong `<ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled">`.

6. **Vỡ viền / răng cưa `1px` trên WinUI 3 `Button` / `ToggleButton` bo tròn lớn:**
   - Triệu chứng: viền màu tương phản cao (như `Brush.Accent.Signature`) trên `CornerRadius >= 12px` hoặc `999px` bị mờ, lệch sáng/tối ở 2 đầu bo.
   - Cách sửa: dùng `ControlTemplate` phẳng (`UseLayoutRounding="True"`, `BackgroundSizing="InnerBorderEdge"`), `CornerRadius="{StaticResource Radius.XS}"` (`4px`), giữ `BorderThickness="1"` cố định; trạng thái Active dùng `BorderBrush="Transparent"` + nền `Brush.Badge.BrassBg` + chữ `SemiBold`.

7. **Bảng dữ liệu thiếu thanh tiêu đề cột cố định (sticky header):**
   - Cách sửa: đặt `<Grid>` header ngay trên `ListView`/`ScrollViewer` với cùng `ColumnDefinitions`, `BorderThickness="0,0,0,1"`, nền `Brush.Surface.L1`, text `MicroLabelTextStyle`, mọi cột số dùng `TabularValueTextStyle`.

8. **Lệch khóa `i18n` âm thầm (Code C# → `.resw`):**
   - Triệu chứng: `dotnet build` xanh và `vi == en` nhưng đổi ngôn ngữ vẫn hiện chuỗi fallback tiếng Việt vì khóa chưa tồn tại trong `Strings/{vi|en}/Resources.resw`.
   - Cách sửa: luôn thêm khóa vào cả `vi/Resources.resw` lẫn `en/Resources.resw` và chạy script quét bên dưới.

9. **Hiển thị mã lỗi kỹ thuật thô lên tiêu đề thông báo (`IO_FILE_NOT_FOUND`, `INTERNAL_UNEXPECTED`):**
   - Triệu chứng: `InfoBar Title="{x:Bind ViewModel.ErrorCode}"` hoặc `_toast.ShowError(ErrorCode, msg)` in mã kỹ thuật `UPPER_SNAKE_CASE` ra màn hình.
   - Cách sửa: bỏ `Title` mã lỗi trên `InfoBar` và dùng `_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi")` cho tiêu đề `Toast`. Chỉ giữ mã kỹ thuật ở dòng phụ nhỏ màu xám trong `ErrorState.xaml` kèm nút *Copy details*.

10. **Giật layout khi bật/tắt `Switch` / `ToggleButton` / `FilterChip`:**
    - Triệu chứng: thanh công cụ hoặc các nút kế bên bị nhảy ngang mỗi lần bấm chuyển trạng thái.
    - Cách sửa:
      - `ToggleSwitch` trong toolbar dùng chung 1 nhãn cho cả `OnContent` và `OffContent` (cấm đổi giữa `"Active only"` / `"Show archived"`).
      - `ToggleButton` và `FilterChip` giữ cố định `FontWeight="Medium"` ở mọi `VisualState` (cấm đổi `Normal` ↔ `SemiBold` khi checked/active).

11. **Ô nhập tiền dùng `NumberBox` (`double`) thay vì `ui:CurrencyInput` (`long`):**
    - Triệu chứng: không có phân tách hàng nghìn trực tiếp khi gõ (`10000000`), khó đọc và vi phạm lệnh đỏ cấm `double` cho tiền tệ.
    - Cách sửa: mọi ô nhập tiền bắt buộc dùng `ui:CurrencyInput` + backing field `long` (`*Minor`); chỉ dùng `NumberBox` cho số nguyên nhỏ/%, ngày 1–28, số tháng, chỉ số cột, phút tự khóa.

12. **Crash `OverflowException` khi đọc `NumberBox.Value` bị xóa trống (`double.NaN`):**
    - Triệu chứng: người dùng xóa trắng ô `NumberBox` (APR, số lượng, số tháng) rồi bấm Lưu gây crash khi ép kiểu `(decimal)box.Value` hoặc `(int)Math.Round(box.Value)`.
    - Cách sửa: luôn kiểm tra `double.IsNaN(box.Value) || double.IsInfinity(box.Value)` trước khi ép kiểu và hiển thị lỗi validation gọn.

13. **Biểu đồ Native Canvas không đổi màu khi chuyển Light ↔ Dark tại runtime:**
    - Cách sửa: mọi control trong `Controls/Charts/` phải đăng ký `ActualThemeChanged` và gọi vẽ lại (`Redraw()`) ngay khi theme thay đổi.

14. **Trang cached quên reload khi đổi Vault (`ActiveVaultChanged`):**
    - Cách sửa: mọi ViewModel gắn với trang được cache theo Navigation phải đăng ký `_vaultService.ActiveVaultChanged` (và hủy đăng ký trong `Dispose`) để xóa dữ liệu/trạng thái của Vault cũ.

## Lệnh PowerShell rà soát nhanh (chạy từ repo root)

```powershell
# 1. Tìm MaxHeight / large CornerRadius / non-1px BorderThickness còn sót
Get-ChildItem "src\LedgerVault.App.WinUI" -Recurse -Include *.xaml,*.cs |
  Where-Object { $_.FullName -notmatch "\\bin\\|\\obj\\" } |
  Select-String -Pattern 'MaxHeight=|CornerRadius.*(1[0-9]|2[0-9]|999)|BorderThickness="(?:0\.5|1\.5|2)"'

# 2. Kiểm tra parity i18n cả vi ↔ en LẪN code C# → Resources.resw
$vi = [regex]::Matches((Get-Content "Strings\vi\Resources.resw" -Raw), 'name="([^"]+)"') | % { $_.Groups[1].Value } | Sort-Object -Unique
$en = [regex]::Matches((Get-Content "Strings\en\Resources.resw" -Raw), 'name="([^"]+)"') | % { $_.Groups[1].Value } | Sort-Object -Unique
$code = Get-ChildItem "src\LedgerVault.App.WinUI" -Recurse -Include *.cs | Where-Object { $_.FullName -notmatch "\\bin\\|\\obj\\" } | % {
  [regex]::Matches((Get-Content $_.FullName -Raw), '_loc\.(?:GetString|Format)\("([^"]+)"') | % { $_.Groups[1].Value }
} | Sort-Object -Unique
"vi=$($vi.Count) en=$($en.Count) missingFromResw=$(($code | ? { $_ -notin $vi -or $_ -notin $en }).Count)"
$code | ? { $_ -notin $vi -or $_ -notin $en }

# 3. Tìm mã lỗi thô trên Title/Toast và NumberBox nhập tiền tiềm ẩn
Get-ChildItem "src\LedgerVault.App.WinUI" -Recurse -Include *.xaml,*.cs |
  Where-Object { $_.FullName -notmatch "\\bin\\|\\obj\\" } |
  Select-String -Pattern 'Title="\{x:Bind ViewModel\.ErrorCode|ShowError\(.*ErrorCode|NumberBox.*(Amount|Payment|Buffer|Price|Budget|Salary|Balance)'
```
