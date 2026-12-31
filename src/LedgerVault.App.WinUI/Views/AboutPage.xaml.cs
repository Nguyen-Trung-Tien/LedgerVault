using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Infrastructure.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class AboutPage : Page
{
    private readonly LocalizationService _loc;
    private readonly IAppUpdateService _updateService;
    private readonly IVaultService _vaultService;
    private readonly DialogService _dialogService;
    private CancellationTokenSource? _updateCts;
    private List<ReleaseNoteEntry> _releaseNotes = [];
    private string _latestReleasePageUrl = AppUpdateService.DefaultReleasesPageUrl;

    public AboutPage()
    {
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _updateService = App.Services.GetRequiredService<IAppUpdateService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LoadReleaseNotes();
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
        OpenReleasesLabel.Text = _loc.GetString("About.OpenReleasePage", "Mở trang phát hành");
        UpdateNoteText.Text = _loc.GetString(
            "About.UpdateNote",
            "Vault data inside %LocalAppData%\\LedgerVault\\vaults\\ is always preserved across updates and uninstalls.");
        ReleaseNotesHeadingText.Text = _loc.GetString("About.ReleaseNotesHeading", "Nhật ký phát hành");
        CopyrightText.Text = _loc.GetString(
            "About.Copyright",
            "© 2026 LedgerVault. Local-first personal wealth software — zero telemetry.");

        RenderReleaseNotes();
    }

    private void LoadReleaseNotes()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "releases", "releases.json");
            if (!File.Exists(path))
            {
                _releaseNotes = [];
                return;
            }

            var json = File.ReadAllText(path);
            _releaseNotes = JsonSerializer.Deserialize<List<ReleaseNoteEntry>>(json, ReleaseJsonOptions) ?? [];
        }
        catch
        {
            _releaseNotes = [];
        }
    }

    private void RenderReleaseNotes()
    {
        ReleaseNotesContainer.Children.Clear();
        var lang = _loc.CurrentLanguage;
        var theme = ActualTheme;
        var primaryBrush = ThemeService.ResolveBrush("Brush.Text.Primary", theme);
        var secondaryBrush = ThemeService.ResolveBrush("Brush.Text.Secondary", theme);
        var emeraldBrush = ThemeService.ResolveBrush("Brush.Accent.Emerald", theme);
        var emeraldBgBrush = ThemeService.ResolveBrush("Brush.Badge.EmeraldBg", theme);

        if (_releaseNotes.Count == 0)
        {
            ReleaseNotesContainer.Children.Add(new TextBlock
            {
                Text = _loc.GetString("About.NoReleaseNotes", "Chưa có ghi chú phát hành."),
                FontSize = 12.5,
                Foreground = secondaryBrush
            });
            return;
        }

        var currentVersionStr = GetCurrentVersionString();
        var cardBgBrush = ThemeService.ResolveBrush("Brush.Surface.Card", theme);
        var borderBrush = ThemeService.ResolveBrush("Brush.Border.Subtle", theme);

        // Render full bilingual release history (newest expanded on top, older versions collapsible)
        var ordered = _releaseNotes
            .OrderByDescending(r => Version.TryParse(r.Version, out var v) ? v : new Version(0, 0, 0))
            .ToList();

        for (var idx = 0; idx < ordered.Count; idx++)
        {
            var entry = ordered[idx];
            var isLatest = idx == 0;
            var isInstalled = string.Equals(entry.Version, currentVersionStr, StringComparison.OrdinalIgnoreCase);

            var headerRow = BuildReleaseHeaderRow(entry, lang, isInstalled, primaryBrush, secondaryBrush, emeraldBrush, emeraldBgBrush);
            var bodyPanel = BuildReleaseBodyPanel(entry, lang, primaryBrush, secondaryBrush, emeraldBrush);

            if (isLatest)
            {
                var latestPanel = new StackPanel { Spacing = 10 };
                latestPanel.Children.Add(headerRow);
                latestPanel.Children.Add(bodyPanel);
                ReleaseNotesContainer.Children.Add(latestPanel);
            }
            else
            {
                var expander = new Expander
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    IsExpanded = false,
                    Background = cardBgBrush,
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(0, 4, 0, 0),
                    Header = headerRow,
                    Content = bodyPanel
                };
                ReleaseNotesContainer.Children.Add(expander);
            }
        }
    }

    private StackPanel BuildReleaseHeaderRow(
        ReleaseNoteEntry entry,
        string lang,
        bool isInstalled,
        Brush? primaryBrush,
        Brush? secondaryBrush,
        Brush? emeraldBrush,
        Brush? emeraldBgBrush)
    {
        var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var versionPill = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 3, 8, 3),
            Background = emeraldBgBrush,
            BorderThickness = new Thickness(1),
            BorderBrush = emeraldBrush,
            VerticalAlignment = VerticalAlignment.Center,
            UseLayoutRounding = true,
            Child = new TextBlock
            {
                Text = $"v{entry.Version}",
                FontSize = 11.5,
                LineHeight = 15,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = emeraldBrush
            }
        };
        headerRow.Children.Add(versionPill);

        if (isInstalled)
        {
            var installedPill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Background = emeraldBgBrush,
                VerticalAlignment = VerticalAlignment.Center,
                UseLayoutRounding = true,
                Child = new TextBlock
                {
                    Text = _loc.GetString("About.CurrentVersionBadge", "Đang dùng"),
                    FontSize = 10.5,
                    LineHeight = 14,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.NoWrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = emeraldBrush
                }
            };
            headerRow.Children.Add(installedPill);
        }

        var tagText = PickText(entry.Tag, lang);
        if (!string.IsNullOrWhiteSpace(tagText))
        {
            headerRow.Children.Add(new TextBlock
            {
                Text = tagText,
                FontSize = 11.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = primaryBrush
            });
        }

        if (!string.IsNullOrWhiteSpace(entry.Date))
        {
            headerRow.Children.Add(new TextBlock
            {
                Text = $"· {entry.Date}",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = secondaryBrush
            });
        }

        return headerRow;
    }

    private static StackPanel BuildReleaseBodyPanel(
        ReleaseNoteEntry entry,
        string lang,
        Brush? primaryBrush,
        Brush? secondaryBrush,
        Brush? emeraldBrush)
    {
        var releasePanel = new StackPanel { Spacing = 8 };

        var titleText = PickText(entry.Title, lang);
        if (!string.IsNullOrWhiteSpace(titleText))
        {
            releasePanel.Children.Add(new TextBlock
            {
                Text = titleText,
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = primaryBrush
            });
        }

        var summaryText = PickText(entry.Summary, lang);
        if (!string.IsNullOrWhiteSpace(summaryText))
        {
            releasePanel.Children.Add(new TextBlock
            {
                Text = summaryText,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Foreground = secondaryBrush
            });
        }

        if (entry.Sections is { Count: > 0 })
        {
            foreach (var section in entry.Sections)
            {
                var secPanel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
                var secHeading = PickText(section.Heading, lang);
                if (!string.IsNullOrWhiteSpace(secHeading))
                {
                    secPanel.Children.Add(new TextBlock
                    {
                        Text = secHeading,
                        FontSize = 12.5,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = primaryBrush
                    });
                }

                var bullets = PickList(section.Items, lang);
                foreach (var bullet in bullets)
                {
                    var row = new Grid { ColumnSpacing = 8 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var dot = new Border
                    {
                        Width = 5,
                        Height = 5,
                        CornerRadius = new CornerRadius(3),
                        Background = emeraldBrush,
                        Margin = new Thickness(2, 7, 0, 0),
                        VerticalAlignment = VerticalAlignment.Top
                    };
                    Grid.SetColumn(dot, 0);

                    var textBlock = new TextBlock
                    {
                        Text = bullet,
                        FontSize = 12.5,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = secondaryBrush
                    };
                    Grid.SetColumn(textBlock, 1);

                    row.Children.Add(dot);
                    row.Children.Add(textBlock);
                    secPanel.Children.Add(row);
                }

                releasePanel.Children.Add(secPanel);
            }
        }

        return releasePanel;
    }

    private static string PickText(LocalizedText? value, string lang) =>
        value is null ? string.Empty : (string.Equals(lang, "en", StringComparison.Ordinal) ? (value.En ?? value.Vi ?? string.Empty) : (value.Vi ?? value.En ?? string.Empty));

    private static IReadOnlyList<string> PickList(LocalizedList? value, string lang) =>
        value is null ? [] : (string.Equals(lang, "en", StringComparison.Ordinal) ? (value.En ?? value.Vi ?? []) : (value.Vi ?? value.En ?? []));

    private static readonly JsonSerializerOptions ReleaseJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record LocalizedText(string? Vi, string? En);
    private sealed record LocalizedList(List<string>? Vi, List<string>? En);
    private sealed record ReleaseNoteSection(LocalizedText? Heading, LocalizedList? Items);
    private sealed record ReleaseNoteEntry(
        string Version,
        string? Date,
        LocalizedText? Tag,
        LocalizedText? Title,
        LocalizedText? Summary,
        List<ReleaseNoteSection>? Sections);

    private void OnOpenReleasesClick(object sender, RoutedEventArgs e)
    {
        OpenExternalReleasePage(_latestReleasePageUrl);
    }

    private static void OpenExternalReleasePage(string? url)
    {
        var target = !string.IsNullOrWhiteSpace(url) &&
                     Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                     string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? uri.ToString()
            : AppUpdateService.DefaultReleasesPageUrl;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = target,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch error.
        }
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();
        var ct = _updateCts.Token;

        CheckUpdatesButton.IsEnabled = false;
        UpdateProgressRing.IsActive = true;
        UpdateDownloadBar.Visibility = Visibility.Collapsed;
        UpdateDownloadBar.Value = 0;
        UpdateNoticeStrip.IsOpen = false;

        try
        {
            var result = await _updateService.CheckForUpdatesAsync(GetCurrentVersionString(), ct);
            if (!result.IsSuccess || result.Value is null)
            {
                UpdateNoticeStrip.Severity = Controls.Shared.NoticeSeverity.Warning;
                UpdateNoticeStrip.Title = _loc.GetString("About.CheckFailedTitle", "Update check unavailable");
                UpdateNoticeStrip.Message = _loc.GetString("About.CheckFailedMessage", "Could not reach the release server. Verify internet access or open GitHub Releases manually.");
                UpdateNoticeStrip.IsOpen = true;
                return;
            }

            var info = result.Value;
            if (!string.IsNullOrWhiteSpace(info.ReleaseNotesUrl))
            {
                _latestReleasePageUrl = info.ReleaseNotesUrl;
            }

            if (!info.IsUpdateAvailable)
            {
                UpdateStatusText.Text = _loc.GetString("About.UpToDate", "Up to date");
                UpdateNoticeStrip.Severity = Controls.Shared.NoticeSeverity.Success;
                UpdateNoticeStrip.Title = _loc.GetString("About.UpToDate", "Up to date");
                UpdateNoticeStrip.Message = $"LedgerVault v{info.CurrentVersion}";
                UpdateNoticeStrip.IsOpen = true;
                return;
            }

            var allowUnverified = false;
            if (!info.HasChecksum)
            {
                var confirm = await _dialogService.ConfirmAsync(
                    XamlRoot,
                    _loc.GetString("About.NoChecksumTitle", "Bản phát hành chưa có mã SHA-256"),
                    string.Format(
                        _loc.GetString("About.NoChecksumMessage", "Phát hiện bản mới v{0} ({1}) nhưng chưa kèm SHA256SUMS.txt. Bạn muốn tiếp tục tải & cài đặt trực tiếp từ GitHub Releases không?"),
                        info.LatestVersion,
                        info.AssetFileName ?? "Setup.exe"),
                    DialogVariant.Alert);

                if (!confirm)
                {
                    UpdateNoticeStrip.Severity = Controls.Shared.NoticeSeverity.Info;
                    UpdateNoticeStrip.Title = _loc.GetString("About.UpdateAvailableTitle", "Update available");
                    UpdateNoticeStrip.Message = $"v{info.LatestVersion} ({info.AssetFileName})";
                    UpdateNoticeStrip.IsOpen = true;
                    return;
                }

                allowUnverified = true;
            }

            UpdateNoticeStrip.Severity = Controls.Shared.NoticeSeverity.Info;
            UpdateNoticeStrip.Title = _loc.GetString("About.UpdateAvailableTitle", "Update available");
            UpdateNoticeStrip.Message = info.HasChecksum
                ? $"v{info.LatestVersion} ({info.AssetFileName}) — SHA-256 verification enabled."
                : $"v{info.LatestVersion} ({info.AssetFileName})";
            UpdateNoticeStrip.IsOpen = true;
            UpdateDownloadBar.Visibility = Visibility.Visible;

            var progress = new Progress<TaskProgress>(p =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    UpdateDownloadBar.Value = p.Percent;
                });
            });

            var downloadRes = await _updateService.DownloadAndVerifyInstallerAsync(info, allowUnverified, progress, ct);
            if (!downloadRes.IsSuccess || string.IsNullOrWhiteSpace(downloadRes.Value))
            {
                UpdateNoticeStrip.Severity = Controls.Shared.NoticeSeverity.Error;
                UpdateNoticeStrip.Title = _loc.GetString("About.DownloadFailedTitle", "Update verification failed");
                UpdateNoticeStrip.Message = _loc.GetString("About.DownloadFailedMessage", "Download or SHA-256 verification failed. The file was discarded for safety.");
                UpdateNoticeStrip.IsOpen = true;
                return;
            }

            var activeVaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            var launchRes = await _updateService.PrepareAndLaunchSilentInstallerAsync(
                downloadRes.Value,
                activeVaultId,
                App.ReleaseSingleInstanceLock,
                ct);

            if (!launchRes.IsSuccess)
            {
                UpdateNoticeStrip.Severity = Controls.Shared.NoticeSeverity.Error;
                UpdateNoticeStrip.Title = _loc.GetString("About.DownloadFailedTitle", "Update verification failed");
                UpdateNoticeStrip.Message = launchRes.Error is { } err
                    ? _loc.GetErrorMessage(err)
                    : _loc.GetString("About.DownloadFailedMessage", "Could not launch the installer.");
                UpdateNoticeStrip.IsOpen = true;
                return;
            }

            // Exit current app cleanly so Inno Setup installs silently, relaunches the new version, and cleans up the Setup .exe.
            MainWindow.CurrentInstance?.ForceExitForUpdate();
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly on navigation away.
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
            UpdateProgressRing.IsActive = false;
            UpdateDownloadBar.Visibility = Visibility.Collapsed;
        }
    }
}
