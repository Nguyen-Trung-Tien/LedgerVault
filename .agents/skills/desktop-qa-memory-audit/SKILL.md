---
name: desktop-qa-memory-audit
description: Run a structured Desktop QA, Memory/Handle leak, Multi-DPI, Window bounds, Security, and Performance audit before finishing a phase or shipping an MSIX release.
---

# Skill: Desktop QA & Memory Audit

## Khi nào sử dụng
Trước khi chốt mỗi Phase (đặc biệt Phase 2, Phase 3, Phase 5) hoặc trước khi phát hành gói MSIX.

## Checklist kiểm định bắt buộc
1. **Verify Gate & Security:**
   - `pwsh scripts/verify.ps1` xanh 100% (`0` warning, `0` lỗ hổng `NU1902–NU1904`).
   - Xác minh file `ledger.db` và `ledger.db-wal` không có plaintext `"SQLite format 3"`.
   - Kiểm tra không có key/PIN/PII trong thư mục `logs/` và `config/settings.json`.
2. **Memory & Handle Leak Audit:**
   - Mở/đóng liên tiếp 100 ảnh hóa đơn trong Receipt Vault; Working Set sau GC phải quay về `< 200 MB` và không tăng tuyến tính.
   - Đảm bảo không còn file handle giữ mở sau khi rời trang hoặc khóa app (`App Lock`).
3. **UI Performance & Virtualization:**
   - Benchmark cuộn 50.000 dòng giao dịch: `60 fps`, query Dashboard `< 120ms`, `0` UI freeze `> 16ms`.
   - Import CSV 10.000 dòng `< 3s`, hủy giữa chừng an toàn.
4. **Multi-DPI & Window Safety:**
   - Kiểm tra dấu tiếng Việt sắc nét ở DPI `100%`, `125%`, `150%`, `175%`, `200%`.
   - Kiểm tra không double scroll và không tràn ngang ở `MinWidth = 1024px`.
   - Test lưu tọa độ cửa sổ ngoài màn hình → khởi động lại → tự động clamp về `DisplayArea.Primary`.
5. **Single-Instance & Lock Screen:**
   - Mở app lần 2 focus cửa sổ cũ, không sinh tiến trình thứ 2.
   - Test nhập sai PIN 5 lần (backoff đúng, không crash).
   - Test `UISettings.AnimationsEnabled = false` và tắt transparency (solid fallback chuẩn Obsidian Vault).
