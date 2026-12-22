# Checklist — Pre-Release & Phase Gate Audit

- [ ] `scripts/verify.ps1` xanh 100% (`0` warnings, `0` CVE `NU1902–NU1904`).
- [ ] `ledger.db` & `ledger.db-wal` mã hóa AES-256 (không plaintext header).
- [ ] Round-trip khôi phục **Recovery Key** & file `.lvbackup` mật khẩu riêng trên profile sạch thành công.
- [ ] Không có `WebView2` trong biểu đồ (100% `LiveCharts2`/`SkiaSharp`).
- [ ] Không rò rỉ Working Set/handle sau 100 lượt mở ảnh Receipt Vault.
- [ ] Màn hình `Logs & Diagnostics`, `About & Updates`, `Error / Permission Fallback` hoạt động đủ 5 trạng thái.
