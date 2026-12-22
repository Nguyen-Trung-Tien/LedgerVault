# Ma trận chọn Version Template

| Loại thay đổi | Ví dụ phiên bản | Có Breaking Change? | Có Migration DB? | Template | Độ dài mục tiêu |
| :--- | :--- | :---: | :---: | :--- | :--- |
| Ra mắt chính thức | `1.0.0` | Baseline | Initial | `v1.0-ga-launch.md` | Trung bình – Đầy đủ |
| Thêm tính năng mới | `1.1.0`, `1.3.0` | Không | Tùy chọn (append-only) | `v1.1-feature-update.md` | Ngắn – Trung bình |
| Tối ưu hiệu năng / UX | `1.2.0`, `1.4.0` | Không | Hiếm khi | `v1.2-polish-perf.md` | Dạng bảng số liệu |
| Nâng cấp kiến trúc lớn | `2.0.0`, `3.0.0` | **Có** | **Có** | `v2.0-major-upgrade.md` | Đầy đủ + Checklist |
| Vá lỗi khẩn cấp | `1.0.1`, `1.1.2` | Không | Không | `v1.x.y-hotfix.md` | Cực ngắn (<= 25 dòng) |

## Quy tắc chống trùng lặp giữa các version
- Không lặp lại cùng một đoạn mở bài giữa 2 bản phát hành liên tiếp.
- Với `v1.2` (Perf/Polish), **mọi con số tốc độ/RAM phải là số đo thật**, không điền ước lượng.
- Với `v2.0`, bắt buộc nêu rõ cách **backup** và **rollback** trước khi nhắc tới tính năng mới.
- Với `hotfix`, bỏ qua phần giới thiệu chung và đi thẳng vào **Triệu chứng → Nguyên nhân → Cách vá**.
