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

public sealed partial class ReceiptVaultPage : Page, IPageShortcutTarget
{
    public ReceiptVaultViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;

    public ReceiptVaultPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<ReceiptVaultViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        ApplyLocalizedText();
        await ViewModel.LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        PreviewImage.Source = null;
        _loc.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Receipts", "Receipt Vault");
        PageShell.Subtitle = _loc.GetString("Receipts.Subtitle", "AES-256-GCM encrypted receipt storage with on-demand decryption and <= 20 MB LRU cache.");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Refresh");
        AttachBtnText.Text = _loc.GetString("Receipts.Attach", "Attach Receipt");
        PreviewHeading.Text = _loc.GetString("Receipts.Preview", "Decrypted Preview");
        ReceiptsPaginationBar.UnitLabel = _loc.GetString("Receipts.PaginationUnit", "hóa đơn");
        StatePresenter.EmptyTitle = _loc.GetString("Receipts.EmptyTitle", "Chưa có hóa đơn mã hóa nào");
        StatePresenter.EmptyDescription = _loc.GetString("Receipts.EmptyDesc", "Đính kèm ảnh PNG, JPG, WebP hoặc PDF vào giao dịch với mã hóa AES-256-GCM.");
        StatePresenter.EmptyActionText = _loc.GetString("Receipts.Attach", "Attach Receipt");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();

    private void OnPageChanged(object? sender, int page) => ViewModel.SetPage(page);

    private void OnPageSizeChanged(object? sender, int pageSize) => ViewModel.SetPageSize(pageSize);

    private async void OnSelectReceiptClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Receipt rcpt }) return;

        // Release previous BitmapImage before decoding next one
        PreviewImage.Source = null;
        var bytes = await ViewModel.SelectAndDecryptAsync(rcpt);
        if (bytes is null)
        {
            PreviewMetaText.Text = _loc.GetString("Error.Crypto.DecryptFailed", "Giải mã thất bại.");
            return;
        }

        var shortSha = rcpt.Sha256.Length >= 12 ? rcpt.Sha256[..12] : rcpt.Sha256;
        PreviewMetaText.Text = _loc.Format("Receipts.PreviewMeta", "Bút toán: {0} · {1} · {2:N0} B · SHA256: {3}…", rcpt.EntryId, rcpt.OriginalMime, rcpt.OriginalSizeBytes, shortSha);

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
        else if (string.Equals(rcpt.OriginalMime, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            // UI-P0-10: Render first page purely in RAM so decrypted PDF never touches disk for preview
            try
            {
                using var pdfRas = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(pdfRas.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(bytes);
                    await writer.StoreAsync();
                    writer.DetachStream();
                }
                pdfRas.Seek(0);
                var pdfDoc = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(pdfRas);
                if (pdfDoc.PageCount > 0)
                {
                    using var page = pdfDoc.GetPage(0);
                    using var imgRas = new InMemoryRandomAccessStream();
                    await page.RenderToStreamAsync(imgRas);
                    imgRas.Seek(0);
                    var bmp = new BitmapImage { DecodePixelWidth = 640 };
                    await bmp.SetSourceAsync(imgRas);
                    PreviewImage.Source = bmp;
                }
            }
            catch
            {
                // Fallback if Windows.Data.Pdf cannot render a non-standard PDF
            }

            var openPdf = await _dialogService.ConfirmAsync(
                XamlRoot,
                _loc.GetString("Receipts.OpenPdfTitle", "Mở hóa đơn PDF"),
                _loc.GetString("Receipts.OpenPdfMessage", "Tài liệu PDF đã được giải mã an toàn. Bạn có muốn mở bằng trình đọc PDF mặc định của Windows không?"),
                DialogVariant.Standard,
                _loc.GetString("Receipts.OpenPdfAction", "Mở PDF"));
            if (openPdf)
            {
                var safeDir = GetTempPdfPreviewDir();
                System.IO.Directory.CreateDirectory(safeDir);
                var tmpPath = System.IO.Path.Combine(safeDir, $"receipt_{rcpt.Id}.pdf");
                await System.IO.File.WriteAllBytesAsync(tmpPath, bytes);
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(tmpPath);
                await Windows.System.Launcher.LaunchFileAsync(file);
            }
        }
    }

    private static string GetTempPdfPreviewDir() =>
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "LedgerVaultPdfPreview");

    /// <summary>
    /// Overwrites and deletes any temporary decrypted PDF preview files on lock, vault switch, unload, or app exit.
    /// </summary>
    public static void ScrubTempPdfPreviews()
    {
        try
        {
            var dir = GetTempPdfPreviewDir();
            if (!System.IO.Directory.Exists(dir))
            {
                return;
            }

            foreach (var file in System.IO.Directory.EnumerateFiles(dir, "*", System.IO.SearchOption.AllDirectories))
            {
                try
                {
                    var len = new System.IO.FileInfo(file).Length;
                    if (len > 0 && len <= 50 * 1024 * 1024)
                    {
                        using var fs = new System.IO.FileStream(file, System.IO.FileMode.Open, System.IO.FileAccess.Write, System.IO.FileShare.None);
                        var zeros = new byte[Math.Min(len, 65536)];
                        long remaining = len;
                        while (remaining > 0)
                        {
                            var chunk = (int)Math.Min(remaining, zeros.Length);
                            fs.Write(zeros, 0, chunk);
                            remaining -= chunk;
                        }
                        fs.Flush();
                    }
                    System.IO.File.Delete(file);
                }
                catch
                {
                    // File may still be open in external PDF viewer; will be scrubbed on next lock/exit/startup.
                }
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    private async void OnAttachReceiptClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.RecentEntries.Count == 0)
        {
            await _dialogService.ConfirmAsync(
                XamlRoot,
                _loc.GetString("Receipts.NoEntriesTitle", "Chưa có giao dịch"),
                _loc.GetString("Receipts.NoEntriesMsg", "Vui lòng ghi nhận ít nhất 1 giao dịch trong Sổ cái trước khi đính kèm hóa đơn."),
                DialogVariant.Standard,
                _loc.GetString("Common.Close", "Đóng"));
            return;
        }

        var entryCombo = new ComboBox
        {
            Header = _loc.GetString("Receipts.Dialog.LinkedEntry", "Giao dịch liên kết"),
            ItemsSource = ViewModel.RecentEntries,
            DisplayMemberPath = "Entry.Description",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (ViewModel.RecentEntries.Count > 0) entryCombo.SelectedIndex = 0;

        var pathBox = new TextBox
        {
            Header = _loc.GetString("Receipts.Dialog.FileLabel", "File ảnh / PDF hóa đơn (.png, .jpg, .webp, .pdf)"),
            PlaceholderText = _loc.GetString("Receipts.Dialog.FilePlaceholder", "Bấm Chọn file...")
        };

        var browseBtn = new Button
        {
            Content = _loc.GetString("Import.BrowseFile", "Chọn file"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        browseBtn.Click += async (_, _) =>
        {
            if (MainWindow.CurrentInstance is null) return;
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".webp");
            picker.FileTypeFilter.Add(".pdf");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.CurrentInstance));
            var file = await picker.PickSingleFileAsync();
            if (file is not null) pathBox.Text = file.Path;
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 380 };
        panel.Children.Add(entryCombo);
        panel.Children.Add(pathBox);
        panel.Children.Add(browseBtn);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Receipts.Attach", "Đính kèm hóa đơn mã hóa"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        void Validate()
        {
            dlg.IsPrimaryButtonEnabled = entryCombo.SelectedItem is JournalEntrySummary && !string.IsNullOrWhiteSpace(pathBox.Text);
        }
        entryCombo.SelectionChanged += (_, _) => Validate();
        pathBox.TextChanged += (_, _) => Validate();

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && entryCombo.SelectedItem is JournalEntrySummary entry
            && !string.IsNullOrWhiteSpace(pathBox.Text))
        {
            await ViewModel.StoreAsync(entry.Entry.Id, pathBox.Text.Trim());
        }
    }

    private async void OnDeleteSelectedClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedReceipt is null)
        {
            return;
        }

        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Receipts.DeleteTitle", "Xóa hóa đơn mã hóa?"),
            _loc.GetString("Receipts.DeleteMessage", "Xác nhận xóa vĩnh viễn tệp hóa đơn mã hóa này? Thao tác không thể hoàn tác."),
            DialogVariant.Danger,
            _loc.GetString("Common.Delete", "Xóa"));

        if (!confirmed)
        {
            return;
        }

        PreviewImage.Source = null;
        PreviewMetaText.Text = string.Empty;
        await ViewModel.DeleteSelectedAsync();
    }
}
