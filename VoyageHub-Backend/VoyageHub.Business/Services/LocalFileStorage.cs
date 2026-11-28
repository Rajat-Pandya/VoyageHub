using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace VoyageHub.Business.Services;

/// <summary>
/// Local-disk implementation of <see cref="IFileStorage"/> for development and single-instance hosting.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    private readonly string _basePath;
    private readonly string _basePathWithSeparator;

    public LocalFileStorage(string contentRootPath, IConfiguration? configuration = null)
    {
        var configuredPath = configuration?["Storage:ReceiptsPath"];
        string resolved;
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var trimmed = configuredPath.Trim();
            if (!Path.IsPathRooted(trimmed))
            {
                throw new InvalidOperationException("Startup failed: Storage:ReceiptsPath must be an absolute path.");
            }
            resolved = Path.GetFullPath(trimmed);
        }
        else
        {
            resolved = Path.GetFullPath(Path.Combine(contentRootPath, "App_Data", "Receipts"));
        }

        _basePath = resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _basePathWithSeparator = _basePath + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(_basePath);
    }

    public async Task SaveAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        var filePath = ResolveSafePath(blobName);
        if (content.CanSeek)
        {
            content.Position = 0;
        }

        await using var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        await content.CopyToAsync(stream, cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken = default)
    {
        var filePath = ResolveSafePath(blobName);
        if (!File.Exists(filePath))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Task.FromResult<Stream?>(stream);
    }

    public Task DeleteAsync(string blobName, CancellationToken cancellationToken = default)
    {
        var filePath = ResolveSafePath(blobName);
        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }

        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string blobName, CancellationToken cancellationToken = default)
    {
        var filePath = ResolveSafePath(blobName);
        return Task.FromResult(File.Exists(filePath));
    }

    internal string ResolveSafePath(string blobName)
    {
        if (string.IsNullOrWhiteSpace(blobName) ||
            blobName.Contains('/') ||
            blobName.Contains('\\') ||
            blobName.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid file name.", nameof(blobName));
        }

        var fileName = Path.GetFileName(blobName);
        if (!string.Equals(fileName, blobName, StringComparison.Ordinal) ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Invalid file name.", nameof(blobName));
        }

        var combined = Path.GetFullPath(Path.Combine(_basePath, fileName));
        if (!combined.StartsWith(_basePathWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Invalid file path.", nameof(blobName));
        }

        return combined;
    }
}
