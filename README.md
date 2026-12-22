<div align="center">

<img src="src/LedgerVault.App.WinUI/Assets/logo-mark-128.png" alt="LedgerVault Logo" width="84" height="84" />

# LedgerVault

### Personal Wealth & Cashflow OS — Windows 11 Native

<sub>**Local-First** · **AES-256 SQLCipher** · **Double-Entry Integer Accounting** · **Obsidian Vault Design System**</sub>

<p>
  <img src="https://img.shields.io/badge/.NET-10.0%20LTS-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10 LTS" />
  <img src="https://img.shields.io/badge/UI-WinUI%203-0078D4?style=flat-square&logo=windows11&logoColor=white" alt="WinUI 3" />
  <img src="https://img.shields.io/badge/Encryption-SQLCipher%20AES--256-9A6B2F?style=flat-square&logo=sqlite&logoColor=white" alt="SQLCipher AES-256" />
  <img src="https://img.shields.io/badge/Architecture-Clean%20%2B%20MVVM-1E3A5F?style=flat-square" alt="Clean Architecture" />
  <img src="https://img.shields.io/badge/i18n-vi%20%7C%20en%20(277%20keys)-10B981?style=flat-square" alt="i18n" />
  <img src="https://img.shields.io/badge/Responsive-640%C3%97560%2B-3B82F6?style=flat-square" alt="Responsive" />
  <img src="https://img.shields.io/badge/Tests-40%2F40%20Passed-22C55E?style=flat-square" alt="Tests Passed" />
</p>

<img src="docs/assets/ledgervault-hero.jpg" alt="LedgerVault Obsidian Vault Architecture Banner" width="100%" />

<p>
  <a href="#kiến-trúc-hệ-thống">Kiến trúc</a> •
  <a href="#tính-năng-đầy-đủ">Tính năng</a> •
  <a href="#obsidian-vault-design-system">Design System</a> •
  <a href="#bắt-đầu-nhanh">Bắt đầu nhanh</a> •
  <a href="#bảo-mật-cấp-két-sắt">Bảo mật</a>
</p>

</div>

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
| **Hằng ngày** | **Tổng quan** | Net Worth, Runway, Savings Rate, DTI, `CashflowBarChart` 6 tháng, `SparklineChart` & Action Rail. |
| **Hằng ngày** | **Sổ giao dịch** | **`QuickTransactionDialog`** (`Chi / Thu / Chuyển khoản`), tạo nhanh danh mục tại chỗ, Khóa đối soát (`Reconcile`), Đảo/Hủy bút toán, `FilterChipBar`, tìm tức thì & **`PaginationBar`**. |
| **Kế hoạch** | **Tài khoản & Ví** | Tạo, **Sửa**, **Lưu trữ/Khôi phục**, và **Xóa vĩnh viễn an toàn** (chặn xóa khi đã có bút toán). |
| **Kế hoạch** | **Danh mục** | CRUD đầy đủ Thu/Chi, icon `Segoe Fluent Icons`, cờ thiết yếu, lọc chip, phân trang & bảo vệ khóa ngoại. |
| **Kế hoạch** | **Ngân sách** | Hạn mức phong bì tháng, `Burn Rate`/ngày, dự phóng cuối tháng, `Rollover` & cảnh báo vượt mức. |
| **Kế hoạch** | **Định kỳ** | Hoạt động ngay cả khi chỉ có **1 ví**, `CurrencyInput`, `CalendarDatePicker`, ghi sổ 1 chạm, bỏ qua kỳ, xác nhận xóa & phân trang. |
| **Tài sản & Nợ** | **Thẻ & Nợ** | Hạn mức, ngày sao kê/đến hạn, APR, trả góp & mô phỏng **Snowball vs Avalanche**. |
| **Tài sản & Nợ** | **Tài sản ròng** | `AllocationBarChart`, lãi/lỗ chưa thực hiện & cập nhật giá (`Mark Price`). |
| **Tài sản & Nợ** | **Dự báo & What-If** | Dự phóng 3 / 6 / 12 tháng, `Safety Buffer`, `ForecastLineChart` & bật/tắt kịch bản tức thì. |
| **Công cụ** | **Nhập sao kê CSV** | **`FileOpenPicker`**, map cột responsive, chống trùng `SHA-256`, Auto-Rules chống ReDoS (`100ms`). |
| **Công cụ** | **Kho hóa đơn** | Ảnh/PDF mã hóa `AES-256-GCM` với bộ đệm **LRU `20 MB`**. |
| **Hệ thống** | **Cài đặt Hub (5 Tabs)** | *Chung* · *Đa két* · *Sao lưu & Bảo mật* (`.lvbackup`, CSV, Recovery Key, Audit Logs) · *Nhật ký & Chẩn đoán* · *Giới thiệu & Cập nhật*. |
| **Hệ thống** | **Khóa két** | PIN 6 số (`PBKDF2-HMAC-SHA512`), khóa lũy tiến, Windows Hello, Recovery Key & tự khóa khi rảnh. |

---

## Obsidian Vault Design System

| Token | Light Mode (Warm Paper) | Dark Mode (Obsidian) | Vai trò |
| :--- | :---: | :---: | :--- |
| **Canvas** | `#F7F5F0` | `#0E0F12` | Nền chính êm mắt, tương phản cao |
| **Brand Accent** | `#1E3A5F` (Navy) | `#3B82F6` (Sapphire) | Hành động chính & liên kết |
| **Signature** | `#9A6B2F` (Brass) | `#D4A55A` (Burnished Brass) | Điểm nhấn tài chính, badge & viền tinh tế |

- **Floating Toast (`ToastHostControl`):** Thông báo nổi góc dưới phải (`ThemeShadow`, dải nhấn semantic 4px, đếm ngược, **hover-to-pause**, tối đa 3 toast, tự giãn ngang `< 680px`).
- **Chống giật 0 flicker:** `PageStatePresenter` giữ nguyên nội dung khi refresh kèm thanh tiến trình `2px` nổi trên đỉnh + fade-in `160ms`; `BatchObservableCollection` cập nhật nguyên tử bằng 1 event `Reset`.
- **i18n Cached (`vi` / `en`):** `LocalizationService` dùng `ConcurrentDictionary` cache theo ngôn ngữ, **`277` keys** đồng bộ 100% (kể cả `PaginationBar` live-switch).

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

# Hoặc build & chạy toàn bộ 40 bài test (Architecture + Unit + Integration)
dotnet build LedgerVault.sln -c Debug
dotnet test LedgerVault.sln -c Debug --no-build
```

<details>
<summary><b>Xem cây thư mục & các lệnh Audit / Publish chi tiết</b></summary>

```text
LedgerVault/
├── database/              # SQLite WAL / SQLCipher migrations & idempotent seeds
├── docs/                  # PRD, Schema, Security, Design System, ADRs & assets/
├── installer/             # Inno Setup script & installer assets
├── scripts/               # dev.ps1, verify.ps1, preflight.ps1, build-installer.ps1
├── Strings/{vi,en}/       # 277 synchronized i18n resource keys
├── src/
│   ├── LedgerVault.Domain/
│   ├── LedgerVault.Application/
│   ├── LedgerVault.Infrastructure/
│   └── LedgerVault.App.WinUI/
└── tests/                 # Architecture (4) · Unit (30) · Integration (6)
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
- **PIN & Recovery Key:** `PBKDF2-HMAC-SHA512` + so sánh hằng thời gian, khóa lũy tiến sau 5 lần sai, Recovery Key hiển thị duy nhất 1 lần.
- **Snapshot & `.lvbackup`:** Tự động `VACUUM INTO` mã hóa trước migration; sao lưu `.lvbackup` độc lập bằng `AES-256-GCM`.
- **Log & Memory Hygiene:** `SensitiveDataMasker` che secret/PIN/số tiền; xóa bộ đệm nhạy cảm với `CryptographicOperations.ZeroMemory`; kiểm tra đường dẫn qua `SafePathValidator`.

---

## CI/CD & Tài liệu

- **CI/CD:** [ci.yml](.github/workflows/ci.yml) chạy `verify.ps1` trên `windows-latest` · [release.yml](.github/workflows/release.yml) tự động đóng gói `win-x64` ZIP + `SHA256SUMS.txt` khi push tag `v*.*.*`.
- **Docs:** [Brief](docs/00-project-brief.md) · [PRD](docs/01-prd-functional-specs.md) · [Security](docs/02-security-privilege-rbac.md) · [Schema](docs/03-database-storage-schema.md) · [API/Errors](docs/04-ipc-api-contract-errors.md) · [Design System](docs/05-design-system-ui-spec.md) · [Blueprint](docs/06-page-by-page-blueprint.md) · [Roadmap](docs/07-roadmap-implementation.md) · [CHANGELOG](CHANGELOG.md) · [AGENTS](AGENTS.md)
