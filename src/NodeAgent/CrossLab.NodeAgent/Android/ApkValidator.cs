using System.IO.Compression;
using System.Security.Cryptography;

namespace CrossLab.NodeAgent.Android;

public sealed record ApkValidationResult(
    bool IsValid,
    string? Error,
    string? Sha256,
    long SizeBytes);

/// <summary>
/// Validates uploaded APK bytes before they touch ADB. Checks size bounds, ZIP magic, presence of
/// <c>AndroidManifest.xml</c> without extracting any entry (zip-slip safe), and computes SHA-256.
/// </summary>
public static class ApkValidator
{
    public const long DefaultMaxApkSizeBytes = 200L * 1024 * 1024;

    public static ApkValidationResult Validate(ReadOnlySpan<byte> content, long maxSizeBytes = DefaultMaxApkSizeBytes)
    {
        if (content.Length == 0)
        {
            return new ApkValidationResult(false, "The APK file is empty.", null, 0);
        }

        if (content.Length > maxSizeBytes)
        {
            return new ApkValidationResult(false, $"The APK exceeds the maximum allowed size of {maxSizeBytes} bytes.", null, content.Length);
        }

        if (content.Length < 4 || content[0] != 0x50 || content[1] != 0x4B || content[2] != 0x03 || content[3] != 0x04)
        {
            return new ApkValidationResult(false, "The uploaded file is not a valid APK/ZIP archive.", null, content.Length);
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        using var stream = new MemoryStream(content.ToArray(), writable: false);
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            var hasManifest = archive.Entries.Any(e => string.Equals(e.FullName, "AndroidManifest.xml", StringComparison.Ordinal));
            if (!hasManifest)
            {
                return new ApkValidationResult(false, "The archive does not contain AndroidManifest.xml.", sha256, content.Length);
            }
        }
        catch (InvalidDataException)
        {
            return new ApkValidationResult(false, "The uploaded APK archive is corrupted or truncated.", sha256, content.Length);
        }

        return new ApkValidationResult(true, null, sha256, content.Length);
    }

    public static async Task<ApkValidationResult> ValidateStreamAsync(
        Stream stream, long maxSizeBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxSizeBytes)
            {
                return new ApkValidationResult(
                    false, $"The APK exceeds the maximum allowed size of {maxSizeBytes} bytes.", null, total);
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return Validate(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), maxSizeBytes);
    }

    public static bool IsSafeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        return fileName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)
            && !fileName.Contains("..", StringComparison.Ordinal)
            && fileName.IndexOfAny(['/', '\\', ':', '\0']) < 0;
    }
}
