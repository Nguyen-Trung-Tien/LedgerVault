using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class ReceiptVaultPage : Page
{
    public ReceiptVaultViewModel ViewModel { get; }
    private readonly LocalizationService _loc;

    public ReceiptVaultPage()
    {
        ViewModel = App.Services.GetRequiredService<ReceiptVaultViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += async (_, _) => await ViewModel.LoadAsync();
        Unloaded += (_, _) => PreviewImage.Source = null;
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Receipts", "Receipt Vault");
        PageShell.Subtitle = _loc.GetString("Receipts.Subtitle", "AES-256-GCM encrypted receipt storage with on-demand decryption and <= 20 MB LRU cache.");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Refresh");
        AttachBtnText.Text = _loc.GetString("Receipts.Attach", "Attach Receipt");
        PreviewHeading.Text = _loc.GetString("Receipts.Preview", "Decrypted Preview");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();

    private async void OnSelectReceiptClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Receipt rcpt }) return;

        // Release previous BitmapImage before decoding next one
        PreviewImage.Source = null;
        var bytes = await ViewModel.SelectAndDecryptAsync(rcpt);
        if (bytes is null)
        {
            PreviewMetaText.Text = "Decryption failed.";
            return;
        }

        PreviewMetaText.Text = $"Entry: {rcpt.EntryId} · {rcpt.OriginalMime} · {rcpt.OriginalSizeBytes:N0} B · SHA256: {rcpt.Sha256[..12]}…";

        if (rcpt.OriginalMime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            using var ras = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            ras.Seek(0);
            var bmp = new BitmapImage { DecodePixelWidth = 640 };
            await bmp.SetSourceAsync(ras);
            PreviewImage.Source = bmp;
        }
    }

    private async void OnAttachReceiptClick(object sender, RoutedEventArgs e)
    {
        var entryCombo = new ComboBox
        {
            Header = "Linked Journal Entry",
            ItemsSource = ViewModel.RecentEntries,
            DisplayMemberPath = "Entry.Description",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (ViewModel.RecentEntries.Count > 0) entryCombo.SelectedIndex = 0;

        var pathBox = new TextBox
        {
            Header = "Image / PDF File Path (.png, .jpg, .webp, .pdf)",
            PlaceholderText = @"C:\path\to\receipt.png"
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(entryCombo);
        panel.Children.Add(pathBox);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Receipts.Attach", "Attach Encrypted Receipt"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Encrypt & Store"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && entryCombo.SelectedItem is JournalEntrySummary entry
            && !string.IsNullOrWhiteSpace(pathBox.Text))
        {
            await ViewModel.StoreAsync(entry.Entry.Id, pathBox.Text.Trim());
        }
    }

    private async void OnDeleteSelectedClick(object sender, RoutedEventArgs e)
    {
        PreviewImage.Source = null;
        await ViewModel.DeleteSelectedAsync();
    }
}
