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

        if (HasUnsafeRawPathSyntax(candidatePath))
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

        if (IsReservedDeviceName(normalizedCandidate) || HasReparsePointInHierarchy(normalizedCandidate, normalizedRoot))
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
        if (string.IsNullOrWhiteSpace(candidatePath) || HasUnsafeRawPathSyntax(candidatePath))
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

        if (IsReservedDeviceName(normalizedCandidate) || HasReparsePointInHierarchy(normalizedCandidate, stopAtRoot: null))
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

    private static bool HasUnsafeRawPathSyntax(string rawPath)
    {
        var trimmed = rawPath.Trim();
        if (trimmed.Contains('\0', StringComparison.Ordinal))
        {
            return true;
        }

        // Block UNC paths (\\server\share) and Win32 device paths (\\.\, \\?\)
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        // Block drive-relative paths like "C:foo" (must be "C:\" or "C:/")
        if (trimmed.Length >= 2 && trimmed[1] == ':' && (trimmed.Length == 2 || (trimmed[2] != '\\' && trimmed[2] != '/')))
        {
            return true;
        }

        // Block NTFS Alternate Data Streams (ignore drive colon at index 1 like "C:\")
        if (trimmed.IndexOf(':', 2) >= 0)
        {
            return true;
        }

        return false;
    }

    private static bool IsReservedDeviceName(string fullPath)
    {
        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrEmpty(fileName))
        {
            return false;
        }

        // Check segment before the FIRST dot so "CON.tar.gz" or "NUL.pdf.txt" are also blocked
        var dotIdx = fileName.IndexOf('.');
        var stem = (dotIdx >= 0 ? fileName[..dotIdx] : fileName).TrimEnd(' ');
        return !string.IsNullOrEmpty(stem) && ReservedDeviceNames.Contains(stem);
    }

    private static bool HasReparsePointInHierarchy(string fullPath, string? stopAtRoot)
    {
        try
        {
            var cur = fullPath;
            while (!string.IsNullOrEmpty(cur))
            {
                if (File.Exists(cur) || Directory.Exists(cur))
                {
                    var attrs = File.GetAttributes(cur);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                    {
                        return true;
                    }
                }

                if (stopAtRoot is not null && string.Equals(cur.TrimEnd('\\', '/'), stopAtRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                var parent = Path.GetDirectoryName(cur);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                cur = parent;
            }
        }
        catch
        {
            // If attributes cannot be read due to permissions, fail safe.
            return true;
        }

        return false;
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
