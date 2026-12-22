using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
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
    private CancellationTokenSource? _updateCts;
    private List<ReleaseNoteEntry> _releaseNotes = [];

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
        UpdateNoteText.Text = _loc.GetString(
            "About.UpdateNote",
            "Vault data inside %LocalAppData%\\LedgerVault\\vaults\\ is always preserved across updates and uninstalls.");
        ReleaseNotesHeadingText.Text = _loc.GetString("About.ReleaseNotesHeading", "Có gì mới trong các phiên bản");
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
        var hairlineBrush = ThemeService.ResolveBrush("Brush.Border.Hairline", theme);
        var emeraldBrush = ThemeService.ResolveBrush("Brush.Accent.Emerald", theme);
        var emeraldBgBrush = ThemeService.ResolveBrush("Brush.Badge.EmeraldBg", theme);
        var brassBrush = ThemeService.ResolveBrush("Brush.Accent.Signature", theme);
        var brassBgBrush = ThemeService.ResolveBrush("Brush.Badge.BrassBg", theme);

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

        for (int i = 0; i < _releaseNotes.Count; i++)
        {
            var entry = _releaseNotes[i];
            var releasePanel = new StackPanel { Spacing = 10 };

            // Header row: version pill + tag + date
            var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var versionPill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 2, 8, 2),
                Background = i == 0 ? emeraldBgBrush : brassBgBrush,
                BorderThickness = new Thickness(1),
                BorderBrush = i == 0 ? emeraldBrush : brassBrush,
                Child = new TextBlock
                {
                    Text = $"v{entry.Version}",
                    FontSize = 11.5,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = i == 0 ? emeraldBrush : brassBrush
                }
            };
            headerRow.Children.Add(versionPill);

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

            releasePanel.Children.Add(headerRow);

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
                            Background = i == 0 ? emeraldBrush : brassBrush,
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

            var wrapper = new Border
            {
                Padding = new Thickness(0, i == 0 ? 0 : 12, 0, 0),
                BorderBrush = hairlineBrush,
                BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0),
                Child = releasePanel
            };
            ReleaseNotesContainer.Children.Add(wrapper);
        }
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
