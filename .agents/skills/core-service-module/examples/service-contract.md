# Example — Result<T, AppError> Service Method Signature

```csharp
public interface ILedgerService
{
    Task<Result<JournalEntryDto>> PostEntryAsync(
        PostEntryCommand command,
        CancellationToken ct = default);
}
```

- Không ném exception cho lỗi nghiệp vụ (`LEDGER_UNBALANCED`, `LEDGER_RECONCILED_LOCKED`).
- Dùng `long` (`amount_minor`) và `decimal` (`exchange_rate_snapshot`).
- Truyền `ct` tới toàn bộ lệnh SQLite và `SemaphoreSlim.WaitAsync(ct)`.
