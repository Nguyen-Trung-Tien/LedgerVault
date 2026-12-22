# LedgerVault — PRD & Functional Specifications

> **Tham chiếu:** [00-project-brief.md](00-project-brief.md) | [03-database-storage-schema.md](03-database-storage-schema.md) | [04-ipc-api-contract-errors.md](04-ipc-api-contract-errors.md)

---

## 1. Quy tắc nghiệp vụ nền tảng (Double-Entry Core Rules)

1. **Bất biến cân bằng:** Mọi giao dịch (`journal_entries`) có `>= 2` dòng bút toán (`journal_lines`) và thỏa mãn:
   $$\sum \text{Debit}_{\text{base}} = \sum \text{Credit}_{\text{base}}$$
   Giao dịch chỉ được phép lưu khi hiệu số đúng bằng `0` (số nguyên đơn vị nhỏ nhất).
2. **Phân loại tài khoản kế toán (5 nhóm chuẩn):**
   - `ASSET` (Tiền mặt, Ngân hàng, Tiết kiệm, Vàng, Đầu tư, Cho vay phải thu) — tăng bên **Debit**.
   - `LIABILITY` (Thẻ tín dụng, Khoản vay, Trả góp phải trả) — tăng bên **Credit**.
   - `EQUITY` (Số dư đầu kỳ / Opening Balance) — tăng bên **Credit**.
   - `INCOME` (Lương, Thưởng, Lãi tiết kiệm, Thu nhập khác) — tăng bên **Credit**.
   - `EXPENSE` (Ăn uống, Nhà ở, Đi lại, Hóa đơn, Lãi vay...) — tăng bên **Debit**.
3. **Chuyển khoản nội bộ:** Giữa hai tài khoản `ASSET ↔ ASSET` hoặc `ASSET ↔ LIABILITY` (trả nợ thẻ) **không được tính vào tổng Thu (`INCOME`) hoặc Chi (`EXPENSE`)**.
4. **Đa tiền tệ cơ bản:** Mỗi Vault có 1 `base_currency` (`VND` mặc định hoặc `USD`). Mỗi `journal_line` lưu `amount_minor` theo tiền tệ của ví và `base_amount_minor` theo tiền tệ gốc của Vault (kèm `fx_rate_text`).
5. **Reconcile Lock:** Giao dịch đã đối soát (`status = 'RECONCILED'`) bị khóa cứng sửa/xóa trực tiếp; điều chỉnh bắt buộc dùng `REVERSAL` entry hoặc mở khóa có ghi `audit_logs`.

---

## 2. Đặc tả 10 Module chức năng (MVP)

### M1 — Double-Entry Ledger & Multi-Wallet
- **User Flow:** Tạo ví/tài khoản → Ghi nhận Thu/Chi/Chuyển khoản/Tách giao dịch (Split) → Đối soát sao kê cuối tháng → Khóa kỳ (`RECONCILED`).
- **Acceptance Criteria:**
  - Chặn lưu nếu `Σ Debit != Σ Credit` (trả mã lỗi `LEDGER_UNBALANCED`).
  - Hỗ trợ Split Transaction `1` giao dịch gốc chia thành `N ≥ 2` danh mục (ví dụ: hóa đơn siêu thị tách Thực phẩm + Đồ gia dụng).
  - Không thể xóa tài khoản đã có giao dịch phát sinh (chỉ cho phép `Archive`).
  - Chỉnh sửa giao dịch cũ tự động cập nhật số dư tức thì thông qua `SUM(journal_lines)` / materialized balance trong cùng SQLite transaction.
- **State Machine giao dịch:**
  ```mermaid
  stateDiagram-v2
      [*] --> DRAFT
      DRAFT --> POSTED : Validate Balance == 0
      POSTED --> RECONCILED : Reconcile Lock
      RECONCILED --> REVERSED : Create Reversal Entry
      POSTED --> VOIDED : Soft Void (Audit Logged)
      DRAFT --> [*] : Delete Draft
  ```
- **Edge Cases:** Nhập số âm ở ô số tiền (chuẩn hóa dấu theo hướng Thu/Chi); sửa giao dịch khi có 2 thao tác đồng thời (`CONFLICT_OPTIMISTIC_LOCK`); xóa ví đang được tham chiếu bởi Recurring Rule.

### M2 — Bank Statement Import & Auto-Rule Engine
- **User Flow:** Kéo thả hoặc chọn file `.csv`/`.xlsx` → Chọn/Tạo Template ánh xạ cột động (Ngày, Mô tả, Số tiền Nợ/Có hoặc +/-, Mã tham chiếu ngân hàng) → Preview & đánh dấu trùng lặp → Áp dụng Auto-Rule gán danh mục/tag → Xác nhận import hàng loạt.
- **Acceptance Criteria:**
  - Xử lý import **10.000 dòng < 3 giây** ngoài UI Thread kèm tiến trình (`IProgress`) và nút Hủy (`CancellationToken`).
  - Deduplication dựa trên `import_hash = SHA256(account_id | date | amount_minor | normalized_description | ref_code)` (cho phép người dùng bỏ chọn thủ công dòng nghi trùng).
  - Auto-Rule Engine hỗ trợ điều kiện `Contains`, `Equals`, `Regex` (có timeout `100ms` chống ReDoS), `AmountRange`, sắp xếp theo độ ưu tiên `priority`.
  - Hỗ trợ encoding `UTF-8`, `UTF-8 BOM`, `Windows-1258`, dấu phân cách `,`, `;`, `\t`, và định dạng số kiểu Việt Nam (`1.250.000,50`) lẫn Mỹ (`1,250,000.50`).
- **Edge Cases:** File đang bị Excel khóa (`IO_FILE_LOCKED`); file rỗng hoặc sai header (`IMPORT_SCHEMA_INVALID`); dòng có ngày tương lai hoặc lỗi parse (tách vào tab "Cần xem lại", không làm fail toàn bộ batch).

### M3 — Envelope Budgeting & Burn Rate
- **User Flow:** Chọn tháng → Phân bổ hạn mức cho từng danh mục chi (`EXPENSE`) → Bật/tắt `Rollover` (cộng dồn dư/thiếu sang tháng sau) → Theo dõi Burn Rate theo ngày.
- **Acceptance Criteria:**
  - Công thức Burn Rate: `daily_burn = spent_mtd / elapsed_days`; `projected_month_end = daily_burn * total_days_in_month`.
  - Trạng thái cảnh báo: `OK` (`< 80%` pace), `WARNING` (`80%–100%` pace hoặc `projected > budget`), `EXCEEDED` (`spent > budget`).
  - Rollover tính chính xác `available = allocated + rollover_from_prev - spent`.
- **Edge Cases:** Tháng đầu tiên chưa có dữ liệu tháng trước (`rollover = 0`); danh mục có chi tiêu nhưng chưa lập ngân sách (hiển thị mục "Chưa phân bổ").

### M4 — Financial Health & Emergency Runway
- **User Flow:** Mở Dashboard → Xem ngay 4 chỉ số cốt lõi: **Emergency Runway**, **Savings Rate**, **DTI**, và **Net Worth Trend**.
- **Acceptance Criteria:**
  - `Runway (tháng) = Liquid Assets (Tiền mặt + Thanh toán + Tiết kiệm không kỳ hạn/ngắn hạn) / Avg Essential Monthly Expense (3 tháng gần nhất)`.
  - `Savings Rate (%) = (Income - Expense) / Income * 100` (nếu `Income == 0`, hiển thị `N/A`, cấm chia 0).
  - `DTI (%) = Total Monthly Debt Payments / Gross Monthly Income * 100`.
  - `Net Worth = Σ Assets - Σ Liabilities`.
  - Hiển thị rõ giải thích công thức (tooltip/flyout) và khoảng thời gian mẫu đang tính.
- **Edge Cases:** Vault mới chưa đủ 3 tháng dữ liệu → cảnh báo "Dữ liệu sơ bộ (< 3 tháng)" thay vì số liệu giả.

### M5 — Cashflow Forecast & What-If Simulator
- **User Flow:** Chọn khung thời gian `3 / 6 / 12 tháng` → Xem biểu đồ dòng tiền dự báo từ thu nhập định kỳ + hóa đơn cố định + lịch trả góp → Bật chế độ **What-If**: thêm 1 hoặc nhiều sự kiện giả định (mua trả góp laptop, mất việc 2 tháng, thưởng Tết...) → Quan sát tháng âm tiền ngay lập tức.
- **Acceptance Criteria:**
  - Kịch bản What-If **không ghi vào sổ cái thật** (chỉ lưu vào bảng `forecast_scenarios`).
  - Cảnh báo đỏ rõ ràng tại tháng đầu tiên mà `projected_cash_balance < 0` hoặc `< safety_buffer`.
  - Tính toán lại What-If 12 tháng hoàn thành `< 150ms` ở background thread.
- **Edge Cases:** Sự kiện trả góp kết thúc giữa kỳ dự báo; ngày trả định kỳ rơi vào ngày 29/30/31 ở tháng 2 (tự động kẹp về ngày cuối tháng).

### M6 — Credit Card, Installment & Debt Manager
- **User Flow:** Khai báo thẻ tín dụng (hạn mức, ngày chốt sao kê, ngày đến hạn thanh toán), khoản trả góp hoặc sổ vay/cho vay → Xem số dư đã dùng, hạn mức còn lại, lịch trả từng kỳ → Chạy mô phỏng **Snowball** (trả nợ nhỏ trước) vs **Avalanche** (trả lãi cao trước).
- **Acceptance Criteria:**
  - Phân biệt rõ dư nợ chưa chốt (Current Cycle) và dư nợ đã chốt cần thanh toán (Statement Balance).
  - Mô phỏng Snowball vs Avalanche trả về: tổng tiền lãi phải trả, số tháng trả hết nợ, và tiết kiệm được bao nhiêu giữa 2 chiến lược.
  - Đánh dấu thanh toán một kỳ trả góp tự động sinh bút toán chuyển khoản (Gốc: `LIABILITY`, Lãi: `EXPENSE`).
- **Edge Cases:** Trả thêm tiền gốc vượt kỳ (extra monthly payment); khoản vay 0% lãi suất.

### M7 — Recurring & Subscription Radar
- **User Flow:** Tạo quy tắc định kỳ (chu kỳ tuần/tháng/quý/năm) cho tiền nhà, điện nước, dịch vụ đăng ký → App nhắc trước `N` ngày (mặc định `3` ngày) ngay trên Dashboard Action Rail & Windows Toast tùy chọn → Bấm "Ghi sổ ngay" để tạo giao dịch thật.
- **Acceptance Criteria:**
  - Hỗ trợ `AUTO_PROMPT` (gợi ý xác nhận) và `SKIP_OCCURRENCE` (bỏ qua 1 kỳ mà không xóa quy tắc).
  - Background check chạy nhẹ lúc mở app và định kỳ 1 lần/ngày (cấm polling liên tục gây tốn pin).
- **Edge Cases:** Người dùng mở app sau 2 tháng nghỉ → gộp hiển thị các kỳ quá hạn rõ ràng, không spam 10 thông báo liên tiếp.

### M8 — Net Worth & Asset Tracker
- **User Flow:** Quản lý tài sản: Sổ tiết kiệm (gốc, lãi suất `%/năm`, kỳ hạn, tự tính lãi dự kiến & ngày đáo hạn), Vàng (số lượng chỉ/lượng + giá thị trường nhập tay), Chứng khoán/Quỹ mở (số lượng cổ phiếu/chứng chỉ + giá vốn + giá thị trường nhập tay).
- **Acceptance Criteria:**
  - Ghi lịch sử định giá (`asset_valuations`) để vẽ đường Net Worth chuẩn xác theo thời gian, không ghi đè mất giá cũ.
  - Tự động tính lãi/lỗ chưa thực hiện (`Unrealized P&L`) cho tài sản đầu tư.
- **Edge Cases:** Sổ tiết kiệm tất toán trước hạn (nhập lãi thực nhận thấp hơn lãi dự kiến).

### M9 — Receipt Vault
- **User Flow:** Kéo thả hoặc chọn ảnh hóa đơn/bảo hành (`.jpg`, `.jpeg`, `.png`, `.webp`, `.pdf`) đính kèm vào giao dịch → Tự động nén ảnh (resize cạnh dài tối đa `1920px`, chất lượng `80%`, tách EXIF GPS) và lưu theo cấu trúc `receipts/{vault_id}/{yyyy}/{MM}/{uuid}.{ext}`.
- **Acceptance Criteria:**
  - Kiểm tra magic bytes (chữ ký file), giới hạn dung lượng tối đa `15 MB/file` trước khi nén.
  - Kiểm tra `Path.GetFullPath()` nghiêm ngặt (chống Path Traversal) khi lưu/đọc/mở file đính kèm.
  - Lưu mã băm `sha256` và giải phóng stream/bitmap hoàn toàn khi đóng preview.
- **Edge Cases:** File ảnh hỏng (`IO_IMAGE_DECODE_FAILED`); file nguồn bị xóa sau khi đã copy vào Vault (không ảnh hưởng vì đã lưu bản cục bộ).

### M10 — Local Security, Multi-Vault, Encrypted Backup & Export
- **User Flow:** Tạo/chuyển đổi nhiều Vault độc lập → Bật khóa app bằng PIN (6 số) hoặc Windows Hello → Thiết lập tự khóa sau `N` phút không thao tác → Sao lưu `.lvbackup` mã hóa có mật khẩu khôi phục → Khôi phục có kiểm tra toàn vẹn → Xuất báo cáo PDF/Excel.
- **Acceptance Criteria:**
  - Mỗi Vault là một file SQLCipher riêng biệt (`vault_{id}.db`) kèm thư mục `receipts/{id}/`.
  - Sao lưu `.lvbackup` chứa: snapshot DB đã `VACUUM INTO`, metadata manifest, mã băm kiểm tra SHA-256 và thư mục receipts; mã hóa lại bằng mật khẩu khôi phục người dùng nhập (Argon2id/PBKDF2).
  - Xuất báo cáo Excel (`.xlsx`) và PDF chuẩn tiếng Việt (Unicode đầy đủ, số liệu `tabular-nums`).
- **Edge Cases:** Nhập sai PIN 5 lần liên tiếp (tăng thời gian chờ backoff lũy tiến, không crash/mất dữ liệu); khôi phục file backup hỏng hoặc sai mật khẩu (`CRYPTO_DECRYPT_FAILED`, giữ nguyên Vault hiện tại không ghi đè).

---

## 3. Non-Functional Requirements (NFR)

1. **Multi-DPI & Display:** Hỗ trợ sắc nét từ `100%` tới `200%` DPI, dấu tiếng Việt không cắt nét trên mọi độ phân giải (`1280×720` trở lên).
2. **Keyboard-First & Accessibility (WCAG 2.1 AA):** Điều hướng toàn bộ bằng bàn phím (`Tab`, mũi tên, `Enter`, `Esc`, `Ctrl+K`, `Ctrl+N`, `Ctrl+S`), độ tương phản text ≥ `4.5:1`, gắn `AutomationProperties.Name` đầy đủ cho nút icon.
3. **Offline Durability:** 100% tính năng MVP hoạt động không cần Internet. Mất điện đột ngột không làm mất giao dịch đã commit nhờ SQLite WAL + ACID transaction.
4. **Localization (i18n):** Hỗ trợ `vi` (mặc định) ↔ `en` chuyển đổi trực tiếp không mất dữ liệu; định dạng tiền tệ đúng chuẩn locale (`VND` mặc định không số lẻ, `USD` 2 số lẻ).
5. **Single-Instance Lock:** Mở lại icon ứng dụng khi đang chạy sẽ kích hoạt (focus) cửa sổ hiện tại thay vì tạo tiến trình thứ hai gây tranh chấp khóa DB.
