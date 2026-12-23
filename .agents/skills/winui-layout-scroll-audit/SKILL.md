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
```
