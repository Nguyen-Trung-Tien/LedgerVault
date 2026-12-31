---
name: version-release-templates
description: Select and author distinct release notes, skill briefs, and change specs tailored to each LedgerVault version (v1.0 GA, v1.1 feature update, v1.2 polish/perf, v2.0 major breaking upgrade, v1.x.y hotfix) so no two versions repeat the same template or tone.
---

# Skill: Version Release Templates

## Khi nào sử dụng
Khi chuẩn bị phát hành phiên bản mới, cập nhật `CHANGELOG.md`, viết release notes, hoặc lập tài liệu kỹ thuật/roadmap cho một version cụ thể của **LedgerVault**.

## Nguyên tắc bắt buộc: Mỗi version viết một kiểu khác nhau
Tuyệt đối **không** copy-paste cùng một khung mẫu rồi chỉ thay số phiên bản. Chọn đúng template theo bản chất của version:

| Version | Tính chất | Template bắt buộc | Giọng văn & cấu trúc đặc trưng |
| :--- | :--- | :--- | :--- |
| **`v1.0` (GA Launch)** | Phát hành chính thức đầu tiên | [v1.0-ga-launch.md](examples/v1.0-ga-launch.md) | **Narrative & Foundation** — giới thiệu sản phẩm, kiến trúc trụ cột, bảo mật mã hóa cục bộ, hướng dẫn bắt đầu nhanh. |
| **`v1.1` (Minor Feature)** | Mở rộng tính năng người dùng | [v1.1-feature-update.md](examples/v1.1-feature-update.md) | **Highlight-Driven** — mở đầu bằng 3 tính năng mới nổi bật nhất, ghi chú tương thích dữ liệu & mẹo sử dụng. |
| **`v1.2` (Polish & Perf)** | Tối ưu hiệu năng, UX & độ ổn định | [v1.2-polish-perf.md](examples/v1.2-polish-perf.md) | **Metrics & Before/After** — bảng so sánh trước/sau (RAM, tốc độ, DPI, layout), tinh chỉnh UX & dọn lỗi vặt. |
| **`v2.0` (Major Upgrade)** | Thay đổi kiến trúc / Breaking change | [v2.0-major-upgrade.md](examples/v2.0-major-upgrade.md) | **Migration-First Executive Brief** — cảnh báo thay đổi phá vỡ tương thích, bảng migration, sao lưu bắt buộc & rollback. |
| **`v1.x.y` (Hotfix / Patch)** | Vá lỗi khẩn cấp, phạm vi hẹp | [v1.x.y-hotfix.md](examples/v1.x.y-hotfix.md) | **Incident Summary** — cực ngắn gọn: Triệu chứng → Nguyên nhân gốc → Cách vá → Xác minh. |

## Quy trình áp dụng
1. Xác định chính xác loại version theo SemVer (`MAJOR.MINOR.PATCH`).
2. Đọc file template tương ứng trong `examples/` và tham khảo [resources/version-matrix.md](resources/version-matrix.md).
3. Đối chiếu thông tin thực tế từ `Directory.Build.props`, `CHANGELOG.md`, `git log` — **không bịa số liệu benchmark**.
4. Kiểm tra khác biệt cấu trúc với version liền trước (không lặp lại tiêu đề, giọng điệu, hay mở bài).
5. Chạy script tạo khung nhanh (tùy chọn):
   ```powershell
   pwsh .agents/skills/version-release-templates/scripts/new-version-note.ps1 -Version 1.1.0 -Type v1.1
   ```
6. Đảm bảo tuân thủ các luật chung của dự án: `0` Emoji trong UI, thuật ngữ `vi`/`en` đồng bộ, không lộ secret/PIN/key trong changelog hoặc log.

## Luật bắt buộc cho Release Notes hướng người dùng cuối (User-Facing)
1. **Tách biệt đối tượng đọc:**
   - `releases/releases.json` (hiển thị trong Cài đặt) và `releases/vX.Y.Z.md` (GitHub Release) viết **100% theo góc nhìn người dùng cuối**: ngắn gọn, dễ hiểu, tập trung vào *"người dùng nhận được gì / hết lỗi gì"*.
   - **Cấm tuyệt đối** thuật ngữ lập trình trong bản dành cho khách: không nhắc tên class/service (`FxRateService`, `BackupRestoreService`, `QuickTransactionDialog`), tên bảng/migration SQL (`Migration 0003`, `exchange_rates`, `PRAGMA quick_check`), mã lỗi `UPPER_SNAKE_CASE` (`SAVINGS_ALREADY_SETTLED`), hay thuật ngữ nội bộ (`P0`, `Phase 1`, `pin.v1`, `LOH`, `CTE`).
   - Chi tiết kỹ thuật, tên class, tên migration và số lượng test chỉ ghi trong `CHANGELOG.md` (dành cho developer).
2. **Trong Cài đặt → Giới thiệu (`AboutPage`):**
   - **Chỉ hiển thị duy nhất 1 phiên bản phát hành mới nhất** (không hiển thị danh sách lịch sử các bản cũ hay `Expander` kéo dài). Người dùng muốn xem các bản cũ hơn sẽ bấm nút **Mở trang phát hành** trên GitHub.
