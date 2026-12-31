using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace LedgerVault.App.WinUI.Views;

public sealed record ErrorFallbackArgs(
    string ErrorCode,
    string I18nKey,
    string FallbackMessage,
    string CorrelationId);

public sealed partial class ErrorFallbackPage : Page
{
    private readonly LocalizationService _loc;
    private readonly IAppPaths _appPaths;
    private ErrorFallbackArgs? _args;

    public ErrorFallbackPage()
    {
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _appPaths = App.Services.GetRequiredService<IAppPaths>();
        InitializeComponent();
        ApplyLocalizedText();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is ErrorFallbackArgs args)
        {
            _args = args;
            ErrorCodeText.Text = args.ErrorCode;
            CorrelationIdText.Text = args.CorrelationId;
            MessageText.Text = _loc.GetErrorMessage(args.I18nKey, args.FallbackMessage);
        }
    }

    private void ApplyLocalizedText()
    {
        TitleText.Text = _loc.GetString("ErrorFallback.Title", "Recovery Required");
        CopyButtonText.Text = _loc.GetString("ErrorFallback.CopyDetails", "Copy Details");
        RecoveryKeyButtonText.Text = _loc.GetString("ErrorFallback.OpenRecovery", "Unlock with Recovery Key");
        OpenFolderButtonText.Text = _loc.GetString("ErrorFallback.OpenDataFolder", "Open Data Folder");
        OpenLogsButtonText.Text = _loc.GetString("Nav.Logs", "Logs & Diagnostics");
        RetryButtonText.Text = _loc.GetString("Common.Retry", "Retry");
    }

    private void OnCopyDetailsClick(object sender, RoutedEventArgs e)
    {
        var dp = new DataPackage();
        dp.SetText($"Code: {_args?.ErrorCode ?? "UNKNOWN"}\nCorrelationId: {_args?.CorrelationId ?? "none"}\nMessage: {MessageText.Text}");
        Clipboard.SetContent(dp);
        Clipboard.Flush();
    }

    private void OnOpenRecoveryClick(object sender, RoutedEventArgs e) => MainWindow.CurrentInstance?.NavigateToTag("lock");
    private void OnOpenLogsClick(object sender, RoutedEventArgs e) => MainWindow.CurrentInstance?.NavigateToTag("logs");
    private void OnRetryClick(object sender, RoutedEventArgs e) => MainWindow.CurrentInstance?.NavigateToTag("dashboard");

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_appPaths.BaseDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _appPaths.BaseDirectory,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell open failure on locked-down hosts.
        }
    }
}
