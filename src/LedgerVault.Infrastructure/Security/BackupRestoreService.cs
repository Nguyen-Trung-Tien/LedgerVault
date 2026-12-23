using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Infrastructure.Database;
using Microsoft.Extensions.Logging;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Unit = LedgerVault.Application.Common.Unit;

namespace LedgerVault.Infrastructure.Security;

public sealed class BackupRestoreService(
    ISqliteConnectionFactory connectionFactory,
    IVaultCryptoService vaultCryptoService,
    IAppPaths appPaths,
    IAuditLogService auditLogService,
    ILogger<BackupRestoreService> logger) : IBackupRestoreService
{
    private const int BackupFormatVersionV2 = 2;
    private const string DbEntryName = "ledger.db";
    private const string ManifestEntryName = "manifest.json";
    private const string ReceiptsPrefix = "receipts/";

    private sealed record BackupReceiptManifestItem(string RelativePath, long SizeBytes, string Sha256);

    private sealed record BackupManifest(
        int FormatVersion,
        string VaultId,
        string CreatedAtUtc,
        string DbSha256,
        long DbSizeBytes,
        IReadOnlyList<BackupReceiptManifestItem> Receipts);

    private sealed record ExportLedgerRow(
        string EntryDate,
        string EntryId,
        string Status,
        string EntryType,
        string Description,
        string Account,
        string Category,
        string Direction,
        long AmountMinor,
        string Currency,
        long BaseAmountMinor,
        string Memo);

    public async Task<Result<BackupResult>> CreateEncryptedBackupAsync(
        string vaultId,
        string destinationFilePath,
        string backupPassword,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destinationFilePath))
        {
            return Result<BackupResult>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (Guards.BackupPassword(backupPassword) is { } pwdError)
        {
            return Result<BackupResult>.Fail(pwdError);
        }

        Directory.CreateDirectory(appPaths.TempDirectory);
        var tempPlainSnapshot = Path.Combine(appPaths.TempDirectory, $"backup_snap_{Guid.NewGuid():N}.db");
        var tempZipPath = Path.Combine(appPaths.TempDirectory, $"backup_pkg_{Guid.NewGuid():N}.zip");

        try
        {
            await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
                if (!connRes.IsSuccess || connRes.Value is null)
                {
                    return Result<BackupResult>.Fail(
                        connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
                }

                await using var conn = connRes.Value;
                var escaped = tempPlainSnapshot.Replace("'", "''", StringComparison.Ordinal);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"VACUUM INTO '{escaped}';";
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                // Release WriteGate BEFORE zip/encrypt and AuditLogService.AppendAsync (prevents re-entrancy deadlock).
                connectionFactory.WriteGate.Release();
            }

            var nowUtc = DateTimeOffset.UtcNow.ToString("O");
            var dbBytes = await File.ReadAllBytesAsync(tempPlainSnapshot, ct).ConfigureAwait(false);
            var dbSha256 = Convert.ToHexString(SHA256.HashData(dbBytes));
            var receiptItems = new List<BackupReceiptManifestItem>();
            var receiptsDir = Path.Combine(appPaths.GetVaultDirectory(vaultId), "receipts");

            await using (var zipStream = new FileStream(tempZipPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                // 1. Add DB snapshot
                var dbEntry = archive.CreateEntry(DbEntryName, CompressionLevel.Optimal);
                await using (var dbEntryStream = dbEntry.Open())
                {
                    await dbEntryStream.WriteAsync(dbBytes, ct).ConfigureAwait(false);
                }

                // 2. Add encrypted receipts if directory exists
                if (Directory.Exists(receiptsDir))
                {
                    foreach (var filePath in Directory.EnumerateFiles(receiptsDir, "*", SearchOption.AllDirectories))
                    {
                        ct.ThrowIfCancellationRequested();
                        var rel = Path.GetRelativePath(receiptsDir, filePath).Replace('\\', '/');
                        var entryName = ReceiptsPrefix + rel;
                        var bytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
                        var sha = Convert.ToHexString(SHA256.HashData(bytes));
                        receiptItems.Add(new BackupReceiptManifestItem(rel, bytes.LongLength, sha));

                        var entry = archive.CreateEntry(entryName, CompressionLevel.NoCompression);
                        await using var es = entry.Open();
                        await es.WriteAsync(bytes, ct).ConfigureAwait(false);
                    }
                }

                // 3. Add manifest.json with integrity hashes
                var manifest = new BackupManifest(
                    FormatVersion: BackupFormatVersionV2,
                    VaultId: vaultId,
                    CreatedAtUtc: nowUtc,
                    DbSha256: dbSha256,
                    DbSizeBytes: dbBytes.LongLength,
                    Receipts: receiptItems);

                var manifestEntry = archive.CreateEntry(ManifestEntryName, CompressionLevel.Optimal);
                await using (var ms = manifestEntry.Open())
                {
                    await JsonSerializer.SerializeAsync(ms, manifest, cancellationToken: ct).ConfigureAwait(false);
                }
            }

            var encRes = await vaultCryptoService.EncryptBackupFileAsync(
                tempZipPath,
                destinationFilePath,
                backupPassword,
                ct).ConfigureAwait(false);

            if (!encRes.IsSuccess)
            {
                return Result<BackupResult>.Fail(
                    encRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            var info = new FileInfo(destinationFilePath);
            await auditLogService.AppendAsync(vaultId, AuditEventCodes.BackupCreated, "vault", vaultId, null, ct).ConfigureAwait(false);

            return Result<BackupResult>.Ok(new BackupResult(destinationFilePath, info.Length, nowUtc));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to create encrypted backup for vault {VaultId}.", vaultId);
            return Result<BackupResult>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
        finally
        {
            TryDeleteTempFile(tempPlainSnapshot);
            TryDeleteTempFile(tempZipPath);
        }
    }

    public async Task<Result<Unit>> RestoreEncryptedBackupAsync(
        string vaultId,
        string sourceBackupPath,
        string backupPassword,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourceBackupPath) || !File.Exists(sourceBackupPath))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (Guards.BackupPassword(backupPassword) is { } pwdError)
        {
            return Result<Unit>.Fail(pwdError);
        }

        Directory.CreateDirectory(appPaths.TempDirectory);
        var tempDecrypted = Path.Combine(appPaths.TempDirectory, $"restore_raw_{Guid.NewGuid():N}.bin");
        var tempExtractDir = Path.Combine(appPaths.TempDirectory, $"restore_ext_{Guid.NewGuid():N}");

        try
        {
            var decRes = await vaultCryptoService.DecryptBackupFileAsync(
                sourceBackupPath,
                tempDecrypted,
                backupPassword,
                ct).ConfigureAwait(false);

            if (!decRes.IsSuccess)
            {
                return Result<Unit>.Fail(
                    decRes.Error ?? new AppError(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed));
            }

            var dbPath = appPaths.GetVaultDatabasePath(vaultId);
            var vaultDir = appPaths.GetVaultDirectory(vaultId);
            var receiptsDir = Path.Combine(appPaths.GetVaultDirectory(vaultId), "receipts");
            Directory.CreateDirectory(vaultDir);

            var isZipV2 = await IsZipArchiveAsync(tempDecrypted, ct).ConfigureAwait(false);
            string restoredDbCandidatePath;

            if (isZipV2)
            {
                Directory.CreateDirectory(tempExtractDir);
                var extractResult = await ExtractAndVerifyV2PackageAsync(tempDecrypted, tempExtractDir, ct).ConfigureAwait(false);
                if (!extractResult.IsSuccess || string.IsNullOrWhiteSpace(extractResult.Value))
                {
                    return Result<Unit>.Fail(
                        extractResult.Error ?? new AppError(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed));
                }

                restoredDbCandidatePath = extractResult.Value;
            }
            else
            {
                // Backward compatibility: legacy v1 .lvbackup containing raw DB snapshot.
                restoredDbCandidatePath = tempDecrypted;
            }

            await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                // Keep a safety backup of the current database before replacing
                if (File.Exists(dbPath))
                {
                    var backupsDir = appPaths.GetVaultBackupsDirectory(vaultId);
                    Directory.CreateDirectory(backupsDir);
                    var preRestore = Path.Combine(backupsDir, $"pre_restore_{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.db");
                    File.Copy(dbPath, preRestore, overwrite: true);
                }

                // Clear SQLite pools before replacing file
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                File.Copy(restoredDbCandidatePath, dbPath, overwrite: true);
                TryDeleteTempFile(dbPath + "-wal");
                TryDeleteTempFile(dbPath + "-shm");

                if (isZipV2)
                {
                    var extractedReceiptsDir = Path.Combine(tempExtractDir, "receipts");
                    if (Directory.Exists(extractedReceiptsDir))
                    {
                        Directory.CreateDirectory(receiptsDir);
                        foreach (var srcFile in Directory.EnumerateFiles(extractedReceiptsDir, "*", SearchOption.AllDirectories))
                        {
                            var rel = Path.GetRelativePath(extractedReceiptsDir, srcFile);
                            var dstFile = Path.Combine(receiptsDir, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                            File.Copy(srcFile, dstFile, overwrite: true);
                        }
                    }
                }
            }
            finally
            {
                // Release WriteGate BEFORE AuditLogService.AppendAsync (prevents re-entrancy deadlock).
                connectionFactory.WriteGate.Release();
            }

            await auditLogService.AppendAsync(vaultId, AuditEventCodes.BackupRestored, "vault", vaultId, null, ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to restore encrypted backup for vault {VaultId}.", vaultId);
            return Result<Unit>.Fail(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed);
        }
        finally
        {
            TryDeleteTempFile(tempDecrypted);
            TryDeleteDirectory(tempExtractDir);
        }
    }

    public Task<Result<IReadOnlyList<BackupFileInfo>>> ListBackupsAsync(
        string vaultId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var backupsDir = appPaths.GetVaultBackupsDirectory(vaultId);
            if (!Directory.Exists(backupsDir))
            {
                return Task.FromResult(Result<IReadOnlyList<BackupFileInfo>>.Ok([]));
            }

            var files = new DirectoryInfo(backupsDir)
                .EnumerateFiles("*.lvbackup", SearchOption.TopDirectoryOnly)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Select(f =>
                {
                    var sizeKb = f.Length >= 1024 * 1024
                        ? $"{f.Length / (1024m * 1024m):F2} MB"
                        : $"{Math.Max(1, f.Length / 1024)} KB";
                    var ts = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    return new BackupFileInfo(f.FullName, f.Name, f.Length, f.LastWriteTimeUtc.ToString("O"), $"{sizeKb} · {ts}");
                })
                .ToList();

            return Task.FromResult(Result<IReadOnlyList<BackupFileInfo>>.Ok(files));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to list backups for vault {VaultId}.", vaultId);
            return Task.FromResult(Result<IReadOnlyList<BackupFileInfo>>.Ok([]));
        }
    }

    public Task<Result<Unit>> DeleteBackupAsync(
        string vaultId,
        string filePath,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Task.FromResult(Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired));
        }

        try
        {
            var backupsRoot = Path.GetFullPath(appPaths.GetVaultBackupsDirectory(vaultId)) + Path.DirectorySeparatorChar;
            var normalized = Path.GetFullPath(filePath);
            if (!normalized.StartsWith(backupsRoot, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetExtension(normalized), ".lvbackup", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(ErrorCatalog.Fail<Unit>(ErrorCodes.IoPathTraversal));
            }

            if (File.Exists(normalized))
            {
                File.Delete(normalized);
            }

            return Task.FromResult(Result<Unit>.Ok(Unit.Value));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to delete backup file.");
            return Task.FromResult(ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileLocked, isRetryable: true));
        }
    }

    public async Task<Result<string>> ExportLedgerCsvAsync(
        string vaultId,
        string destinationCsvPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destinationCsvPath))
        {
            return Result<string>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        var rowsRes = await QueryExportRowsAsync(vaultId, ct).ConfigureAwait(false);
        if (!rowsRes.IsSuccess || rowsRes.Value is null)
        {
            return Result<string>.Fail(rowsRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("EntryDate,EntryId,Status,Type,Description,Account,Category,Direction,AmountMinor,Currency,BaseAmountMinor,Memo");

            foreach (var r in rowsRes.Value)
            {
                sb.Append(CsvEscape(r.EntryDate)).Append(',')
                  .Append(CsvEscape(r.EntryId)).Append(',')
                  .Append(CsvEscape(r.Status)).Append(',')
                  .Append(CsvEscape(r.EntryType)).Append(',')
                  .Append(CsvEscape(r.Description)).Append(',')
                  .Append(CsvEscape(r.Account)).Append(',')
                  .Append(CsvEscape(r.Category)).Append(',')
                  .Append(CsvEscape(r.Direction)).Append(',')
                  .Append(r.AmountMinor.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(CsvEscape(r.Currency)).Append(',')
                  .Append(r.BaseAmountMinor.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .AppendLine(CsvEscape(r.Memo));
            }

            EnsureParentDirectory(destinationCsvPath);
            // UTF-8 with BOM for seamless Vietnamese Excel display
            await File.WriteAllTextAsync(destinationCsvPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct).ConfigureAwait(false);
            return Result<string>.Ok(destinationCsvPath);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to export ledger CSV for vault {VaultId}.", vaultId);
            return Result<string>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    public async Task<Result<string>> ExportLedgerExcelAsync(
        string vaultId,
        string destinationXlsxPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destinationXlsxPath))
        {
            return Result<string>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        var rowsRes = await QueryExportRowsAsync(vaultId, ct).ConfigureAwait(false);
        if (!rowsRes.IsSuccess || rowsRes.Value is null)
        {
            return Result<string>.Fail(rowsRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        try
        {
            EnsureParentDirectory(destinationXlsxPath);
            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var workbook = new XLWorkbook();
                var ws = workbook.Worksheets.Add("Ledger");

                string[] headers =
                [
                    "Date", "Entry ID", "Status", "Type", "Description",
                    "Account", "Category", "Direction", "Amount (Minor)", "Currency", "Base Amount (Minor)", "Memo"
                ];

                for (var c = 0; c < headers.Length; c++)
                {
                    var cell = ws.Cell(1, c + 1);
                    cell.Value = headers[c];
                    cell.Style.Font.Bold = true;
                    cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E3A5F");
                    cell.Style.Font.FontColor = XLColor.White;
                }

                var rowIdx = 2;
                foreach (var r in rowsRes.Value)
                {
                    ct.ThrowIfCancellationRequested();
                    ws.Cell(rowIdx, 1).Value = r.EntryDate;
                    ws.Cell(rowIdx, 2).Value = r.EntryId;
                    ws.Cell(rowIdx, 3).Value = r.Status;
                    ws.Cell(rowIdx, 4).Value = r.EntryType;
                    ws.Cell(rowIdx, 5).Value = r.Description;
                    ws.Cell(rowIdx, 6).Value = r.Account;
                    ws.Cell(rowIdx, 7).Value = r.Category;
                    ws.Cell(rowIdx, 8).Value = r.Direction;
                    ws.Cell(rowIdx, 9).Value = r.AmountMinor;
                    ws.Cell(rowIdx, 10).Value = r.Currency;
                    ws.Cell(rowIdx, 11).Value = r.BaseAmountMinor;
                    ws.Cell(rowIdx, 12).Value = r.Memo;
                    rowIdx++;
                }

                ws.Columns(9, 9).Style.NumberFormat.Format = "#,##0";
                ws.Columns(11, 11).Style.NumberFormat.Format = "#,##0";
                ws.SheetView.FreezeRows(1);
                ws.Columns().AdjustToContents(1, Math.Min(rowIdx, 200));

                workbook.SaveAs(destinationXlsxPath);
            }, ct).ConfigureAwait(false);

            return Result<string>.Ok(destinationXlsxPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to export ledger Excel for vault {VaultId}.", vaultId);
            return Result<string>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    public async Task<Result<string>> ExportLedgerPdfAsync(
        string vaultId,
        string destinationPdfPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destinationPdfPath))
        {
            return Result<string>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        var rowsRes = await QueryExportRowsAsync(vaultId, ct).ConfigureAwait(false);
        if (!rowsRes.IsSuccess || rowsRes.Value is null)
        {
            return Result<string>.Fail(rowsRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        try
        {
            EnsureParentDirectory(destinationPdfPath);
            var rows = rowsRes.Value;
            var exportedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                QuestPDF.Settings.License = LicenseType.Community;

                Document.Create(container =>
                {
                    container.Page(page =>
                    {
                        page.Size(PageSizes.A4.Landscape());
                        page.Margin(24);
                        page.DefaultTextStyle(x => x.FontSize(9).FontColor(Colors.Grey.Darken4));

                        page.Header().Column(col =>
                        {
                            col.Item().Row(row =>
                            {
                                row.RelativeItem().Text($"LedgerVault — Sổ cái Vault ({vaultId})")
                                    .FontSize(15).SemiBold().FontColor("#1E3A5F");
                                row.ConstantItem(180).AlignRight()
                                    .Text($"Xuất lúc: {exportedAt}").FontSize(9).FontColor(Colors.Grey.Darken1);
                            });
                            col.Item().PaddingTop(4).LineHorizontal(1).LineColor("#C7BFAE");
                        });

                        page.Content().PaddingTop(10).Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(68);  // Date
                                cols.ConstantColumn(60);  // Status
                                cols.RelativeColumn(2.4f); // Description
                                cols.RelativeColumn(1.4f); // Account
                                cols.RelativeColumn(1.2f); // Category
                                cols.ConstantColumn(44);  // Dir
                                cols.ConstantColumn(86);  // Amount
                                cols.ConstantColumn(34);  // Cur
                            });

                            table.Header(h =>
                            {
                                static IContainer HeaderStyle(IContainer c) =>
                                    c.Background("#1E3A5F").PaddingVertical(5).PaddingHorizontal(4);

                                h.Cell().Element(HeaderStyle).Text("Ngày").FontColor(Colors.White).SemiBold();
                                h.Cell().Element(HeaderStyle).Text("Trạng thái").FontColor(Colors.White).SemiBold();
                                h.Cell().Element(HeaderStyle).Text("Diễn giải").FontColor(Colors.White).SemiBold();
                                h.Cell().Element(HeaderStyle).Text("Tài khoản").FontColor(Colors.White).SemiBold();
                                h.Cell().Element(HeaderStyle).Text("Danh mục").FontColor(Colors.White).SemiBold();
                                h.Cell().Element(HeaderStyle).Text("Chiều").FontColor(Colors.White).SemiBold();
                                h.Cell().Element(HeaderStyle).AlignRight().Text("Số tiền").FontColor(Colors.White).SemiBold();
                                h.Cell().Element(HeaderStyle).Text("Tiền").FontColor(Colors.White).SemiBold();
                            });

                            var index = 0;
                            foreach (var r in rows)
                            {
                                var bg = index % 2 == 0 ? "#FFFFFF" : "#F7F5F0";
                                IContainer CellStyle(IContainer c) =>
                                    c.Background(bg).BorderBottom(0.5f).BorderColor("#DFD9CE")
                                     .PaddingVertical(3.5f).PaddingHorizontal(4);

                                table.Cell().Element(CellStyle).Text(r.EntryDate);
                                table.Cell().Element(CellStyle).Text(r.Status);
                                table.Cell().Element(CellStyle).Text(r.Description);
                                table.Cell().Element(CellStyle).Text(r.Account);
                                table.Cell().Element(CellStyle).Text(r.Category);
                                table.Cell().Element(CellStyle).Text(r.Direction);
                                table.Cell().Element(CellStyle).AlignRight().Text(r.AmountMinor.ToString("N0", CultureInfo.InvariantCulture));
                                table.Cell().Element(CellStyle).Text(r.Currency);
                                index++;
                            }
                        });

                        page.Footer().AlignRight().Text(x =>
                        {
                            x.Span("Trang ");
                            x.CurrentPageNumber();
                            x.Span(" / ");
                            x.TotalPages();
                        });
                    });
                }).GeneratePdf(destinationPdfPath);
            }, ct).ConfigureAwait(false);

            return Result<string>.Ok(destinationPdfPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to export ledger PDF for vault {VaultId}.", vaultId);
            return Result<string>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    private async Task<Result<IReadOnlyList<ExportLedgerRow>>> QueryExportRowsAsync(string vaultId, CancellationToken ct)
    {
        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<IReadOnlyList<ExportLedgerRow>>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        try
        {
            var rows = new List<ExportLedgerRow>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT je.entry_date, je.id, je.status, je.entry_type, je.description,
                       a.name, COALESCE(c.name, ''), jl.direction, jl.amount_minor, jl.currency, jl.base_amount_minor, COALESCE(jl.memo, '')
                FROM journal_lines jl
                INNER JOIN journal_entries je ON je.id = jl.entry_id
                INNER JOIN accounts a ON a.id = jl.account_id
                LEFT JOIN categories c ON c.id = jl.category_id
                ORDER BY je.entry_date DESC, je.id ASC;
                """;

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new ExportLedgerRow(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.GetInt64(8),
                    reader.GetString(9),
                    reader.GetInt64(10),
                    reader.GetString(11)));
            }

            return Result<IReadOnlyList<ExportLedgerRow>>.Ok(rows);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to query ledger rows for export in vault {VaultId}.", vaultId);
            return Result<IReadOnlyList<ExportLedgerRow>>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    private static async Task<bool> IsZipArchiveAsync(string filePath, CancellationToken ct)
    {
        var header = new byte[4];
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var read = await fs.ReadAsync(header.AsMemory(0, 4), ct).ConfigureAwait(false);
        return read == 4 && header[0] == 0x50 && header[1] == 0x4B && header[2] == 0x03 && header[3] == 0x04;
    }

    private static async Task<Result<string>> ExtractAndVerifyV2PackageAsync(
        string zipPath,
        string extractDir,
        CancellationToken ct)
    {
        var rootNormalized = Path.GetFullPath(extractDir) + Path.DirectorySeparatorChar;
        await using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            var targetPath = Path.GetFullPath(Path.Combine(extractDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!targetPath.StartsWith(rootNormalized, StringComparison.OrdinalIgnoreCase))
            {
                return ErrorCatalog.Fail<string>(ErrorCodes.IoPathTraversal);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            await using var src = entry.Open();
            await using var dst = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await src.CopyToAsync(dst, ct).ConfigureAwait(false);
        }

        var dbCandidate = Path.Combine(extractDir, DbEntryName);
        var manifestPath = Path.Combine(extractDir, ManifestEntryName);
        if (!File.Exists(dbCandidate) || !File.Exists(manifestPath))
        {
            return ErrorCatalog.Fail<string>(ErrorCodes.CryptoDecryptFailed);
        }

        BackupManifest? manifest;
        await using (var ms = File.OpenRead(manifestPath))
        {
            manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(ms, cancellationToken: ct).ConfigureAwait(false);
        }

        if (manifest is null || manifest.FormatVersion != BackupFormatVersionV2)
        {
            return ErrorCatalog.Fail<string>(ErrorCodes.CryptoDecryptFailed);
        }

        var dbBytes = await File.ReadAllBytesAsync(dbCandidate, ct).ConfigureAwait(false);
        var actualDbHash = Convert.ToHexString(SHA256.HashData(dbBytes));
        if (!string.Equals(actualDbHash, manifest.DbSha256, StringComparison.OrdinalIgnoreCase))
        {
            return ErrorCatalog.Fail<string>(ErrorCodes.CryptoDecryptFailed);
        }

        foreach (var rcpt in manifest.Receipts)
        {
            ct.ThrowIfCancellationRequested();
            var rcptPath = Path.GetFullPath(Path.Combine(extractDir, "receipts", rcpt.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!rcptPath.StartsWith(rootNormalized, StringComparison.OrdinalIgnoreCase) || !File.Exists(rcptPath))
            {
                return ErrorCatalog.Fail<string>(ErrorCodes.CryptoDecryptFailed);
            }

            var rcptBytes = await File.ReadAllBytesAsync(rcptPath, ct).ConfigureAwait(false);
            var actualHash = Convert.ToHexString(SHA256.HashData(rcptBytes));
            if (!string.Equals(actualHash, rcpt.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return ErrorCatalog.Fail<string>(ErrorCodes.CryptoDecryptFailed);
            }
        }

        return Result<string>.Ok(dbCandidate);
    }

    private static void EnsureParentDirectory(string path)
    {
        var parentDir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }
    }

    private static string CsvEscape(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore transient temp cleanup errors.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Ignore transient temp cleanup errors.
        }
    }
}
