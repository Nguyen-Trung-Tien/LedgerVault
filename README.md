<div align="center">

<img src="src/LedgerVault.App.WinUI/Assets/logo-mark-128.png" alt="LedgerVault Logo" width="84" height="84" />

# LedgerVault

### Personal Wealth & Cashflow OS — Windows 11 Native

<sub>**Local-First** · **AES-256 SQLCipher** · **Double-Entry Integer Accounting** · **Obsidian Vault Design System**</sub>

<p>
  <img src="https://img.shields.io/badge/Release-v1.4.0-047857?style=flat-square" alt="Release v1.4.0" />
  <img src="https://img.shields.io/badge/.NET-10.0%20LTS-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10 LTS" />
  <img src="https://img.shields.io/badge/UI-WinUI%203-0078D4?style=flat-square&logo=windows11&logoColor=white" alt="WinUI 3" />
  <img src="https://img.shields.io/badge/Encryption-SQLCipher%20AES--256-9A6B2F?style=flat-square&logo=sqlite&logoColor=white" alt="SQLCipher AES-256" />
  <img src="https://img.shields.io/badge/Architecture-Clean%20%2B%20MVVM-1E3A5F?style=flat-square" alt="Clean Architecture" />
  <img src="https://img.shields.io/badge/i18n-vi%20%7C%20en%20(738%20keys)-10B981?style=flat-square" alt="i18n" />
  <img src="https://img.shields.io/badge/Responsive-640%C3%97560%2B-3B82F6?style=flat-square" alt="Responsive" />
  <img src="https://img.shields.io/badge/Tests-139%2F139%20Passed-22C55E?style=flat-square" alt="Tests Passed" />
</p>

<img src="docs/assets/ledgervault-hero.jpg" alt="LedgerVault Obsidian Vault Architecture Banner" width="100%" />

<p>
  <a href="#có-gì-mới-ở-v140">Mới ở v1.4.0</a> •
  <a href="#kiến-trúc-hệ-thống">Kiến trúc</a> •
  <a href="#tính-năng-đầy-đủ">Tính năng</a> •
  <a href="#obsidian-vault-design-system">Design System</a> •
  <a href="#bắt-đầu-nhanh">Bắt đầu nhanh</a> •
  <a href="#bảo-mật-cấp-két-sắt">Bảo mật</a>
</p>

</div>

---

## Có gì mới ở `v1.4.0`?

> Xem đầy đủ ghi chú phát hành dành cho người dùng tại [releases/v1.4.0.md](releases/v1.4.0.md) và nhật ký kỹ thuật tại [CHANGELOG.md](CHANGELOG.md).

- **Nghiệp vụ tài chính sát thực tế Việt Nam:** Hỗ trợ ghi **Hoàn tiền (Refund)** trừ thẳng vào chi tiêu/ngân sách, **Phí chuyển khoản** ngay trong cùng bút toán chuyển ví, ngày sao kê & đến hạn thẻ tín dụng **1–31** kèm cảnh báo nợ không thể trả hết, **Vòng đời Sổ tiết kiệm** (đáo hạn/tái tục/tất toán sớm chống bấm trùng), ngân sách tự cộng dồn **cây danh mục cha–con**, dự báo dòng tiền tích hợp đáo hạn tiết kiệm, và tài sản tiền mã hóa chính xác tới **8 chữ số thập phân**.
- **Đa tiền tệ & Nhập liệu thông minh:** Quy đổi `VND` / `USD` thống nhất toàn hệ thống theo tỷ giá hiện hành (Mark-to-Market Net Worth), hệ thống **Smart Inputs** hỗ trợ viết tắt và phép tính (`50k x 2`, `1.5tr+200k`, `10,50` USD), trình **Tạo nhiều ví hàng loạt**, và **Nhập sao kê ngân hàng VN** (CSV RFC-4180 nhiều dòng, XLSX nguyên bản, ngày kèm giờ, số âm ngoặc đơn `(500,000)`).
- **Trải nghiệm WinUI 3 mượt mà & riêng tư:** Tạo két mới trực tiếp trong Cài đặt & TitleBar, chuyển động trượt GPU cho ngăn chi tiết (`Esc` để đóng), nút tương phản chuẩn **WCAG AA**, chế độ **Privacy Mask (`Ctrl+Shift+M`)** ẩn trọn thanh tiến trình & biểu đồ, xem trước hóa đơn PDF trực tiếp trong bộ nhớ không để lại tệp tạm, và **100% nút biểu tượng hỗ trợ đọc màn hình**.
- **An toàn dữ liệu cấp két sắt:** Khôi phục sao lưu tự động rollback nếu lỗi ổ đĩa, chặn symlink/UNC/device path, kiểm tra SHA-256 hóa đơn khi giải mã, và xác thực tên miền GitHub + kiểm tra lại SHA-256 ngay trước khi cài bản cập nhật tự động.

---

## Tại sao LedgerVault khác biệt?

| Tiêu chí | Excel / File tay | Ứng dụng Cloud | **LedgerVault** |
| :--- | :---: | :---: | :---: |
| **Quyền riêng tư** | Thủ công | Lưu trên máy chủ bên thứ 3 | **100% Local-First · Zero Cloud** |
| **Mã hóa dữ liệu** | Tùy chọn | Phụ thuộc nhà cung cấp | **SQLCipher AES-256 + DPAPI** |
| **Độ chính xác tiền tệ** | Dễ sai số dấu phẩy động | Phụ thuộc server | **`long` minor-unit · `Σ DR == Σ CR`** |
| **Tốc độ & UX Windows 11** | Không chuyên biệt | Lag WebView / trình duyệt | **Native WinUI 3 · 0 giật · Floating Toast** |
| **Khả năng dùng cửa sổ hẹp** | Cuộn ngang khó chịu | Không tối ưu Snap | **Responsive 4 bậc từ `640×560`** |

---

## Kiến trúc hệ thống

**Clean Architecture** với ranh giới phụ thuộc 1 chiều, được kiểm chứng tự động qua `LedgerVault.Tests.Architecture`:

```mermaid
flowchart TB
    subgraph UI["Presentation — LedgerVault.App.WinUI"]
        Shell["MainWindow · TitleBar 40px · Grouped NavView · ToastHost"]
        Views["12+ Modules · Settings Hub (5 Tabs)"]
        VMs["MVVM ViewModels · BatchObservableCollection"]
        Kit["Shared UI Kit · QuickTransactionDialog · PaginationBar · FilterChipBar · PageStatePresenter"]
    end

    subgraph APP["Application — LedgerVault.Application"]
        Ifaces["Contracts (ILedger, IAccount, ICategory, IBudget, IRecurring, IDebt, IAsset, IForecast)"]
        Core["Result<T, AppError> · ErrorCatalog · Guards · AppSettings"]
    end

    subgraph DOM["Domain — LedgerVault.Domain"]
        Entities["Account · Category · JournalEntry · BudgetEnvelope · RecurringRule · DebtProfile · Receipt"]
        Primitives["Money (long) · Currency · EntityId"]
    end

    subgraph INFRA["Infrastructure — LedgerVault.Infrastructure"]
        DB["SQLite WAL + SQLCipher AES-256 · WriteGate (SemaphoreSlim)"]
        Sec["DPAPI · PBKDF2-SHA512 · AES-256-GCM Backup · SafePathValidator"]
        Tools["CSV Import (SHA-256 Dedup) · Receipt Vault (20MB LRU) · Serilog Masked"]
    end

    UI --> APP & DOM
    INFRA --> APP & DOM
    APP --> DOM
    Shell --> Views --> VMs --> Ifaces
    Views --> Kit
```

### Luồng ghi bút toán kép & chống giật UI

```mermaid
sequenceDiagram
    actor U as Người dùng
    participant Q as QuickTransactionDialog
    participant L as LedgerService
    participant G as WriteGate
    participant D as SQLCipher (AES-256)
    participant T as ToastHost & PageState

    U->>Q: Nhập Chi / Thu / Chuyển khoản (Ctrl+N)
    Q->>L: PostJournalEntryAsync (DR == CR, long)
    L->>G: Acquire Single-Writer Lock
    G->>D: BEGIN → Validate → INSERT entry + lines + audit → COMMIT
    D-->>L: Result.Ok(JournalEntry)
    L-->>Q: Hoàn tất an toàn
    Q->>T: Floating Toast trượt lên (hover-to-pause)
    T->>T: ProgressBar 2px ở đỉnh + ReplaceAll (0 nháy)
```

### Bản đồ điều hướng & 4 Responsive Breakpoints

```mermaid
flowchart LR
    subgraph NAV["Grouped NavigationView"]
        N1["Hằng ngày: Tổng quan · Sổ giao dịch"]
        N2["Kế hoạch: Tài khoản · Ngân sách · Định kỳ · Danh mục"]
        N3["Tài sản & Nợ: Thẻ & Nợ · Tài sản ròng · Dự báo"]
        N4["Công cụ: Nhập sao kê · Kho hóa đơn"]
        N5["Footer: Khóa két · Cài đặt (5 Tabs)"]
    end
    subgraph BP["Window Breakpoints"]
        B1["UltraCompact\n640–819px\nLeftMinimal"]
        B2["Compact\n820–1099px\nIcon Rail + Drawer"]
        B3["Medium\n1100–1399px\n220px + 2 pane"]
        B4["Expanded\n≥ 1400px\n240px + MaxWidth"]
    end
    NAV --> BP
```

---

## Tính năng đầy đủ

| Nhóm | Phân hệ | Điểm nhấn |
| :--- | :--- | :--- |
| **Hằng ngày** | **Tổng quan** | Net Worth (Mark-to-Market đa tiền tệ), Runway (tháng đã kết thúc), Savings Rate, DTI (fallback thu nhập 3 tháng), `CashflowBarChart` 6 tháng, `SparklineChart`, Action Rail & **Privacy Mask** toàn diện. |
| **Hằng ngày** | **Sổ giao dịch** | **`QuickTransactionDialog`** (`Chi / Thu / Chuyển khoản / Hoàn tiền / Phí chuyển khoản / Chia dòng Split / FX`), lọc SQL trên toàn bộ lịch sử (Ngày, Tài khoản, Từ khóa debounce), Khóa đối soát (`Reconcile`), Đảo/Hủy bút toán, bảo vệ bút toán hệ thống & **`PaginationBar`** sẵn sàng cho 50k+ dòng. |
| **Kế hoạch** | **Tài khoản & Ví** | Tạo lẻ hoặc **Tạo nhiều ví hàng loạt** (`BatchCreateWalletsDialog`), quy đổi tổng tài sản/nợ theo đơn vị tiền tệ gốc của Két, Sửa, Lưu trữ/Khôi phục (chặn lưu trữ khi còn số dư) & Xóa an toàn. |
| **Kế hoạch** | **Danh mục** | Cây danh mục cha–con Thu/Chi, chặn chu trình vòng lặp & khóa đổi loại khi đã dùng, icon `Segoe Fluent Icons`, cờ thiết yếu & ghi `audit_logs`. |
| **Kế hoạch** | **Ngân sách** | Phong bì tháng tự **cộng dồn chi tiêu cây cha–con**, `Burn Rate`/ngày (xử lý chuẩn tháng tương lai & hoàn tiền), dự phóng cuối tháng, `Rollover` & cảnh báo vượt mức. |
| **Kế hoạch** | **Định kỳ** | Hoạt động ngay cả khi chỉ có 1 ví, `SmartDateInput`, ghi sổ 1 chạm nguyên tử (chống bấm đúp), bỏ qua kỳ, tạm dừng/kích hoạt & phân trang. |
| **Tài sản & Nợ** | **Thẻ & Nợ** | Hạn mức & hạn mức khả dụng (bảo toàn trả dư), ngày sao kê/đến hạn **1–31**, APR, trả góp, thanh toán tách gốc–lãi 1 chạm & mô phỏng **Snowball vs Avalanche** (cảnh báo `IsUnpayable`). |
| **Tài sản & Nợ** | **Tài sản ròng & Tiết kiệm** | **Vòng đời Sổ tiết kiệm** (rút tất toán / tái tục gốc / tái tục gốc+lãi / tất toán sớm, chống bấm trùng), `AllocationBarChart`, cập nhật giá tài sản đầu tư & tiền mã hóa tới **8 chữ số thập phân**. |
| **Tài sản & Nợ** | **Dự báo & What-If** | Dự phóng 3 / 6 / 12 tháng, tự cộng dòng tiền đáo hạn sổ tiết kiệm, chống đếm trùng tháng hiện tại, `Safety Buffer`, `ForecastLineChart` có trục Y & vùng rê chuột rộng. |
| **Công cụ** | **Nhập sao kê CSV/XLSX** | RFC-4180 CSV nhiều dòng, đọc ô số XLSX nguyên bản, nhận diện UTF-8/UTF-16/Win-1258, ngày kèm giờ, số âm `(500,000)`, chống trùng `SHA-256` giữ giao dịch cùng ngày, hoàn tác trọn lô & Auto-Rules chống ReDoS (`100ms`). |
| **Công cụ** | **Kho hóa đơn** | Ảnh/PDF mã hóa `AES-256-GCM` với **LRU `20 MB`**, kiểm tra SHA-256 khi giải mã & xem trước PDF **trực tiếp trong bộ nhớ** (không để lại tệp tạm). |
| **Hệ thống** | **Cài đặt Hub (5 Tabs)** | *Chung* · *Đa két* (tạo két mới trực tiếp với PIN + Recovery Key + mẫu ví) · *Sao lưu & Bảo mật* (`.lvbackup` atomic rollback, CSV, Audit Logs) · *Nhật ký & Chẩn đoán* · *Giới thiệu & Cập nhật* (hiển thị duy nhất bản phát hành mới nhất + Auto-Update). |
| **Hệ thống** | **Khóa két** | PIN 6 số (`PBKDF2-HMAC-SHA512`), khóa lũy tiến chống chỉnh đồng hồ, Windows Hello, Recovery Key & tự khóa khi rảnh. |

---

## Obsidian Vault Design System

| Token | Light Mode (Warm Paper) | Dark Mode (Obsidian) | Vai trò |
| :--- | :---: | :---: | :--- |
| **Canvas** | `#F7F5F0` | `#0E0F12` | Nền chính êm mắt, tương phản cao |
| **Brand Accent** | `#1E3A5F` (Navy) | `#3B82F6` (Sapphire) | Hành động chính & liên kết |
| **Primary / Danger** | `#047857` / `#BE123C` | `#047857` / `#BE123C` | Nút hành động đạt chuẩn tương phản **WCAG AA** |
| **Signature** | `#9A6B2F` (Brass) | `#D4A55A` (Burnished Brass) | Điểm nhấn tài chính, badge & viền tinh tế |

- **Fluent Motion & Accessibility:** Ngăn chi tiết trượt mượt bằng GPU (`Vector3Transition`, bấm `Esc` đóng & khôi phục focus), `SkeletonBlock` pulse animation tôn trọng **Reduced Motion** của Windows, khôi phục đúng trạng thái phóng to cửa sổ, và **100% nút biểu tượng có `AutomationProperties.Name`**.
- **Floating Toast (`ToastHostControl`):** Thông báo nổi góc dưới phải (`ThemeShadow`, dải nhấn semantic 4px, đếm ngược, **hover-to-pause**, tối đa 3 toast, tự giãn ngang `< 680px`).
- **Chống giật 0 flicker:** `PageStatePresenter` giữ nguyên nội dung khi refresh kèm thanh tiến trình `2px` nổi trên đỉnh + fade-in `160ms`; `BatchObservableCollection` cập nhật tối thiểu tại chỗ (diff in-place, không nhảy cuộn).
- **i18n Cached (`vi` / `en`):** `LocalizationService` dùng `ConcurrentDictionary` cache theo ngôn ngữ, **`738` keys** đồng bộ 100% giữa `vi`, `en` và mã C#.

---

## Phím tắt

| Tổ hợp | Tác dụng |
| :--- | :--- |
| `Ctrl + K` | Command Palette (tìm nhanh trang / lệnh) |
| `Ctrl + N` | **`QuickTransactionDialog`** (Chi tiêu / Thu nhập / Chuyển khoản) |
| `Ctrl + F` | Focus ô tìm kiếm |
| `Ctrl + L` | Khóa két ngay |
| `Ctrl + Shift + M` | Ẩn / Hiện số tiền (**Privacy Mask**) |
| `F5` | Làm mới dữ liệu |
| `Esc` | Đóng drawer chi tiết |

---

## Bắt đầu nhanh

```powershell
# Chạy ứng dụng (1 lệnh)
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1

# Hoặc build & chạy toàn bộ 139 bài test (Architecture + Unit + Integration)
dotnet build LedgerVault.sln -c Debug
dotnet test LedgerVault.sln -c Debug --no-build

# Đóng gói bộ cài Windows (Inno Setup win-x64 + SHA256SUMS.txt)
powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1
```

<details>
<summary><b>Xem cây thư mục & các lệnh Audit / Publish chi tiết</b></summary>

```text
LedgerVault/
├── database/              # SQLite WAL / SQLCipher append-only migrations (0001–0004) & seeds
├── docs/                  # PRD, Schema, Security, Design System, ADRs & assets/
├── installer/             # Inno Setup script (LedgerVault.iss) & installer assets
├── releases/              # User-facing release notes (v1.0.0–v1.4.0) & releases.json
├── scripts/               # dev.ps1, verify.ps1, preflight.ps1, build-installer.ps1
├── Strings/{vi,en}/       # 738 synchronized i18n resource keys
├── src/
│   ├── LedgerVault.Domain/
│   ├── LedgerVault.Application/
│   ├── LedgerVault.Infrastructure/
│   └── LedgerVault.App.WinUI/
└── tests/                 # Architecture (5) · Unit (108) · Integration (26)
```

```powershell
# Cổng kiểm tra chất lượng & audit
.\scripts\verify.ps1
powershell -ExecutionPolicy Bypass -File .\.agents\skills\i18n-sync\scripts\check-i18n-sync.ps1
powershell -ExecutionPolicy Bypass -File .\.agents\skills\desktop-ui-feature\scripts\check-xaml-tokens.ps1
powershell -ExecutionPolicy Bypass -File .\.agents\skills\db-migration-safe\scripts\check-migration-types.ps1

# Publish Self-Contained win-x64
dotnet publish src\LedgerVault.App.WinUI\LedgerVault.App.WinUI.csproj `
  -c Release -r win-x64 -p:Platform=x64 --self-contained true -o artifacts\publish\win-x64
```

</details>

---

## Bảo mật cấp két sắt

- **Zero Plaintext DB:** Mỗi két dùng một file SQLCipher `AES-256` chế độ WAL tách biệt.
- **Windows DPAPI (`CurrentUser`):** Bảo vệ khóa gốc & verifier mã PIN ngoài mã nguồn.
- **PIN & Anti-Tamper Lockout:** `PBKDF2-HMAC-SHA512` + so sánh hằng thời gian, đếm khóa lũy tiến gắn liền đồng hồ đơn điệu (`Environment.TickCount64`, chống chỉnh đồng hồ Windows), Recovery Key hiển thị duy nhất 1 lần.
- **Atomic Backup/Restore & ZIP-Bomb Guard:** Tự động `VACUUM INTO` mã hóa trước migration; sao lưu `.lvbackup` bằng `AES-256-GCM` với giới hạn giải nén chống ZIP-bomb, kiểm tra `PRAGMA quick_check(1)` và tự rollback toàn bộ nếu lỗi ổ đĩa.
- **In-Memory PDF & Receipt Integrity:** Xem trước hóa đơn PDF trực tiếp trong bộ nhớ không để lại tệp tạm trên đĩa; kiểm tra SHA-256 mỗi lần giải mã hóa đơn.
- **Path, Log & Auto-Update Hygiene:** `SafePathValidator` chặn UNC, device path, symlink/junction & tên thiết bị nhiều dấu chấm; `SensitiveDataMasker` che đệ quy secret/PIN/exception; `AppUpdateService` giới hạn tên miền GitHub chính thức và kiểm tra lại SHA-256 ngay trước khi khởi chạy bộ cài.

---

## CI/CD & Tài liệu

- **CI/CD:** [ci.yml](.github/workflows/ci.yml) chạy `verify.ps1` trên `windows-latest` · [release.yml](.github/workflows/release.yml) tự động đóng gói bộ cài `Inno Setup win-x64` + `SHA256SUMS.txt` khi push tag `v*.*.*`.
- **Docs:** [Brief](docs/00-project-brief.md) · [PRD](docs/01-prd-functional-specs.md) · [Security](docs/02-security-privilege-rbac.md) · [Schema](docs/03-database-storage-schema.md) · [API/Errors](docs/04-ipc-api-contract-errors.md) · [Design System](docs/05-design-system-ui-spec.md) · [Blueprint](docs/06-page-by-page-blueprint.md) · [Roadmap](docs/07-roadmap-implementation.md) · [CHANGELOG](CHANGELOG.md) · [AGENTS](AGENTS.md)
