namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Singleton state coordinating numeric Privacy Masking (Ctrl+Shift+M) across all views.
/// </summary>
public sealed class PrivacyMaskService
{
    public const string MaskedDisplay = "••••••";

    private int _isMasked;

    public event EventHandler<bool>? MaskChanged;

    public bool IsMasked => Volatile.Read(ref _isMasked) != 0;

    public void SetMasked(bool isMasked)
    {
        var next = isMasked ? 1 : 0;
        if (Interlocked.Exchange(ref _isMasked, next) != next)
        {
            MaskChanged?.Invoke(this, isMasked);
        }
    }

    public bool Toggle()
    {
        var next = !IsMasked;
        SetMasked(next);
        return next;
    }

    public string Apply(string formattedValue) => IsMasked ? MaskedDisplay : formattedValue;
}
