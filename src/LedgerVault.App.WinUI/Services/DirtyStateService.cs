using LedgerVault.App.WinUI.Controls.Shared;
using Microsoft.UI.Xaml;

namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Tracks unsaved form changes on the currently active page and guards navigation/window teardown.
/// </summary>
public sealed class DirtyStateService(DialogService dialogService)
{
    private string? _ownerPageKey;
    private Func<Task<bool>>? _saveCallback;

    public bool IsDirty { get; private set; }
    public string? OwnerPageKey => _ownerPageKey;

    public event EventHandler<bool>? DirtyStateChanged;

    public void MarkDirty(string ownerPageKey, Func<Task<bool>>? saveCallback = null)
    {
        _ownerPageKey = ownerPageKey;
        _saveCallback = saveCallback;
        if (!IsDirty)
        {
            IsDirty = true;
            DirtyStateChanged?.Invoke(this, true);
        }
    }

    public void Clear(string? ownerPageKey = null)
    {
        if (ownerPageKey is not null && !string.Equals(_ownerPageKey, ownerPageKey, StringComparison.Ordinal))
        {
            return;
        }

        _ownerPageKey = null;
        _saveCallback = null;
        if (IsDirty)
        {
            IsDirty = false;
            DirtyStateChanged?.Invoke(this, false);
        }
    }

    public async Task<bool> CanLeaveCurrentPageAsync(XamlRoot? xamlRoot)
    {
        if (!IsDirty || xamlRoot is null)
        {
            return true;
        }

        var discard = await dialogService.ConfirmDiscardDirtyAsync(xamlRoot);
        if (discard)
        {
            Clear();
            return true;
        }

        return false;
    }

    public async Task<bool> TrySaveCurrentAsync()
    {
        if (_saveCallback is null)
        {
            return false;
        }

        var saved = await _saveCallback();
        if (saved)
        {
            Clear();
        }

        return saved;
    }
}
