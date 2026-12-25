---
name: i18n-sync
description: Keep Vietnamese (vi) and English (en) resource strings and ERROR_CODES strictly synchronized across LedgerVault without hardcoded UI or error text.
---

# Skill: i18n Sync (`vi` ↔ `en`)

## Khi nào sử dụng
Khi thêm màn hình mới, nút bấm, nhãn, tooltip, hoặc mã lỗi `ERROR_CODES`.

## Quy trình bắt buộc
1. **Không chuỗi cứng:** Cấm hard-code text hiển thị trong XAML/ViewModel và cấm Core/Application trả chuỗi lỗi cứng.
2. **Ánh xạ 1-1 mã lỗi:** Mỗi `ERROR_CODE` trong `docs/04-ipc-api-contract-errors.md` phải có `I18nKey` tương ứng ở cả 2 file:
   - `Strings/vi/Resources.resw` *(mặc định)*
   - `Strings/en/Resources.resw`
3. **Kiểm tra thuật ngữ tài chính:** Giữ nhất quán thuật ngữ (Ví dụ: *Sổ cái kép / Double-Entry Ledger*, *Đối soát / Reconcile*, *Bút toán đảo / Reversal Entry*, *Dự phòng khẩn cấp / Emergency Runway*, *Tốc độ đốt tiền / Burn Rate*).
4. **Kiểm tra định dạng số & tiền tệ:**
   - `VND`: không số lẻ (`12.500.000 ₫`).
   - `USD`: 2 số lẻ (`$1,250.50`).
5. **Xác nhận 2 chiều:**
   - Chạy kiểm tra đồng bộ key `vi` ↔ `en` trong `scripts/verify.ps1` (không key thiếu, không key rỗng).
   - **Kiểm tra từ code C# → `.resw`:** Mọi key truyền vào `_loc.GetString("...")` / `_loc.Format("...")` bắt buộc phải tồn tại trong cả `Strings/vi/Resources.resw` và `Strings/en/Resources.resw` (cấm dựa vào tham số `fallback` vì sẽ làm sót bản dịch khi đổi ngôn ngữ).
   - **Quét chuỗi hard-code chưa đi qua `_loc`:** Kiểm tra định kỳ `ToolTipService.ToolTip`, `AutomationProperties.Name`, `<ComboBoxItem Content="...">`, `<TextBlock Text="...">` và chuỗi nội suy `$"..."` trong `ViewModels/*.cs`. Ngoài ra, **mọi báo cáo xuất file (PDF/Excel) và thông báo ActionRail từ Core/Infrastructure đều phải nhận chuỗi đã localize hoặc trả i18n key thay vì hardcode tiếng Việt/Anh**:
     ```powershell
     Get-ChildItem "src\LedgerVault.App.WinUI" -Recurse -Include *.xaml |
       Where-Object { $_.FullName -notmatch "\\bin\\|\\obj\\" } |
       Select-String -Pattern '(?:ToolTipService\.ToolTip|AutomationProperties\.Name|ComboBoxItem Content|TextBlock[^>]*Text)="(?!\{)[^"]+"'
     ```
