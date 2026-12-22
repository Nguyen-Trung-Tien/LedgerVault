using System.Collections.Concurrent;
using System.Globalization;
using LedgerVault.Application.Common;
using Microsoft.Windows.ApplicationModel.Resources;

namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Runtime i18n lookup backed by Strings/{vi|en}/Resources.resw with per-language in-memory caching.
/// Supports instant language switching without restarting the app and eliminates repeated WinRT PRI lookups.
/// </summary>
public sealed class LocalizationService
{
    private readonly ResourceManager _resourceManager = new();
    private readonly ResourceContext _resourceContext;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _cacheByLang = new(StringComparer.Ordinal);
    private ConcurrentDictionary<string, string> _activeCache = new(StringComparer.Ordinal);
    private string _currentLanguage = "vi";

    public event EventHandler<string>? LanguageChanged;

    public LocalizationService()
    {
        _resourceContext = _resourceManager.CreateResourceContext();
        ApplyLanguage("vi", notify: false);
    }

    public string CurrentLanguage => _currentLanguage;

    public CultureInfo CurrentCulture =>
        string.Equals(_currentLanguage, "en", StringComparison.Ordinal)
            ? CultureInfo.GetCultureInfo("en-US")
            : CultureInfo.GetCultureInfo("vi-VN");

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

        if (_activeCache.TryGetValue(resourceKey, out var cached))
        {
            return cached.Length > 0 ? cached : (fallback ?? resourceKey);
        }

        var resolved = ResolveFromPri(resourceKey);
        if (!string.IsNullOrEmpty(resolved))
        {
            _activeCache[resourceKey] = resolved;
            return resolved;
        }

        // Cache negative lookup as empty string so missing keys don't repeatedly hit WinRT PRI.
        _activeCache[resourceKey] = string.Empty;
        return fallback ?? resourceKey;
    }

    public string Format(string resourceKey, string fallback, params object[] args)
    {
        var template = GetString(resourceKey, fallback);
        try
        {
            return string.Format(CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public string GetErrorMessage(AppError error) =>
        GetString(error.I18nKey, error.Code);

    public string GetErrorMessage(string i18nKey, string fallback) =>
        GetString(i18nKey, fallback);

    private string? ResolveFromPri(string resourceKey)
    {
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
            // Never crash UI on missing resource key; fall back to caller fallback or key name.
        }

        return null;
    }

    private void ApplyLanguage(string normalized, bool notify)
    {
        _currentLanguage = normalized;
        _resourceContext.QualifierValues["Language"] = normalized;
        _activeCache = _cacheByLang.GetOrAdd(normalized, _ => new ConcurrentDictionary<string, string>(StringComparer.Ordinal));
        if (notify)
        {
            LanguageChanged?.Invoke(this, normalized);
        }
    }
}
