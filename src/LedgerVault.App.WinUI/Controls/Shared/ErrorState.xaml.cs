using System.Windows.Input;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace LedgerVault.App.WinUI.Controls.Shared;

/// <summary>
/// Displays a structured AppError translated via LocalizationService,
/// with CorrelationId copy action and Retry button when IsRetryable is true.
/// </summary>
public sealed partial class ErrorState : UserControl
{
    public static readonly DependencyProperty RetryCommandProperty = DependencyProperty.Register(
        nameof(RetryCommand), typeof(ICommand), typeof(ErrorState), new PropertyMetadata(null));

    private AppError? _error;
    private string _rawCode = string.Empty;
    private string _rawMessage = string.Empty;
    private string _correlationId = string.Empty;

    public event RoutedEventHandler? RetryClick;

    public ErrorState()
    {
        InitializeComponent();
    }

    public ICommand? RetryCommand
    {
        get => (ICommand?)GetValue(RetryCommandProperty);
        set => SetValue(RetryCommandProperty, value);
    }

    public void SetError(AppError error, string correlationId = "")
    {
        _error = error;
        _correlationId = correlationId;

        var loc = App.Services.GetService<LocalizationService>();
        MessageBlock.Text = loc?.GetErrorMessage(error) ?? error.I18nKey;
        CodeBlock.Text = $"Code: {error.Code}";
        CorrelationBlock.Text = string.IsNullOrEmpty(correlationId) ? string.Empty : $"CID: {correlationId}";
        RetryLabel.Text = loc?.GetString("Common.Retry", "Retry") ?? "Retry";
        CopyLabel.Text = loc?.GetString("Common.CopyDetails", "Copy details") ?? "Copy details";
        RetryButton.Visibility = error.IsRetryable ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetRawError(string errorCode, string message, bool isRetryable = true)
    {
        _error = null;
        _rawCode = errorCode ?? string.Empty;
        _rawMessage = message ?? string.Empty;
        var loc = App.Services.GetService<LocalizationService>();
        MessageBlock.Text = string.IsNullOrWhiteSpace(message) ? errorCode : message;
        CodeBlock.Text = string.IsNullOrWhiteSpace(errorCode) ? string.Empty : $"Code: {errorCode}";
        CorrelationBlock.Text = string.Empty;
        RetryLabel.Text = loc?.GetString("Common.Retry", "Retry") ?? "Retry";
        CopyLabel.Text = loc?.GetString("Common.CopyDetails", "Copy details") ?? "Copy details";
        RetryButton.Visibility = isRetryable ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        RetryClick?.Invoke(this, e);
        if (RetryCommand is not null && RetryCommand.CanExecute(null))
        {
            RetryCommand.Execute(null);
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        var text = _error is { } err
            ? $"Code={err.Code}; Key={err.I18nKey}; CID={_correlationId}"
            : (!string.IsNullOrWhiteSpace(_rawCode) || !string.IsNullOrWhiteSpace(_rawMessage))
                ? $"Code={_rawCode}; Message={_rawMessage}; CID={_correlationId}"
                : null;
        if (text is null)
        {
            return;
        }

        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }
}
