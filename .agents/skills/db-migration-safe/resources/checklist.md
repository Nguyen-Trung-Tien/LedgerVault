# Checklist — Safe DB Migration

- [ ] File mới đánh số tăng dần trong `database/migrations/` (Tier 2: Create-Only).
- [ ] Zero `REAL`/`FLOAT`/`DOUBLE`.
- [ ] Có `exchange_rate_snapshot` (`TEXT`) cho trường đa tiền tệ.
- [ ] Indexes đầy đủ cho truy vấn dashboard/sổ cái.
- [ ] Seed dùng `INSERT OR IGNORE` (idempotent).
- [ ] Đã cập nhật ERD trong `docs/03-database-storage-schema.md`.
