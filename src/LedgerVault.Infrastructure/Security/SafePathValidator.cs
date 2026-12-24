using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;

namespace LedgerVault.Infrastructure.Security;

public sealed class SafePathValidator : ISafePathValidator
{
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public Result<string> ValidateUnderRoot(
        string candidatePath,
        string allowedRoot,
        IReadOnlyCollection<string>? allowedExtensions = null)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(allowedRoot))
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        if (candidatePath.Contains('\0', StringComparison.Ordinal))
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        // Block NTFS Alternate Data Streams (ignore drive colon at index 1 like "C:\")
        var colonIndex = candidatePath.IndexOf(':', 2);
        if (colonIndex >= 0)
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        string normalizedRoot;
        string normalizedCandidate;
        try
        {
            normalizedRoot = Path.GetFullPath(allowedRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            normalizedCandidate = Path.GetFullPath(candidatePath);
        }
        catch (Exception)
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        var rootPrefix = normalizedRoot + Path.DirectorySeparatorChar;
        if (!normalizedCandidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        var fileNameWithoutExt = Path.GetFileNameWithoutExtension(normalizedCandidate);
        if (!string.IsNullOrEmpty(fileNameWithoutExt) && ReservedDeviceNames.Contains(fileNameWithoutExt))
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        if (allowedExtensions is { Count: > 0 })
        {
            var ext = Path.GetExtension(normalizedCandidate);
            if (string.IsNullOrEmpty(ext) ||
                !allowedExtensions.Any(a => string.Equals(a, ext, StringComparison.OrdinalIgnoreCase)))
            {
                return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
            }
        }

        return Result<string>.Ok(normalizedCandidate);
    }

    public Result<string> ValidateExternalPath(
        string candidatePath,
        IReadOnlyCollection<string>? allowedExtensions = null)
    {
        if (string.IsNullOrWhiteSpace(candidatePath))
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        if (candidatePath.Contains('\0', StringComparison.Ordinal))
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        // Block NTFS Alternate Data Streams (ignore drive colon at index 1 like "C:\")
        var colonIndex = candidatePath.IndexOf(':', 2);
        if (colonIndex >= 0)
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        string normalizedCandidate;
        try
        {
            normalizedCandidate = Path.GetFullPath(candidatePath);
        }
        catch (Exception)
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        var fileNameWithoutExt = Path.GetFileNameWithoutExtension(normalizedCandidate);
        if (!string.IsNullOrEmpty(fileNameWithoutExt) && ReservedDeviceNames.Contains(fileNameWithoutExt))
        {
            return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
        }

        if (allowedExtensions is { Count: > 0 })
        {
            var ext = Path.GetExtension(normalizedCandidate);
            if (string.IsNullOrEmpty(ext) ||
                !allowedExtensions.Any(a => string.Equals(a, ext, StringComparison.OrdinalIgnoreCase)))
            {
                return Result<string>.Fail(ErrorCodes.IoPathTraversal, ErrorI18nKeys.IoPathTraversal);
            }
        }

        return Result<string>.Ok(normalizedCandidate);
    }

    public bool HasValidMagicBytes(ReadOnlySpan<byte> headerBytes, string extension) =>
        extension.Trim().ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => headerBytes.Length >= 3 &&
                headerBytes[0] == 0xFF && headerBytes[1] == 0xD8 && headerBytes[2] == 0xFF,
            ".png" => headerBytes.Length >= 4 &&
                headerBytes[0] == 0x89 && headerBytes[1] == 0x50 &&
                headerBytes[2] == 0x4E && headerBytes[3] == 0x47,
            ".pdf" => headerBytes.Length >= 5 &&
                headerBytes[0] == 0x25 && headerBytes[1] == 0x50 &&
                headerBytes[2] == 0x44 && headerBytes[3] == 0x46 && headerBytes[4] == 0x2D,
            _ => false
        };
}
