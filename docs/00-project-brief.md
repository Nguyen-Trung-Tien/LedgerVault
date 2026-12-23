# LedgerVault — Project Brief & Architectural Critique

> **Phase:** Phase 0 (Docs-First Architecture)  
> **Repo Mode:** `GREENFIELD`  
> **Topology:** `LOCAL_EMBEDDED`  
> **Platform:** Windows 11 Native (x64 / ARM64)  
> **Stack:** C# `.NET 10 LTS` + WinUI 3 (Windows App SDK Stable) + MVVM (`CommunityToolkit.Mvvm`) + SQLite WAL + SQLCipher + Native WinUI `Canvas` Charts  
> **Theme Chốt (Bước 0.5):** Phương án B — **Obsidian Vault** (`Warm Paper` / `Obsidian` + `Navy/Sapphire` & `Burnished Brass`)  
> **Packaging & Runtime:** `Unpackaged Self-Contained` + `Inno Setup (win-x64)` + `GitHub Releases Auto-Updater` (chi tiết tại [ADR-001](adr/ADR-001-topology-dotnet10-packaging.md))
> **Charting Engine (Chốt cứng):** **Native WinUI 3 `Canvas` Charts** (`AllocationBarChart`, `CashflowBarChart`, `ForecastLineChart`, `SparklineChart`). **CẤM DÙNG `WebView2`** để vẽ biểu đồ nhằm giữ RAM thấp (`< 180 MB` idle) và mượt `60fps`.

---

## 1. Tầm nhìn & Định vị sản phẩm

**LedgerVault** là **Hệ điều hành Tài chính Cá nhân (Personal Wealth & Cashflow OS)** chạy hoàn toàn nội bộ (Local-First) trên Windows, mã hóa dữ liệu đầu cuối bằng AES-256 (SQLCipher). Ứng dụng thay thế các công cụ ghi chép thu/chi đơn lẻ bằng một hệ thống thống nhất gồm:

- **Sổ cái kế toán kép (Double-Entry Ledger):** Mọi đồng tiền di chuyển đều cân bằng `Σ Debit = Σ Credit`; chuyển khoản nội bộ giữa các ví không bao giờ bị tính nhầm là thu nhập hay chi phí.
- **Ngân sách phong bì & Burn Rate:** Quản lý hạn mức theo tháng, tốc độ đốt tiền theo ngày và cộng dồn số dư (Rollover).
- **Dự báo dòng tiền & "What-If" Simulator:** Mô phỏng 3–12 tháng trước khi quyết định mua sắm lớn hoặc đăng ký trả góp.
- **Đo lường sức khỏe tài chính thực tế:** Emergency Runway (số tháng sống được nếu mất thu nhập), Savings Rate, DTI (Debt-to-Income) và xu hướng Net Worth.
- **Quyền riêng tư tuyệt đối:** Zero cloud dependency, zero telemetry ngầm, hỗ trợ Multi-Vault độc lập (Cá nhân / Gia đình).

---

## 2. Personas mục tiêu (`SINGLE_OWNER` + Multi-Vault)

| Persona | Nhu cầu cốt lõi | Điểm đau hiện tại |
| :--- | :--- | :--- |
| **Người đi làm / Freelancer thu nhập đa nguồn** | Quản lý nhiều tài khoản ngân hàng, thẻ tín dụng, trả góp, sao kê CSV hỗn loạn | App điện thoại ghi nhanh nhưng đối soát sao kê chậm, hay sai lệch khi chuyển khoản giữa thẻ/ví |
| **Chủ hộ gia đình (Multi-Vault)** | Tách bạch Vault *Cá nhân* và Vault *Gia đình*, kiểm soát tiền nhà/điện nước/học phí, tính Runway khẩn cấp | Bảng tính Excel dễ vỡ công thức khi sửa giao dịch cũ, khó theo dõi lịch trả nợ Snowball vs Avalanche |
| **Người đề cao bảo mật dữ liệu (Privacy-First)** | Dữ liệu tài chính chỉ nằm trên máy cá nhân, có mã hóa mạnh và sao lưu khôi phục chủ động | Không muốn gửi sao kê ngân hàng hay tổng tài sản lên máy chủ bên thứ ba |

---

## 3. Phạm vi sản phẩm (MVP vs Phase sau)

### Trong phạm vi MVP (10 Module khép kín)
1. Double-Entry Ledger & Multi-Wallet (Split Transaction, Reconcile Lock).
2. Bank Statement Import (CSV/Excel, template ánh xạ cột động, Deduplication) & Auto-Rule Engine.
3. Envelope Budgeting, Burn Rate & Rollover.
4. Financial Health & Emergency Runway (Runway, Savings Rate, DTI, Net Worth trend).
5. Cashflow Forecast (3–12 tháng) & What-If Simulator.
6. Credit Card, Installment & Debt Manager (Snowball vs Avalanche).
7. Recurring & Subscription Radar (nhắc lịch trước hạn cục bộ).
8. Net Worth & Asset Tracker (tiết kiệm tính lãi đáo hạn, vàng, chứng khoán/quỹ mở cập nhật giá thủ công).
9. Receipt Vault (đính kèm ảnh hóa đơn/bảo hành, tự nén và lưu cục bộ có cấu trúc).
10. Local Security, Multi-Vault, Encrypted Backup & PDF/Excel Export.

### Ngoài phạm vi MVP (Phase sau / Non-Goals)
- Đồng bộ tự động qua ngân hàng (Open Banking API / Screen Scraping).
- Đồng bộ đám mây thời gian thực giữa nhiều thiết bị (Cloud Sync / Multi-user RBAC).
- Cập nhật giá cổ phiếu/vàng/tỷ giá tự động qua API ngoài (MVP dùng nhập thủ công để giữ nguyên tắc Offline-First).
- Ứng dụng mobile đi kèm (iOS/Android).

---

## 4. KPI Kỹ thuật (Hard Budgets)

| Chỉ số | Ngưỡng bắt buộc | Cách đo |
| :--- | :--- | :--- |
| **Cold Start** (từ click icon tới Lock Screen / Dashboard sẵn sàng) | `< 1.5s` (SSD NVMe, Release build) | Stopwatch từ `App.Main` tới `FirstFrameRendered` |
| **Working Set RAM (Idle)** | `< 180 MB` (1 Vault mở, chưa mở ảnh hóa đơn lớn) | Task Manager / `dotnet-counters` |
| **Working Set RAM (Peak — import 50k dòng / xem Receipt Vault)** | `< 350 MB`, quay về `< 200 MB` sau `GC` | QA Memory Audit ([desktop-qa-memory-audit](../.agents/skills/desktop-qa-memory-audit/SKILL.md)) |
| **Scroll FPS (Transactions DataGrid 50.000 dòng)** | `60 fps` ổn định, `0` dropped frame nặng khi cuộn dọc | Visual Studio Perf Profiler / Frame Pacing |
| **UI Thread Freeze** | `0` block `> 16ms` do I/O, SQLite, CSV, nén ảnh hay Forecast | Kiểm tra rule cấm `.Result`/`.Wait()`, chạy nền `Task.Run` |
| **Query SLA (Dashboard Aggregation)** | `< 120ms` trên tập dữ liệu 50.000 dòng giao dịch | SQLite Benchmark với `EXPLAIN QUERY PLAN` |
| **Độ chính xác tiền tệ** | `0` sai số làm tròn trôi (zero floating-point drift) | Unit test bất biến kế toán kép `Σ Debit == Σ Credit` |

---

## 5. Architectural Critique & Trade-offs (Phản biện kiến trúc bắt buộc)

Dưới đây là 8 rủi ro cốt tử của `LedgerVault` và quyết định kiến trúc giảm thiểu:

| # | Rủi ro cốt tử | Tác động nếu bỏ qua | Biện pháp kỹ thuật bắt buộc | Trade-off chấp nhận |
| :--- | :--- | :--- | :--- | :--- |
| **1** | **UI Thread Freeze khi import CSV lớn / tính Forecast 12 tháng** | App hiện `(Not Responding)`, mất dữ liệu đang nhập | Mọi I/O đĩa, parse CSV/Excel, nén ảnh, SQLite query và Forecast Engine đều chạy bất đồng bộ ngoài UI Thread kèm `IProgress<T>` và `CancellationToken`; chỉ đẩy kết quả cuối về `DispatcherQueue`. | Phức tạp hơn trong quản lý hủy tác vụ (`OperationCanceledException`) và cập nhật UI theo lô (batch). |
| **2** | **Sai số tiền tệ nếu dùng `float`/`double`/`REAL`** | Lệch 1–2 đồng sau hàng nghìn giao dịch, phá vỡ bất biến `Σ Debit == Σ Credit` | Cấm tuyệt đối `float`/`double`/`REAL`. Lưu trữ dưới dạng **`INTEGER` đơn vị nhỏ nhất** (VND: `1 đ`, USD: `1 cent = 0.01 USD`) ở SQLite và dùng `long` / `decimal` trong Domain. Tỷ giá dùng `TEXT` chuẩn `decimal` invariant culture. | Tách rõ `CurrencyExponent` (VND=0, USD=2) và hàm format/parse riêng thay vì cộng trực tiếp số khác tiền tệ. |
| **3** | **Lệch số dư khi sửa/xóa giao dịch cũ hoặc đã đối soát** | Báo cáo Net Worth và số dư ví sai lệch âm thầm, mất niềm tin của người dùng | Bắt buộc dùng **bút toán kế toán kép bất biến** cho kỳ đã khóa (**Reconcile Lock**): không cho sửa/xóa trực tiếp giao dịch `is_reconciled = 1` (muốn điều chỉnh phải tạo bút toán đảo/bù trừ `Reversal Entry`). Mọi cập nhật giao dịch nháp phải nằm trong **1 SQLite Transaction** kèm kiểm tra `version` (Optimistic Locking) và chạy lại cân đối. | UX cần thêm bước "Hủy đối soát" có ghi `audit_logs` hoặc tạo bút toán điều chỉnh khi sửa quá khứ. |
| **4** | **Memory / Handle Leak khi xem ảnh Receipt Vault** | RAM tăng tuyến tính mỗi lần click qua giao dịch có hóa đơn; file ảnh bị khóa không xóa/backup được | Đọc ảnh qua `MemoryStream` / `IRandomAccessStream` đã decode với `DecodePixelWidth` giới hạn; **giải phóng `BitmapImage`/stream** khi rời giao dịch (`IDisposable`, tránh giữ reference tĩnh trong ViewModel); cấm giữ open `FileStream` dài hạn. | Tốn thêm ~15–30ms decode lại khi quay lại ảnh cũ (giảm thiểu bằng LRU cache giới hạn cố định ≤ 20 MB). |
| **5** | **Khóa SQLite WAL đồng thời (`SQLITE_BUSY`)** | Background Worker (Recurring Radar, Import) va chạm với thao tác ghi của người dùng gây lỗi lưu | Bật `PRAGMA journal_mode=WAL;`, `PRAGMA busy_timeout=5000;`, `PRAGMA synchronous=NORMAL;`, `PRAGMA foreign_keys=ON;`. Áp dụng **Single-Writer Gate** (`SemaphoreSlim(1,1)`) cho mọi transaction ghi trong cùng tiến trình + tách kết nối đọc/ghi rõ ràng. | Có thể xếp hàng ngắn vài ms khi import hàng loạt, đổi lại không bao giờ corrupt DB hoặc crash `SQLITE_BUSY`. |
| **6** | **Bảo mật file `.db` / `.db-wal` / `.db-shm` khi lưu cục bộ** | Nếu chỉ mã hóa bảng hoặc quên khóa file `-wal`, kẻ xấu copy thư mục app sẽ đọc được toàn bộ sao kê | Dùng **SQLCipher (AES-256)** mã hóa toàn trang (page-level encryption) bao gồm cả `-wal` và trang index. Master Key ngẫu nhiên 256-bit được sinh bằng `CSPRNG`, bọc qua **Windows DPAPI (`ProtectedData.Protect`, `DataProtectionScope.CurrentUser`)** / Windows Credential Manager — **cấm lưu key dạng plaintext trong JSON hay mã nguồn**. | Nếu người dùng cài lại Windows mà không giữ Recovery Key/Backup có mật khẩu, dữ liệu DPAPI không giải mã được → bắt buộc có luồng xuất **Encrypted Backup + Recovery Phrase/Password**. |
| **7** | **Lỗi đóng gói Self-Contained bị cũ runtime `.NET 10`** | Khi `.NET 10 LTS` ra bản vá bảo mật CVE, bản cài Self-Contained trên máy người dùng không tự nhận Windows Update | Chốt chiến lược **Self-Contained + MSIX App Installer** (chi tiết tại [ADR-001](adr/ADR-001-topology-dotnet10-packaging.md)): đóng gói bản vá runtime mới theo chu kỳ phát hành app, hỗ trợ cập nhật tự động qua MSIX App Installer / `winget` và hiển thị thông báo cập nhật trong app. | Kích thước bộ cài lớn hơn (~70–100 MB so với Framework-Dependent ~15 MB) và cần pipeline ký số/phát hành MSIX đều đặn. |
| **8** | **Multi-DPI (`100%–200%`) & màn hình phụ bị tháo** | Chữ mờ/cắt dấu tiếng Việt ở `125%/150%`, cửa sổ app bị kẹt ngoài màn hình khi rút monitor rời | Khai báo `PerMonitorV2` DPI awareness (mặc định WinUI 3), cấm hard-code pixel cứng cho chiều cao dòng chứa text, kiểm thử dấu tiếng Việt ở `100%/125%/150%/175%/200%`. Lưu tọa độ cửa sổ theo `DisplayArea` và tự clamp về màn hình chính nếu tọa độ cũ không còn hợp lệ. | Phải thiết kế layout co giãn 3 ngưỡng (`Compact`/`Medium`/`Expanded`) thay vì tọa độ tĩnh. |
