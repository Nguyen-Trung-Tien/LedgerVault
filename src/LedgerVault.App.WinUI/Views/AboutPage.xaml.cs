using System.Reflection;
using System.Runtime.InteropServices;
using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class AboutPage : Page
{
    private readonly LocalizationService _loc;

    public AboutPage()
    {
        _loc = App.Services.GetRequiredService<LocalizationService>();
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizedText();
        _loc.LanguageChanged += OnLanguageChanged;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        _loc.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalizedText);
    }

    private void ApplyLocalizedText()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        var versionStr = version is null ? "0.1.0" : $"{version.Major}.{version.Minor}.{version.Build}";

        VersionBadgeText.Text = $"v{versionStr}";
        SubtitleText.Text = _loc.GetString("App.Subtitle", "Local-First Personal Wealth & Cashflow OS");
        UpdateStatusText.Text = _loc.GetString("About.UpdateStatus", "Auto-Update Ready");
        UpdatesHeadingText.Text = _loc.GetString("About.UpdatesHeading", "Updates & Runtime Environment");
        RuntimeLabelText.Text = _loc.GetString("About.RuntimeLabel", "RUNTIME");
        RuntimeValueText.Text = $".NET {Environment.Version} ({RuntimeInformation.OSArchitecture})";
        ChannelLabelText.Text = _loc.GetString("About.ChannelLabel", "UPDATE CHANNEL");
        ChannelValueText.Text = _loc.GetString("About.ChannelValue", "Stable (Inno Setup Silent Update)");
        UpdateNoteText.Text = _loc.GetString(
            "About.UpdateNote",
            "Vault data inside %LocalAppData%\\LedgerVault\\vaults\\ is always preserved across updates and uninstalls.");
        CopyrightText.Text = _loc.GetString(
            "About.Copyright",
            "© 2026 LedgerVault. Local-first personal wealth software — zero telemetry.");
    }
}
