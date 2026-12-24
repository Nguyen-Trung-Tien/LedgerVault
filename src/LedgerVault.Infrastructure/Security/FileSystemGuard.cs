using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Security;

/// <summary>
/// Hardened file access guard combining SafePathValidator (Path.GetFullPath + root check + ADS/reserved names)
/// with size limits, magic-byte validation, disk free space, and write-permission checks.
/// </summary>
public sealed class FileSystemGuard(
    ISafePathValidator safePathValidator,
    ILogger<FileSystemGuard> logger) : IFileSystemGuard
{
    public async Task<Result<string>> ValidateFileAsync(
        string candidatePath,
        string allowedRoot,
        FileAccessOptions? options = null,
        CancellationToken ct = default)
    {
        options ??= new FileAccessOptions();

        var pathResult = safePathValidator.ValidateUnderRoot(candidatePath, allowedRoot, options.AllowedExtensions);
        if (!pathResult.IsSuccess || pathResult.Value is null)
        {
            return pathResult;
        }

        return await ValidateNormalizedFileAsync(pathResult.Value, options, ct).ConfigureAwait(false);
    }

    public async Task<Result<string>> ValidateExternalFileAsync(
        string candidatePath,
        FileAccessOptions? options = null,
        CancellationToken ct = default)
    {
        options ??= new FileAccessOptions();

        var pathResult = safePathValidator.ValidateExternalPath(candidatePath, options.AllowedExtensions);
        if (!pathResult.IsSuccess || pathResult.Value is null)
        {
            return pathResult;
        }

        return await ValidateNormalizedFileAsync(pathResult.Value, options, ct).ConfigureAwait(false);
    }

    private async Task<Result<string>> ValidateNormalizedFileAsync(
        string normalizedPath,
        FileAccessOptions options,
        CancellationToken ct)
    {
        try
        {
            var exists = File.Exists(normalizedPath);
            if (options.RequireExists && !exists)
            {
                return ErrorCatalog.Fail<string>(ErrorCodes.IoFileNotFound);
            }

            if (exists)
            {
                var info = new FileInfo(normalizedPath);
                if (options.MaxSizeBytes > 0 && info.Length > options.MaxSizeBytes)
                {
                    return ErrorCatalog.Fail<string>(
                        ErrorCodes.IoFileTooLarge,
                        new Dictionary<string, string>
                        {
                            ["maxSizeBytes"] = options.MaxSizeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            ["actualSizeBytes"] = info.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        });
                }

                if (options.CheckMagicBytes)
                {
                    var ext = Path.GetExtension(normalizedPath);
                    var header = new byte[8];
                    await using var fs = new FileStream(
                        normalizedPath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite,
                        bufferSize: 16,
                        useAsync: true);
                    var read = await fs.ReadAsync(header.AsMemory(0, header.Length), ct).ConfigureAwait(false);
                    if (!safePathValidator.HasValidMagicBytes(header.AsSpan(0, read), ext))
                    {
                        return ErrorCatalog.Fail<string>(ErrorCodes.IoImageDecodeFailed);
                    }
                }
            }

            if (options.CheckWritePermission)
            {
                var targetDir = Path.GetDirectoryName(normalizedPath);
                if (string.IsNullOrWhiteSpace(targetDir))
                {
                    return ErrorCatalog.Fail<string>(ErrorCodes.IoPathTraversal);
                }

                var writableResult = EnsureDirectoryWritable(targetDir, options.RequiredFreeBytes);
                if (!writableResult.IsSuccess)
                {
                    return Result<string>.Fail(writableResult.Error ?? ErrorCatalog.Create(ErrorCodes.OsPermDenied));
                }
            }
            else if (options.RequiredFreeBytes > 0)
            {
                var spaceCheck = CheckFreeSpace(normalizedPath, options.RequiredFreeBytes);
                if (!spaceCheck.IsSuccess)
                {
                    return Result<string>.Fail(spaceCheck.Error ?? ErrorCatalog.Create(ErrorCodes.IoDiskFull));
                }
            }

            return Result<string>.Ok(normalizedPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogWarning(ex, "Access denied validating file path.");
            return ErrorCatalog.Fail<string>(ErrorCodes.OsPermDenied);
        }
        catch (IOException ex)
        {
            logger.LogWarning(ex, "IO failure validating file path.");
            return ErrorCatalog.Fail<string>(ErrorCodes.IoFileLocked, isRetryable: true);
        }
    }

    public Result<Unit> EnsureDirectoryWritable(string directoryPath, long requiredFreeBytes = 0)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoPathTraversal);
        }

        try
        {
            var fullDir = Path.GetFullPath(directoryPath);
            Directory.CreateDirectory(fullDir);

            if (requiredFreeBytes > 0)
            {
                var spaceResult = CheckFreeSpace(fullDir, requiredFreeBytes);
                if (!spaceResult.IsSuccess)
                {
                    return spaceResult;
                }
            }

            var probePath = Path.Combine(fullDir, $".lv_write_probe_{Guid.NewGuid():N}.tmp");
            try
            {
                using (var fs = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.WriteByte(0);
                }
            }
            finally
            {
                if (File.Exists(probePath))
                {
                    File.Delete(probePath);
                }
            }

            return Result<Unit>.Ok(Unit.Value);
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogWarning(ex, "Directory write check denied.");
            return ErrorCatalog.Fail<Unit>(ErrorCodes.OsPermDenied);
        }
        catch (IOException ex)
        {
            logger.LogWarning(ex, "Directory write check failed.");
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileLocked, isRetryable: true);
        }
    }

    private static Result<Unit> CheckFreeSpace(string path, long requiredFreeBytes)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        if (string.IsNullOrWhiteSpace(root))
        {
            return Result<Unit>.Ok(Unit.Value);
        }

        var drive = new DriveInfo(root);
        if (drive.IsReady && drive.AvailableFreeSpace < requiredFreeBytes)
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoDiskFull);
        }

        return Result<Unit>.Ok(Unit.Value);
    }
}
