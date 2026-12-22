using LedgerVault.Application.Common;
using Microsoft.Windows.ApplicationModel.Resources;

namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Runtime i18n lookup backed by Strings/{vi|en}/Resources.resw.
/// Supports instant language switching without restarting the app.
/// </summary>
public sealed class LocalizationService
{
    private readonly ResourceManager _resourceManager = new();
    private readonly ResourceContext _resourceContext;
    private string _currentLanguage = "vi";

    public event EventHandler<string>? LanguageChanged;

    public LocalizationService()
    {
        _resourceContext = _resourceManager.CreateResourceContext();
        ApplyLanguage("vi", notify: false);
    }

    public string CurrentLanguage => _currentLanguage;

    public void SetLanguage(string language)
    {
        var normalized = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "vi";
        if (string.Equals(_currentLanguage, normalized, StringComparison.Ordinal))
        {
            return;
        }

        ApplyLanguage(normalized, notify: true);
    }

    public string GetString(string resourceKey, string? fallback = null)
    {
        if (string.IsNullOrWhiteSpace(resourceKey))
        {
            return fallback ?? string.Empty;
        }

        try
        {
            var candidate = _resourceManager.MainResourceMap.TryGetValue(
                $"Resources/{resourceKey.Replace('.', '/')}",
                _resourceContext);
            if (candidate is not null && !string.IsNullOrEmpty(candidate.ValueAsString))
            {
                return candidate.ValueAsString;
            }

            // Fallback lookup with literal dot key name (ResX / WinUI PRI format)
            var direct = _resourceManager.MainResourceMap.TryGetValue(
                $"Resources/{resourceKey}",
                _resourceContext);
            if (direct is not null && !string.IsNullOrEmpty(direct.ValueAsString))
            {
                return direct.ValueAsString;
            }
        }
        catch
        {
            // Never crash UI on missing resource key; fall back to key name.
        }

        return fallback ?? resourceKey;
    }

    public string GetErrorMessage(AppError error) =>
        GetString(error.I18nKey, error.Code);

    public string GetErrorMessage(string i18nKey, string fallback) =>
        GetString(i18nKey, fallback);

    private void ApplyLanguage(string normalized, bool notify)
    {
        _currentLanguage = normalized;
        _resourceContext.QualifierValues["Language"] = normalized;
        if (notify)
        {
            LanguageChanged?.Invoke(this, normalized);
        }
    }
}
