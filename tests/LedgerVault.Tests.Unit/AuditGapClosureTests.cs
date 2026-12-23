using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Import;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using LedgerVault.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class AuditGapClosureTests
{
    [Theory]
    [InlineData("1.250.000,50", ",", 1250000.50)]
    [InlineData("1.250.000", ",", 1250000)]
    [InlineData("-50.000,25 ₫", ",", -50000.25)]
    [InlineData("1,250,000.50", ".", 1250000.50)]
    [InlineData("$1,250.75", ".", 1250.75)]
    [InlineData("-42.10", ".", -42.10)]
    public void StatementImport_TryParseLocalizedAmount_ParsesVnAndUsFormats(string raw, string decimalSep, decimal expected)
    {
        var ok = StatementImportService.TryParseLocalizedAmount(raw, decimalSep, out var actual);
        Assert.True(ok);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ReceiptVault_HasValidMagicBytes_ValidatesSignaturesAndRejectsSpoofedFiles()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10];
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00];
        byte[] webp = [(byte)'R', (byte)'I', (byte)'F', (byte)'F', 0x00, 0x00, 0x00, 0x00, (byte)'W', (byte)'E', (byte)'B', (byte)'P'];
        byte[] pdf = [(byte)'%', (byte)'P', (byte)'D', (byte)'F', (byte)'-', (byte)'1', (byte)'.', (byte)'7'];
        byte[] spoofedText = "hello world not an image"u8.ToArray();

        Assert.True(ReceiptVaultService.HasValidMagicBytes(jpeg, ".jpg"));
        Assert.True(ReceiptVaultService.HasValidMagicBytes(jpeg, ".jpeg"));
        Assert.True(ReceiptVaultService.HasValidMagicBytes(png, ".png"));
        Assert.True(ReceiptVaultService.HasValidMagicBytes(webp, ".webp"));
        Assert.True(ReceiptVaultService.HasValidMagicBytes(pdf, ".pdf"));

        Assert.False(ReceiptVaultService.HasValidMagicBytes(spoofedText, ".jpg"));
        Assert.False(ReceiptVaultService.HasValidMagicBytes(spoofedText, ".png"));
        Assert.False(ReceiptVaultService.HasValidMagicBytes(spoofedText, ".pdf"));
        Assert.False(ReceiptVaultService.HasValidMagicBytes(png, ".jpg"));
    }

    [Fact]
    public async Task StatementImport_TemplateCrud_RoundTripsCleanly()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"lv-tpl-{Guid.NewGuid():N}.db");
        try
        {
            await using (var init = new SqliteConnection($"Data Source={dbPath}"))
            {
                await init.OpenAsync();
                await using var cmd = init.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE import_templates (
                        id TEXT PRIMARY KEY NOT NULL,
                        name TEXT NOT NULL UNIQUE,
                        delimiter TEXT NOT NULL,
                        encoding TEXT NOT NULL,
                        date_format TEXT NOT NULL,
                        decimal_separator TEXT NOT NULL,
                        column_map_json TEXT NOT NULL,
                        skip_header_rows INTEGER NOT NULL DEFAULT 1
                    );
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var factory = new TestConnectionFactory(dbPath);
            var svc = new StatementImportService(factory, null!, null!, null!, NullLogger<StatementImportService>.Instance);

            var mapping = new CsvColumnMapping(";", 0, 2, 3, 2, "windows-1258", ",");
            var saveRes = await svc.SaveImportTemplateAsync(new SaveImportTemplateRequest("default", null, "Vietcombank", "dd/MM/yyyy", mapping));
            Assert.True(saveRes.IsSuccess);
            Assert.NotNull(saveRes.Value);

            var listRes = await svc.ListImportTemplatesAsync("default");
            Assert.True(listRes.IsSuccess);
            var tpl = Assert.Single(listRes.Value!);
            Assert.Equal("Vietcombank", tpl.Name);
            Assert.Equal("windows-1258", tpl.Encoding);
            Assert.Equal(",", tpl.DecimalSeparator);
            Assert.Equal(";", tpl.ColumnMapping.Delimiter);

            var delRes = await svc.DeleteImportTemplateAsync("default", tpl.Id);
            Assert.True(delRes.IsSuccess);

            var afterDel = await svc.ListImportTemplatesAsync("default");
            Assert.Empty(afterDel.Value!);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }
        }
    }

    [Fact]
    public async Task BackupRestore_PasswordUnder10Chars_IsRejected()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"lv-bkp-{Guid.NewGuid():N}.db");
        var tempDir = Path.Combine(Path.GetTempPath(), $"lv-bkptmp-{Guid.NewGuid():N}");
        try
        {
            var appPaths = new AppPaths(tempDir);
            var svc = new BackupRestoreService(
                new TestConnectionFactory(dbPath),
                null!,
                appPaths,
                null!,
                NullLogger<BackupRestoreService>.Instance);

            var res = await svc.CreateEncryptedBackupAsync("default", Path.Combine(tempDir, "out.lvbackup"), "123456789");
            Assert.False(res.IsSuccess);
            Assert.Equal(ErrorCodes.ValidationRequired, res.Error?.Code);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task BackupRestore_ExportExcelAndPdf_GenerateValidFiles()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"lv-exp-{Guid.NewGuid():N}.db");
        var tempDir = Path.Combine(Path.GetTempPath(), $"lv-exptmp-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempDir);
            await using (var init = new SqliteConnection($"Data Source={dbPath}"))
            {
                await init.OpenAsync();
                await using var cmd = init.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE accounts (id TEXT PRIMARY KEY, name TEXT);
                    CREATE TABLE categories (id TEXT PRIMARY KEY, name TEXT);
                    CREATE TABLE journal_entries (id TEXT PRIMARY KEY, entry_date TEXT, status TEXT, entry_type TEXT, description TEXT);
                    CREATE TABLE journal_lines (id TEXT PRIMARY KEY, entry_id TEXT, account_id TEXT, category_id TEXT, direction TEXT, amount_minor INTEGER, currency TEXT, base_amount_minor INTEGER, memo TEXT);
                    INSERT INTO accounts VALUES ('a1', 'Tiền mặt');
                    INSERT INTO categories VALUES ('c1', 'Ăn uống');
                    INSERT INTO journal_entries VALUES ('e1', '2026-12-20', 'POSTED', 'STANDARD', 'Cà phê sáng');
                    INSERT INTO journal_lines VALUES ('l1', 'e1', 'a1', 'c1', 'DEBIT', 45000, 'VND', 45000, 'Ghi chú tiếng Việt');
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var svc = new BackupRestoreService(
                new TestConnectionFactory(dbPath),
                null!,
                new AppPaths(tempDir),
                null!,
                NullLogger<BackupRestoreService>.Instance);

            var xlsxPath = Path.Combine(tempDir, "ledger.xlsx");
            var pdfPath = Path.Combine(tempDir, "ledger.pdf");

            var xlsxRes = await svc.ExportLedgerExcelAsync("default", xlsxPath);
            Assert.True(xlsxRes.IsSuccess);
            var xlsxBytes = await File.ReadAllBytesAsync(xlsxPath);
            Assert.True(xlsxBytes.Length > 100);
            Assert.Equal((byte)'P', xlsxBytes[0]);
            Assert.Equal((byte)'K', xlsxBytes[1]);

            var pdfRes = await svc.ExportLedgerPdfAsync("default", pdfPath);
            Assert.True(pdfRes.IsSuccess);
            var pdfBytes = await File.ReadAllBytesAsync(pdfPath);
            Assert.True(pdfBytes.Length > 100);
            Assert.Equal((byte)'%', pdfBytes[0]);
            Assert.Equal((byte)'P', pdfBytes[1]);
            Assert.Equal((byte)'D', pdfBytes[2]);
            Assert.Equal((byte)'F', pdfBytes[3]);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class TestConnectionFactory(string dbPath) : ISqliteConnectionFactory
    {
        public SemaphoreSlim WriteGate { get; } = new(1, 1);

        public async Task<Result<SqliteConnection>> OpenVaultConnectionAsync(string vaultId, CancellationToken ct = default)
        {
            var conn = new SqliteConnection($"Data Source={dbPath}");
            await conn.OpenAsync(ct);
            return Result<SqliteConnection>.Ok(conn);
        }
    }
}
