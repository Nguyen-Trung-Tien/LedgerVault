using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed partial class AppLockViewModel : ObservableObject, IDisposable
{
    private readonly IVaultService _vaultService;
    private readonly IAppLockService _appLockService;
    private readonly LocalizationService _loc;
    private readonly ICorrelationContext _correlation;
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _lockStateCts;
    private CancellationTokenSource? _lockoutCts;
    private PeriodicTimer? _lockoutTimer;

    public ObservableCollection<VaultSummary> Vaults { get; } = [];

    [ObservableProperty] public partial VaultSummary? SelectedVault { get; set; }
    [ObservableProperty] public partial string PinInput { get; set; } = string.Empty;
    [ObservableProperty] public partial string RecoveryKeyInput { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool HasPinConfigured { get; set; }
    [ObservableProperty] public partial bool IsLockedOut { get; set; }
    [ObservableProperty] public partial int RemainingLockoutSeconds { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string CorrelationId { get; set; } = string.Empty;
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasStatusMessage { get; set; }

    public event EventHandler? VaultUnlocked;

    public AppLockViewModel(
        IVaultService vaultService,
        IAppLockService appLockService,
        LocalizationService loc,
        ICorrelationContext correlation)
    {
        _vaultService = vaultService;
        _appLockService = appLockService;
        _loc = loc;
        _correlation = correlation;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        CancelPending();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        IsLoading = true;
        ClearError();
        try
        {
            var listRes = await _vaultService.ListVaultsAsync(ct);
            if (!listRes.IsSuccess || listRes.Value is null)
            {
                ShowError(listRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                return;
            }

            Vaults.Clear();
            foreach (var v in listRes.Value)
            {
                Vaults.Add(v);
            }

            SelectedVault = Vaults.FirstOrDefault(v => string.Equals(v.Id, _vaultService.ActiveVaultId, StringComparison.Ordinal))
                ?? Vaults.FirstOrDefault();

            if (SelectedVault is not null)
            {
                await RefreshLockStateAsync(SelectedVault.Id, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly on navigation away.
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedVaultChanged(VaultSummary? oldValue, VaultSummary? newValue)
    {
        _lockStateCts?.Cancel();
        _lockStateCts?.Dispose();
        _lockStateCts = null;
        ClearError();

        // Only clear typed PIN when switching from one loaded vault to another,
        // NOT during initial startup load (null -> initial vault) which previously caused a 2-attempt PIN bug.
        if (oldValue is not null && !string.Equals(oldValue.Id, newValue?.Id, StringComparison.Ordinal))
        {
            PinInput = string.Empty;
        }

        if (newValue is null)
        {
            return;
        }

        _lockStateCts = new CancellationTokenSource();
        var ct = _lockStateCts.Token;
        _ = SafeRefreshLockStateAsync(newValue.Id, ct);
    }

    private async Task SafeRefreshLockStateAsync(string vaultId, CancellationToken ct)
    {
        try
        {
            await RefreshLockStateAsync(vaultId, ct);
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly on vault switch or navigation away.
        }
    }

    public async Task RefreshLockStateAsync(string vaultId, CancellationToken ct)
    {
        var state = await _appLockService.GetStateAsync(vaultId, ct);
        HasPinConfigured = state.HasPinConfigured;
        RemainingLockoutSeconds = state.RemainingLockoutSeconds;
        IsLockedOut = state.RemainingLockoutSeconds > 0;
        if (IsLockedOut)
        {
            StartLockoutCountdown();
        }
    }

    [RelayCommand]
    public async Task<bool> UnlockWithPinAsync(string? pinOverride = null)
    {
        if (SelectedVault is null || IsBusy || IsLockedOut)
        {
            return false;
        }

        var pinToVerify = pinOverride ?? PinInput;
        IsBusy = true;
        ClearError();
        try
        {
            if (!HasPinConfigured)
            {
                // No PIN configured yet for this vault — allow entering directly.
                await SwitchToSelectedVaultIfNeededAsync();
                VaultUnlocked?.Invoke(this, EventArgs.Empty);
                return true;
            }

            var res = await _appLockService.VerifyPinAndUnlockAsync(SelectedVault.Id, pinToVerify);
            if (!res.IsSuccess)
            {
                PinInput = string.Empty;
                ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.CryptoInvalidPin));
                await RefreshLockStateAsync(SelectedVault.Id, CancellationToken.None);
                return false;
            }

            PinInput = string.Empty;
            await SwitchToSelectedVaultIfNeededAsync();
            VaultUnlocked?.Invoke(this, EventArgs.Empty);
            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task UnlockWithWindowsHelloAsync()
    {
        if (SelectedVault is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            var res = await _appLockService.TryUnlockWithWindowsHelloAsync(SelectedVault.Id);
            if (!res.IsSuccess)
            {
                ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.OsPermHelloUnavailable));
                return;
            }

            await SwitchToSelectedVaultIfNeededAsync();
            VaultUnlocked?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task UnlockWithRecoveryKeyAsync()
    {
        if (SelectedVault is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            var res = await _appLockService.UnlockWithRecoveryKeyAsync(SelectedVault.Id, RecoveryKeyInput);
            if (!res.IsSuccess)
            {
                ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.CryptoInvalidRecoveryKey));
                return;
            }

            RecoveryKeyInput = string.Empty;
            IsLockedOut = false;
            RemainingLockoutSeconds = 0;
            await SwitchToSelectedVaultIfNeededAsync();
            VaultUnlocked?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<Result<CreateVaultResult>> CreateVaultAsync(string name, string currency, string? initialPin)
    {
        ClearError();
        var res = await _vaultService.CreateVaultAsync(new CreateVaultRequest(name, currency, initialPin));
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return res;
        }

        await LoadAsync();
        if (res.Value is not null)
        {
            SelectedVault = Vaults.FirstOrDefault(v => v.Id == res.Value.Vault.Id);
            _ = await _vaultService.SwitchVaultAsync(res.Value.Vault.Id);
        }

        return res;
    }

    public async Task<Result<Unit>> SetOrChangePinAsync(string newPin, string? currentPin)
    {
        if (SelectedVault is null)
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.ValidationRequired);
        }

        ClearError();
        var res = await _appLockService.SetPinAsync(SelectedVault.Id, newPin, currentPin);
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.CryptoInvalidPin));
            return res;
        }

        HasPinConfigured = true;
        StatusMessage = _loc.GetString("Lock.PinSaved", "PIN updated successfully.");
        HasStatusMessage = true;
        return res;
    }

    public async Task<Result<Unit>> DeleteSelectedVaultAsync()
    {
        if (SelectedVault is null)
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.ValidationRequired);
        }

        ClearError();
        var res = await _vaultService.DeleteVaultAsync(SelectedVault.Id);
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return res;
        }

        await LoadAsync();
        return res;
    }

    private async Task SwitchToSelectedVaultIfNeededAsync()
    {
        if (SelectedVault is null)
        {
            return;
        }

        if (!string.Equals(_vaultService.ActiveVaultId, SelectedVault.Id, StringComparison.Ordinal))
        {
            _ = await _vaultService.SwitchVaultAsync(SelectedVault.Id);
        }
    }

    private void StartLockoutCountdown()
    {
        StopLockoutCountdown();
        _lockoutCts = new CancellationTokenSource();
        _lockoutTimer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        _ = RunCountdownAsync(_lockoutTimer, _lockoutCts.Token);
    }

    private void StopLockoutCountdown()
    {
        _lockoutCts?.Cancel();
        _lockoutCts?.Dispose();
        _lockoutCts = null;
        _lockoutTimer?.Dispose();
        _lockoutTimer = null;
    }

    private async Task RunCountdownAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (RemainingLockoutSeconds <= 1)
                {
                    RemainingLockoutSeconds = 0;
                    IsLockedOut = false;
                    ClearError();
                    break;
                }

                RemainingLockoutSeconds--;
                ErrorMessage = $"{_loc.GetErrorMessage(ErrorI18nKeys.CryptoLockedOut, ErrorCodes.CryptoLockedOut)} ({RemainingLockoutSeconds}s)";
                HasError = true;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Cancelled or disposed cleanly on teardown.
        }
    }

    private void ShowError(AppError error)
    {
        ErrorCode = error.Code;
        ErrorMessage = _loc.GetErrorMessage(error);
        CorrelationId = _correlation.CorrelationId;
        HasError = true;
    }

    private void ClearError()
    {
        HasError = false;
        ErrorCode = string.Empty;
        ErrorMessage = string.Empty;
        HasStatusMessage = false;
        StatusMessage = string.Empty;
    }

    private void CancelPending()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        CancelPending();
        _lockStateCts?.Cancel();
        _lockStateCts?.Dispose();
        _lockStateCts = null;
        StopLockoutCountdown();
    }
}
