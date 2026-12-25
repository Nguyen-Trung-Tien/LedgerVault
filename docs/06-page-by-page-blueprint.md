# LedgerVault — Page-by-Page Blueprint

> **Ngưỡng responsive 3 cấp của cửa sổ Desktop:**
> - **Compact:** `1024px – 1199px` (Navigation Pane thu gọn dạng icon rail `48px`, Drawer mở dạng Overlay).
> - **Medium:** `1200px – 1439px` (Navigation Pane mở rộng `220px`, Detail Inspector dạng slide-over hoặc side panel hẹp).
> - **Expanded:** `≥ 1440px` (Navigation Pane `240px`, Master + Detail hiển thị song song cố định).

> **5 Trạng thái UI bắt buộc cho MỌI màn hình:**
> 1. `Loading` (Skeleton/Shimmer nhẹ hoặc ProgressRing không khóa cả cửa sổ)
> 2. `Empty` (Fluent Icon + thông điệp rõ + CTA chính, không emoji)
> 3. `Error` (InfoBar kèm mã lỗi i18n + nút "Thử lại" khi `IsRetryable=true`)
> 4. `Partial / Degraded` (Ví dụ: thiếu lịch sử `< 3 tháng` cho Runway, hoặc một số dòng CSV lỗi parse)
> 5. `Populated` (Dữ liệu thật với `tabular-nums`, Virtualization cho list > 50 dòng)

> **Dirty State Guard:** Mọi màn hình/drawer có form chỉnh sửa (`Accounts`, `Transaction Editor`, `Budgets`, `Auto-Rules`, `Settings`) khi có thay đổi chưa lưu phải cảnh báo **Lưu / Bỏ thay đổi / Tiếp tục sửa** nếu người dùng chuyển trang hoặc đóng cửa sổ.

---

## 1. Lock Screen (`AppLockPage`)
- **Bố cục:** Căn giữa trên nền `Brush.Canvas` Obsidian/Warm Paper với biểu tượng khiên `Vault` màu Brass, tên Vault đang chọn, ô nhập PIN 6 số (chấm tròn + hỗ trợ bàn phím số), nút **Mở bằng Windows Hello**, và nút đổi Vault.
- **Trạng thái đặc thù:** Khi nhập sai 5 lần hiển thị bộ đếm thời gian chờ (`CRYPTO_LOCKED_OUT`), vô hiệu hóa ô PIN cho tới khi hết backoff. Không hiển thị bất kỳ số liệu tài chính nào trước khi mở khóa.

## 2. Financial Health Dashboard (`DashboardPage`)
- **Lưới bất đối xứng:**
  - *Dải trên (Banner):* `58%` Net Worth Hero + đường sparkline 12 tháng | `42%` Emergency Runway (số tháng), Savings Rate, DTI dạng thanh tiến độ tối giản.
  - *Dải dưới:* `65%` Biểu đồ *Cashflow & What-If Preview* (Thu/Chi/Ròng theo tháng) | `35%` **Action Rail** cố định: Hóa đơn/đăng ký sắp đến hạn, Phong bì vượt Burn Rate, Giao dịch chưa đối soát.
- **Responsive:**
  - `Expanded`: giữ nguyên lưới 2 tầng bất đối xứng.
  - `Medium`: thu gọn khoảng cách padding, Action Rail giữ `320px`.
  - `Compact`: dải trên xếp dọc nhẹ, giữ `1` vùng cuộn dọc chính duy nhất.
- **5 States:** Đầy đủ (`Partial` cảnh báo khi dữ liệu `< 3 tháng` chưa đủ tính Runway chính xác).

## 3. Transactions & Double-Entry Ledger (`TransactionsPage`)
- **Lưới bất đối xứng `72:28`:**
  - *Master (72%):* Thanh lọc (Ngày, Ví, Danh mục, Trạng thái, Tìm kiếm `Ctrl+F`) + **DataGrid ảo hóa** nhóm theo ngày, cột số tiền căn phải `tabular-nums`, badge icon Brass cho giao dịch `RECONCILED`. Dòng tổng cộng dùng **Ledger Double-Line Rule**.
  - *Detail Inspector (28%):* Bút toán kép Nợ/Có chi tiết, tách giao dịch (Split), đính kèm **Receipt Vault**, nút **Đối soát** / **Tạo bút toán đảo**, lịch sử `audit_logs` mini.
- **Responsive:** `Compact` chuyển Inspector sang Overlay Drawer khi chọn dòng (`Esc` để đóng).
- **Dirty State Guard:** Bắt buộc khi đang sửa dòng giao dịch chưa bấm `Ctrl+S`.

## 4. Accounts & Wallets (`AccountsPage`)
- **Lưới bất đối xứng `40:60`:** Trái là cây tài khoản phân nhóm (`ASSET` / `LIABILITY` / `EQUITY` / `INCOME` / `EXPENSE`) kèm tổng từng nhóm; phải là chi tiết ví đang chọn, biểu đồ số dư 6 tháng, thông số lãi suất/hạn mức và hành động `Archive` / `Reconcile`.
- **Edge Case:** Không cho xóa ví đã có giao dịch (`LEDGER_ACCOUNT_HAS_ENTRIES`), hướng dẫn dùng `Archive`.

## 5. Envelope Budgets & Burn Rate (`BudgetsPage`)
- **Lưới bất đối xứng `62:38`:** Trái là danh sách phong bì theo tháng (chuyển tháng `← / →`, cột Đã phân bổ / Rollover / Đã chi / Còn lại / Thanh tiến độ pace hôm nay); phải là biểu đồ **Burn Rate** dự phóng cuối tháng và nhóm "Chưa phân bổ ngân sách".
- **Dirty State Guard:** Cảnh báo khi sửa hạn mức nhiều phong bì chưa bấm Lưu.

## 6. Cashflow Forecast & What-If Simulator (`ForecastPage`)
- **Lưới bất đối xứng `35:65`:** Trái là cấu hình kịch bản (`3/6/12 tháng`, ngưỡng an toàn `safety_buffer`, danh sách sự kiện **What-If** bật/tắt bằng toggle); phải là biểu đồ đường số dư tích lũy kèm vùng tô đỏ cảnh báo tháng âm tiền và bảng chi tiết dòng tiền từng tháng.
- **5 States:** `Empty` hướng dẫn tạo thu nhập/hóa đơn định kỳ đầu tiên để dự báo có ý nghĩa.

## 7. Debts, Installments & Credit Cards (`DebtsPage`)
- **Lưới bất đối xứng `55:45`:** Trái là danh sách thẻ tín dụng (ngày chốt, hạn thanh toán, hạn mức còn lại), khoản trả góp & vay/cho vay; phải là bảng so sánh trực quan **Snowball vs Avalanche** (tổng lãi tiết kiệm, tháng tất toán dự kiến, nút nhập số tiền trả thêm hàng tháng).

## 8. Recurring & Subscription Radar (`RecurringPage`)
- **Lưới bất đối xứng `65:35`:** Trái là danh sách quy tắc định kỳ nhóm theo `Quá hạn / Sắp đến hạn / Đang hoạt động` kèm nút **"Ghi sổ ngay"** và **"Bỏ qua kỳ này"**; phải là tổng chi phí định kỳ quy đổi theo tháng/năm và lịch nhỏ 30 ngày tới.

## 9. Net Worth & Asset Tracker (`AssetsPage`)
- **Lưới bất đối xứng `40:60`:** Thanh tỷ trọng tài sản ngang toàn chiều rộng → dưới là `40%` biểu đồ cơ cấu + nhắc sổ tiết kiệm sắp đáo hạn | `60%` bảng tài sản ảo hóa (cho phép cập nhật nhanh giá vàng/chứng khoán và ghi lịch sử `asset_valuations`).

## 10. Bank Statement Import Wizard (`ImportWizardPage`)
- **Stepper 4 bước (1 vùng cuộn):** `1. Chọn file CSV/Excel` → `2. Ánh xạ cột & Template` → `3. Xem trước, lọc trùng & Auto-Rule` → `4. Nhập hàng loạt & Báo cáo`.
- **Xử lý file bị khóa (`IO_FILE_LOCKED`):** Hiển thị `InfoBar` màu Warning giải thích file đang mở trong Excel/ứng dụng khác kèm nút **"Thử lại"** và **"Chọn file khác"** — không crash, không mất Template đã chọn.
- **Virtualization & Cancel:** Bước 3 dùng ListView ảo hóa cho file hàng nghìn dòng; Bước 4 có ProgressBar + nút Hủy (`CancellationToken`).

## 11. Receipt Vault (`ReceiptVaultPage`)
- **Bố cục:** Lưới ảnh thumbnail ảo hóa (chỉ giữ thumbnail nhỏ trong LRU cache `≤ 20 MB`) + side preview giải mã on-demand có nút phóng to, mở giao dịch liên kết, xuất ra ngoài và xóa (giải phóng `BitmapImage`/stream ngay khi chuyển ảnh).

## 12. Settings, Multi-Vault & Backup (`SettingsPage`)
- **Bố cục 2 cột gọn gàng (Navigation mục con bên trái `200px`, nội dung phải max-width `720px`):**
  - Chung (Ngôn ngữ `vi`/`en`, Theme `System`/`Light`/`Dark`, Privacy Mask).
  - Bảo mật (Đổi PIN, Windows Hello, Auto-Lock timeout, **Xem/Xoay vòng Recovery Key**, Xem `audit_logs`).
  - Multi-Vault (Danh sách Vault, tạo Vault mới, chuyển đổi, mở thư mục dữ liệu).
  - Sao lưu & Xuất dữ liệu (Tạo `.lvbackup` mã hóa mật khẩu riêng Argon2id/PBKDF2, Khôi phục có kiểm tra toàn vẹn, Xuất PDF/Excel).
  - Lối tắt tới `Logs & Diagnostics` và `About & Updates`.
- **Dirty State Guard:** Bắt buộc khi người dùng thay đổi cấu hình chưa lưu.

## 13. Logs & Diagnostics (`LogsDiagnosticsPage`)
- **Mục tiêu:** Cho phép người dùng/kỹ thuật viên chẩn đoán sự cố mà **không bao giờ lộ secret, Master Key, PIN hay số tiền nhạy cảm**.
- **Bố cục bất đối xứng `68:32`:**
  - *Trái (68%):* Danh sách log ứng dụng ảo hóa (lọc theo mức `INFO` / `WARN` / `ERROR`, tìm kiếm `Ctrl+F`, chỉ hiển thị `timestamp`, `event_code`, `correlation_id`, message đã mask PII).
  - *Phải (32%):* Bảng chẩn đoán hệ thống — dung lượng DB/WAL/Receipt Vault, phiên bản Schema & bản Backup trước migration gần nhất, trạng thái SQLCipher & DPAPI, Working Set RAM hiện tại, nút **"Xuất gói chẩn đoán (đã lọc PII)"** và **"Kiểm tra toàn vẹn DB (`PRAGMA integrity_check`)"**.
- **Responsive:** `Compact` chuyển bảng chẩn đoán lên đầu dạng Accordion thu gọn.
- **5 States:** Đầy đủ (`Empty` khi chưa có log cảnh báo/lỗi).

## 14. About & Updates (`AboutPage`)
- **Mục tiêu:** Minh bạch phiên bản ứng dụng, phiên bản runtime `.NET 10 LTS` đóng gói kèm theo chiến lược `Unpackaged Self-Contained + Inno Setup (win-x64) + GitHub Releases Auto-Updater`, và nhắc cập nhật bản vá bảo mật.
- **Bố cục:** 2 vùng `60:40` — trái là thông tin sản phẩm (Logo Obsidian Vault, Version, Commit/Build date, Runtime `.NET 10.x LTS`, Windows App SDK, SQLCipher, **Native WinUI 3 `Canvas` Charts**); phải là thẻ **Cập nhật ứng dụng** (trạng thái mới nhất / có bản cập nhật mới, nút **"Kiểm tra cập nhật"**, ghi chú thay đổi Release Notes và liên kết `Privacy Promise: 100% Local-First`).
- **5 States:** `Loading` khi kiểm tra cập nhật, `Error` (InfoBar nhẹ nếu không có Internet — không chặn app offline), `Populated` với trạng thái hiện tại.

## 16. Categories (`CategoriesPage`)
- **Mục tiêu:** Quản lý danh mục **Thu nhập** và **Chi tiêu** phân cấp, phục vụ gán danh mục trong `QuickTransactionDialog`, `Auto-Rules`, `Budget Envelopes` và `Recurring Rules`.
- **Bố cục:** Chia 2 cột bất đối xứng (`Chi tiêu` / `Thu nhập`), hỗ trợ tạo/sửa/xóa kèm bảo vệ ràng buộc khi danh mục đang được tham chiếu bởi giao dịch hoặc quy tắc tự động.
- **5 States:** `Loading`, `Empty`, `Error`, `Populated`, `Filtered-Empty`.

## 15. Error / Permission Fallback (`ErrorFallbackPage`)
- **Mục tiêu:** Màn hình an toàn khi gặp lỗi nghiêm trọng lúc khởi động hoặc mất quyền truy cập trước khi vào được Dashboard (ví dụ: `CRYPTO_KEY_UNAVAILABLE`, `DB_CORRUPT`, `DB_MIGRATION_FAILED`, `OS_PERM_DENIED`, `IO_DISK_FULL`).
- **Bố cục:** Căn giữa trên nền `Brush.Canvas`, biểu tượng Fluent `ShieldError` / `Warning`, tiêu đề rõ ràng theo `I18nKey`, mã lỗi + `Correlation ID` (nút **Sao chép chi tiết**), và các nút hành động phục hồi cụ thể:
  - `CRYPTO_KEY_UNAVAILABLE` → Nút **"Mở bằng Recovery Key"** hoặc **"Khôi phục từ file `.lvbackup`"**.
  - `DB_CORRUPT` / `DB_MIGRATION_FAILED` → Nút **"Khôi phục bản Pre-Migration Backup"** hoặc **"Mở thư mục dữ liệu"**.
  - `OS_PERM_DENIED` → Hướng dẫn cấp quyền thư mục `%LOCALAPPDATA%\LedgerVault\` & nút **"Thử lại"**.
  - Lối tắt phụ: **"Mở Logs & Diagnostics"**.
- **Nguyên tắc:** Không bao giờ hiển thị raw stack trace dài tràn màn hình hoặc crash im lặng; **0 Emoji**.
