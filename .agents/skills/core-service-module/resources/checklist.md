# Checklist — Core Service Module

- [ ] Domain không import WinUI/SQLite.
- [ ] Không `float`/`double`/`REAL` cho tiền tệ hoặc tỷ giá.
- [ ] Có `exchange_rate_snapshot` (`TEXT`/`decimal`) khi giao dịch khác `base_currency`.
- [ ] Trả `Result<T, AppError>` ánh xạ 1-1 `i18n`.
- [ ] Ghi `audit_logs` cho thao tác tài chính nhạy cảm.
- [ ] Unit tests bao gồm happy-path, validation error, optimistic lock conflict, cancellation.
