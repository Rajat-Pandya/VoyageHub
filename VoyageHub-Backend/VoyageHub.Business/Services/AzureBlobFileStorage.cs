using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Configuration;

namespace VoyageHub.Business.Services;

/// <summary>
/// Azure Blob Storage implementation of <see cref="IFileStorage"/> using Managed Identity or connection string.
/// </summary>
public sealed class AzureBlobFileStorage : IFileStorage
{
    private readonly BlobContainerClient _containerClient;
    private readonly bool _isDevelopment;
    private volatile bool _containerEnsured;

    public AzureBlobFileStorage(IConfiguration configuration, bool isDevelopment)
    {
        _isDevelopment = isDevelopment;
        var containerName = string.IsNullOrWhiteSpace(configuration["Storage:ContainerName"])
            ? "receipts"
            : configuration["Storage:ContainerName"]!.Trim();

        var connectionString = configuration["Storage:ConnectionString"];
        var accountUrl = configuration["Storage:AccountUrl"];

        BlobServiceClient serviceClient;
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            serviceClient = new BlobServiceClient(connectionString.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(accountUrl))
        {
            serviceClient = new BlobServiceClient(new Uri(accountUrl.Trim()), new DefaultAzureCredential());
        }
        else
        {
            throw new InvalidOperationException(
                "AzureBlob storage requires either 'Storage:AccountUrl' or 'Storage:ConnectionString' to be configured.");
        }

        _containerClient = serviceClient.GetBlobContainerClient(containerName);
    }

    internal AzureBlobFileStorage(BlobContainerClient containerClient, bool isDevelopment = false)
    {
        _containerClient = containerClient ?? throw new ArgumentNullException(nameof(containerClient));
        _isDevelopment = isDevelopment;
    }

    public async Task SaveAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        ValidateBlobName(blobName);
        await EnsureContainerInDevelopmentAsync(cancellationToken);

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        var blobClient = _containerClient.GetBlobClient(blobName);
        var options = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType }
        };

        await blobClient.UploadAsync(content, options, cancellationToken);
    }

    public async Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken = default)
    {
        ValidateBlobName(blobName);
        var blobClient = _containerClient.GetBlobClient(blobName);

        try
        {
            if (!await blobClient.ExistsAsync(cancellationToken))
            {
                return null;
            }

            return await blobClient.OpenReadAsync(cancellationToken: cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string blobName, CancellationToken cancellationToken = default)
    {
        ValidateBlobName(blobName);
        var blobClient = _containerClient.GetBlobClient(blobName);
        await blobClient.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
    }

    public async Task<bool> ExistsAsync(string blobName, CancellationToken cancellationToken = default)
    {
        ValidateBlobName(blobName);
        var blobClient = _containerClient.GetBlobClient(blobName);
        var response = await blobClient.ExistsAsync(cancellationToken);
        return response.Value;
    }

    private async Task EnsureContainerInDevelopmentAsync(CancellationToken cancellationToken)
    {
        if (!_isDevelopment || _containerEnsured)
        {
            return;
        }

        await _containerClient.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
        _containerEnsured = true;
    }

    private static void ValidateBlobName(string blobName)
    {
        if (string.IsNullOrWhiteSpace(blobName) ||
            blobName.Contains('/') ||
            blobName.Contains('\\') ||
            blobName.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid blob name.", nameof(blobName));
        }
    }
}
