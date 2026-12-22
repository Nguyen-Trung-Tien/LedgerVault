namespace LedgerVault.App.WinUI.Services;

public enum ToastSeverity
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record ToastNotification(
    Guid Id,
    ToastSeverity Severity,
    string Title,
    string? Message,
    int DurationMs,
    string? ActionLabel = null,
    Action? OnAction = null);

/// <summary>
/// App-wide floating toast notification dispatcher.
/// Zero layout shift, supports severity accenting, action callbacks, and hover-to-pause in ToastHostControl.
/// </summary>
public sealed class ToastNotificationService
{
    public event EventHandler<ToastNotification>? ToastRequested;

    public void Show(
        ToastSeverity severity,
        string title,
        string? message = null,
        int? durationMs = null,
        string? actionLabel = null,
        Action? onAction = null)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var defaultMs = severity switch
        {
            ToastSeverity.Error => 6500,
            ToastSeverity.Warning => 5000,
            _ => 3600
        };

        var toast = new ToastNotification(
            Id: Guid.NewGuid(),
            Severity: severity,
            Title: string.IsNullOrWhiteSpace(title) ? (message ?? string.Empty) : title,
            Message: string.IsNullOrWhiteSpace(title) ? null : message,
            DurationMs: Math.Clamp(durationMs ?? defaultMs, 1500, 15000),
            ActionLabel: actionLabel,
            OnAction: onAction);

        ToastRequested?.Invoke(this, toast);
    }

    public void ShowSuccess(string title, string? message = null, string? actionLabel = null, Action? onAction = null) =>
        Show(ToastSeverity.Success, title, message, actionLabel: actionLabel, onAction: onAction);

    public void ShowInfo(string title, string? message = null, string? actionLabel = null, Action? onAction = null) =>
        Show(ToastSeverity.Info, title, message, actionLabel: actionLabel, onAction: onAction);

    public void ShowWarning(string title, string? message = null, string? actionLabel = null, Action? onAction = null) =>
        Show(ToastSeverity.Warning, title, message, actionLabel: actionLabel, onAction: onAction);

    public void ShowError(string title, string? message = null, string? actionLabel = null, Action? onAction = null) =>
        Show(ToastSeverity.Error, title, message, actionLabel: actionLabel, onAction: onAction);
}
