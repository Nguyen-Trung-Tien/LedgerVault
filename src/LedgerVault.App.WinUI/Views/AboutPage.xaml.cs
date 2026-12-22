using System.Reflection;
using System.Runtime.InteropServices;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class AboutPage : Page
{
    private readonly LocalizationService _loc;
    private readonly IAppUpdateService _updateService;
    private readonly IVaultService _vaultService;
    private CancellationTokenSource? _updateCts;

    public AboutPage()
    {
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _updateService = App.Services.GetRequiredService<IAppUpdateService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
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
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = null;
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalizedText);
    }

    private static string GetCurrentVersionString()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        return version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    private void ApplyLocalizedText()
    {
        var versionStr = GetCurrentVersionString();

        VersionBadgeText.Text = $"v{versionStr}";
        SubtitleText.Text = _loc.GetString("App.Subtitle", "Local-First Personal Wealth & Cashflow OS");
        UpdateStatusText.Text = _loc.GetString("About.UpdateStatus", "Manual Check");
        UpdatesHeadingText.Text = _loc.GetString("About.UpdatesHeading", "Updates & Runtime Environment");
        RuntimeLabelText.Text = _loc.GetString("About.RuntimeLabel", "RUNTIME");
        RuntimeValueText.Text = $".NET {Environment.Version} ({RuntimeInformation.OSArchitecture})";
        ChannelLabelText.Text = _loc.GetString("About.ChannelLabel", "UPDATE CHANNEL");
        ChannelValueText.Text = _loc.GetString("About.ChannelValue", "Stable (Inno Setup Silent Update)");
        CheckUpdatesLabel.Text = _loc.GetString("About.CheckUpdates", "Check for Updates");
        UpdateNoteText.Text = _loc.GetString(
            "About.UpdateNote",
            "Vault data inside %LocalAppData%\\LedgerVault\\vaults\\ is always preserved across updates and uninstalls.");
        CopyrightText.Text = _loc.GetString(
            "About.Copyright",
            "© 2026 LedgerVault. Local-first personal wealth software — zero telemetry.");
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();
        var ct = _updateCts.Token;

        CheckUpdatesButton.IsEnabled = false;
        UpdateProgressRing.IsActive = true;
        UpdateInfoBar.IsOpen = false;

        try
        {
            var result = await _updateService.CheckForUpdatesAsync(GetCurrentVersionString(), ct);
            if (!result.IsSuccess || result.Value is null)
            {
                UpdateInfoBar.Severity = InfoBarSeverity.Warning;
                UpdateInfoBar.Title = _loc.GetString("About.CheckFailedTitle", "Update check unavailable");
                UpdateInfoBar.Message = _loc.GetString("About.CheckFailedMessage", "Could not reach the release server. Verify internet access or try again later.");
                UpdateInfoBar.IsOpen = true;
                return;
            }

            var info = result.Value;
            if (!info.IsUpdateAvailable)
            {
                UpdateStatusText.Text = _loc.GetString("About.UpToDate", "Up to date");
                UpdateInfoBar.Severity = InfoBarSeverity.Success;
                UpdateInfoBar.Title = _loc.GetString("About.UpToDate", "Up to date");
                UpdateInfoBar.Message = $"LedgerVault v{info.CurrentVersion}";
                UpdateInfoBar.IsOpen = true;
                return;
            }

            UpdateInfoBar.Severity = InfoBarSeverity.Informational;
            UpdateInfoBar.Title = _loc.GetString("About.UpdateAvailableTitle", "Update available");
            UpdateInfoBar.Message = $"v{info.LatestVersion} ({info.AssetFileName}) — SHA-256 verification enabled.";
            UpdateInfoBar.IsOpen = true;

            var downloadRes = await _updateService.DownloadAndVerifyInstallerAsync(info, progress: null, ct);
            if (!downloadRes.IsSuccess || string.IsNullOrWhiteSpace(downloadRes.Value))
            {
                UpdateInfoBar.Severity = InfoBarSeverity.Error;
                UpdateInfoBar.Title = _loc.GetString("About.DownloadFailedTitle", "Update verification failed");
                UpdateInfoBar.Message = _loc.GetString("About.DownloadFailedMessage", "Download or SHA-256 verification failed. The file was discarded for safety.");
                UpdateInfoBar.IsOpen = true;
                return;
            }

            var activeVaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            _ = await _updateService.PrepareAndLaunchSilentInstallerAsync(
                downloadRes.Value,
                activeVaultId,
                App.ReleaseSingleInstanceLock,
                ct);
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly on navigation away.
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
            UpdateProgressRing.IsActive = false;
        }
    }
}
