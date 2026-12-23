using LedgerVault.Application.Common;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;

namespace LedgerVault.Application.Interfaces;

public sealed record AccountSummary(
    Account Account,
    long CurrentBalanceMinor);

public sealed record CreateAccountRequest(
    string VaultId,
    string Name,
    AccountType Type,
    AccountSubType SubType,
    string Currency = "VND",
    bool IsLiquid = true,
    long OpeningBalanceMinor = 0,
    string? OpeningDate = null);

public sealed record UpdateAccountRequest(
    string VaultId,
    string AccountId,
    string Name,
    AccountSubType SubType,
    bool IsLiquid,
    int ExpectedVersion);

public interface IAccountService
{
    Task<Result<IReadOnlyList<AccountSummary>>> ListAccountsAsync(
        string vaultId,
        bool includeArchived = false,
        CancellationToken ct = default);

    Task<Result<AccountSummary>> CreateAccountAsync(
        CreateAccountRequest request,
        CancellationToken ct = default);

    Task<Result<AccountSummary>> UpdateAccountAsync(
        UpdateAccountRequest request,
        CancellationToken ct = default);

    Task<Result<Account>> SetArchivedAsync(
        string vaultId,
        string accountId,
        bool isArchived,
        int expectedVersion,
        CancellationToken ct = default);

    Task<Result<Unit>> DeleteAccountAsync(
        string vaultId,
        string accountId,
        int expectedVersion,
        CancellationToken ct = default);

    Task<Result<Unit>> ForceDeleteAccountWithEntriesAsync(
        string vaultId,
        string accountId,
        int expectedVersion,
        CancellationToken ct = default);
}
