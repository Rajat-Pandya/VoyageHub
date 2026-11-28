using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VoyageHub.Business.Services;

/// <summary>
/// Abstraction for storing and retrieving expense receipt proof files.
/// </summary>
public interface IFileStorage
{
    Task SaveAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken = default);
    Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken = default);
    Task DeleteAsync(string blobName, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(string blobName, CancellationToken cancellationToken = default);
}

/// <summary>
/// No-op fallback storage used when optional cleanup is omitted in unit tests.
/// </summary>
public sealed class NullFileStorage : IFileStorage
{
    public static readonly NullFileStorage Instance = new();

    private NullFileStorage()
    {
    }

    public Task SaveAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken = default) =>
        Task.FromResult<Stream?>(null);

    public Task DeleteAsync(string blobName, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<bool> ExistsAsync(string blobName, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}
