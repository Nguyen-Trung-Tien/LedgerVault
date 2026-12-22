using LedgerVault.Application.Interfaces;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.Shared;

public sealed partial class ProgressBanner : UserControl
{
    public event RoutedEventHandler? CancelClick;

    public ProgressBanner()
    {
        InitializeComponent();
    }

    public void Update(TaskProgress progress, string stageDisplayText, string cancelText = "Cancel")
    {
        StatusText.Text = stageDisplayText;
        Bar.Value = Math.Clamp(progress.Percent, 0, 100);
        PercentText.Text = $"{Math.Clamp(progress.Percent, 0, 100)}%";
        CancelLabel.Text = cancelText;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => CancelClick?.Invoke(this, e);
}
