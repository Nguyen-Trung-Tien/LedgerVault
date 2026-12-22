---
name: db-migration-safe
description: Author and validate an append-only SQLite/SQLCipher schema migration with pre-migration backup, zero REAL/float columns, indexes, and idempotent seed.
---

# Skill: Safe DB Migration

## Khi nào sử dụng
Khi thay đổi cấu trúc bảng, index, trigger hoặc seed data trong `LedgerVault.Infrastructure`.

## Quy trình bắt buộc
1. **Cấm sửa file migration cũ:** Luôn tạo file mới đánh số tăng dần (`000X_short_name.sql`).
2. **Kiểm tra kiểu dữ liệu tiền tệ:**
   - Chỉ dùng `INTEGER` (đơn vị tiền tệ nhỏ nhất) hoặc `TEXT` chuẩn `decimal`.
   - **Cấm tuyệt đối** `REAL`, `FLOAT`, `DOUBLE`.
3. **Cập nhật Schema & ERD:** Đồng bộ `docs/03-database-storage-schema.md`.
4. **Bảo vệ toàn vẹn:**
   - Bảng nghiệp vụ có cột `version INTEGER NOT NULL DEFAULT 1` nếu cần Optimistic Locking.
   - Giữ trigger append-only trên `audit_logs`.
   - Seed dữ liệu dùng `INSERT OR IGNORE` với ID cố định (idempotent).
5. **An toàn Runtime:** Đảm bảo `MigrationRunner` tạo bản backup `VACUUM INTO` trước khi chạy và bọc toàn bộ migration trong `BEGIN IMMEDIATE ... COMMIT` (rollback khi lỗi).
6. **Integration Test:**
   - Test nâng cấp từ `v{N-1}` → `v{N}` trên DB mẫu đã mã hóa SQLCipher.
   - Test chạy migration lần 2 không lỗi (idempotent).
