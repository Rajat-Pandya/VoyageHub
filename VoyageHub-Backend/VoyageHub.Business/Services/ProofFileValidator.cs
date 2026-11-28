using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace VoyageHub.Business.Services;

/// <summary>
/// Validates uploaded receipt proof files by extension, file signature (magic bytes), and size limit.
/// </summary>
public static class ProofFileValidator
{
    private const int DefaultMaxFileSizeMb = 5;

    private static readonly Dictionary<string, string> ExtensionToContentType = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg"
    };

    private static readonly byte[] PdfMagic = [0x25, 0x50, 0x44, 0x46, 0x2D]; // %PDF-
    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegMagic = [0xFF, 0xD8, 0xFF];

    public static long GetMaxFileSizeBytes(IConfiguration? configuration)
    {
        var mb = int.TryParse(configuration?["Storage:MaxFileSizeMb"], out var parsed) && parsed > 0
            ? parsed
            : DefaultMaxFileSizeMb;
        return (long)mb * 1024 * 1024;
    }

    public static int GetMaxFileSizeMb(IConfiguration? configuration) =>
        int.TryParse(configuration?["Storage:MaxFileSizeMb"], out var parsed) && parsed > 0
            ? parsed
            : DefaultMaxFileSizeMb;

    public static bool IsAllowedExtension(string? extension) =>
        !string.IsNullOrWhiteSpace(extension) && ExtensionToContentType.ContainsKey(extension);

    public static string GetContentType(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        return ExtensionToContentType.TryGetValue(ext, out var ct)
            ? ct
            : "application/octet-stream";
    }

    public static bool IsValidBlobName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            fileName.Contains('/') ||
            fileName.Contains('\\') ||
            fileName.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        var clean = Path.GetFileName(fileName);
        return string.Equals(clean, fileName, StringComparison.Ordinal) &&
               IsAllowedExtension(Path.GetExtension(clean));
    }

    public static async Task<(bool IsValid, string? ErrorMessage, string BlobName, string ContentType)> ValidateAndPrepareAsync(
        string? originalFileName,
        long length,
        Stream content,
        IConfiguration? configuration,
        CancellationToken cancellationToken = default)
    {
        if (length <= 0)
        {
            return (false, "No receipt or bill file uploaded.", string.Empty, string.Empty);
        }

        var maxMb = GetMaxFileSizeMb(configuration);
        var maxBytes = (long)maxMb * 1024 * 1024;
        if (length > maxBytes)
        {
            return (false, $"File size exceeds the {maxMb} MB limit.", string.Empty, string.Empty);
        }

        var ext = Path.GetExtension(originalFileName ?? string.Empty).ToLowerInvariant();
        if (!ExtensionToContentType.TryGetValue(ext, out var contentType))
        {
            return (false, "Only PDF, PNG, JPG, and JPEG files (.pdf, .png, .jpg, .jpeg) are allowed as proof.", string.Empty, string.Empty);
        }

        if (!await MatchesSignatureAsync(content, ext, cancellationToken))
        {
            return (false, "File content does not match the allowed file signature (.pdf, .png, .jpg, .jpeg).", string.Empty, string.Empty);
        }

        var blobName = $"{Guid.NewGuid():N}{ext}";
        return (true, null, blobName, contentType);
    }

    private static async Task<bool> MatchesSignatureAsync(Stream stream, string ext, CancellationToken cancellationToken)
    {
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        var header = new byte[8];
        var totalRead = 0;
        while (totalRead < header.Length)
        {
            var read = await stream.ReadAsync(header.AsMemory(totalRead, header.Length - totalRead), cancellationToken);
            if (read == 0)
            {
                break;
            }
            totalRead += read;
        }

        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        return ext switch
        {
            ".pdf" => totalRead >= PdfMagic.Length && header.AsSpan(0, PdfMagic.Length).SequenceEqual(PdfMagic),
            ".png" => totalRead >= PngMagic.Length && header.AsSpan(0, PngMagic.Length).SequenceEqual(PngMagic),
            ".jpg" or ".jpeg" => totalRead >= JpegMagic.Length && header.AsSpan(0, JpegMagic.Length).SequenceEqual(JpegMagic),
            _ => false
        };
    }
}
