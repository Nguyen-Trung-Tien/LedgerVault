# Example — Safe Append-Only Migration Template

```sql
-- 0002_add_account_note.sql
-- Pre-migration backup is created automatically by MigrationRunner via VACUUM INTO.
ALTER TABLE accounts ADD COLUMN note TEXT NULL;
```

- Tiền tệ: luôn `INTEGER` (minor units).
- Tỷ giá/lãi suất/số lượng: luôn `TEXT` (decimal invariant culture).
- Cấm sửa file migration cũ đã phát hành.
