using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Moq;
using VoyageHub.Api.Controllers;
using VoyageHub.Business.Dtos;
using VoyageHub.Business.Services;
using VoyageHub.Data.Entities;
using VoyageHub.Data.Repositories;
using Xunit;

namespace VoyageHub.Tests;

public sealed class InMemoryFakeFileStorage : IFileStorage
{
    public ConcurrentDictionary<string, (byte[] Data, string ContentType)> Blobs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> DeletedBlobs { get; } = new();
    public bool ThrowOnDelete { get; set; }

    public async Task SaveAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        using var ms = new MemoryStream();
        if (content.CanSeek) content.Position = 0;
        await content.CopyToAsync(ms, cancellationToken);
        Blobs[blobName] = (ms.ToArray(), contentType);
    }

    public Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken = default)
    {
        if (!Blobs.TryGetValue(blobName, out var entry))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new MemoryStream(entry.Data);
        return Task.FromResult<Stream?>(stream);
    }

    public Task DeleteAsync(string blobName, CancellationToken cancellationToken = default)
    {
        if (ThrowOnDelete)
        {
            throw new IOException("Simulated delete failure");
        }

        DeletedBlobs.Add(blobName);
        Blobs.TryRemove(blobName, out _);
        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string blobName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Blobs.ContainsKey(blobName));
}

public class FileStorageTests : IDisposable
{
    private readonly string _tempRoot;

    public FileStorageTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "VoyageHubStorageTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, true); } catch { /* ignore */ }
        }
        GC.SuppressFinalize(this);
    }

    private static FormFile CreateFormFile(string name, byte[] bytes) =>
        new(new MemoryStream(bytes), 0, bytes.Length, "file", name);

    [Fact]
    public async Task UploadProof_RejectsExeRenamedToPdf_Oversized_AndDisallowedTypes()
    {
        var fakeStorage = new InMemoryFakeFileStorage();
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Storage:MaxFileSizeMb"] = "5" })
            .Build();
        var controller = new ExpensesController(Mock.Of<IExpenseService>(), fakeStorage, cfg)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        // .exe renamed to .pdf (MZ header instead of %PDF-)
        var fakePdf = CreateFormFile("payload.pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00 });
        var sigRes = await controller.UploadProof(fakePdf, CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(sigRes);
        Assert.Empty(fakeStorage.Blobs);

        // .webp disallowed
        var webp = CreateFormFile("img.webp", Encoding.ASCII.GetBytes("RIFF1234WEBP"));
        var extRes = await controller.UploadProof(webp, CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(extRes);

        // Oversized (> 5 MB)
        var oversizedBytes = new byte[5 * 1024 * 1024 + 1];
        Encoding.ASCII.GetBytes("%PDF-").CopyTo(oversizedBytes, 0);
        var oversized = CreateFormFile("huge.pdf", oversizedBytes);
        var sizeRes = await controller.UploadProof(oversized, CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(sizeRes);
    }

    [Fact]
    public async Task UploadProof_UsesRandomGuidName_NeverUserFileName()
    {
        var fakeStorage = new InMemoryFakeFileStorage();
        var controller = new ExpensesController(Mock.Of<IExpenseService>(), fakeStorage, new ConfigurationBuilder().Build())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var pdf = CreateFormFile("my_secret_invoice_2026.pdf", Encoding.ASCII.GetBytes("%PDF-1.7 body"));
        var res = await controller.UploadProof(pdf, CancellationToken.None);
        Assert.IsType<OkObjectResult>(res);

        Assert.Single(fakeStorage.Blobs);
        var storedKey = Assert.Single(fakeStorage.Blobs.Keys);
        Assert.DoesNotContain("my_secret_invoice", storedKey, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".pdf", storedKey);
        Assert.True(Guid.TryParseExact(Path.GetFileNameWithoutExtension(storedKey), "N", out _));
    }

    [Fact]
    public async Task GetProofFile_SetsSecurityHeaders_AndRejectsTraversal()
    {
        var fakeStorage = new InMemoryFakeFileStorage();
        var ownerId = Guid.NewGuid();
        var blobName = $"{Guid.NewGuid():N}.png";
        await fakeStorage.SaveAsync(blobName, new MemoryStream(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), "image/png");

        var expSvc = new Mock<IExpenseService>();
        expSvc.Setup(s => s.GetExpenseByProofFileNameAsync(blobName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Expense { ProofPath = $"/api/expenses/proof/{blobName}", Request = new TravelRequest { EmployeeId = ownerId } });

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, ownerId.ToString()),
                new Claim(ClaimTypes.Role, "Employee")
            }, "TestAuth"))
        };

        var controller = new ExpensesController(expSvc.Object, fakeStorage, new ConfigurationBuilder().Build())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        Assert.IsType<BadRequestObjectResult>(await controller.GetProofFile("../secret.pdf"));
        Assert.IsType<BadRequestObjectResult>(await controller.GetProofFile("sub/secret.pdf"));

        var ok = Assert.IsType<FileStreamResult>(await controller.GetProofFile(blobName));
        Assert.Equal("image/png", ok.ContentType);
        Assert.Equal("nosniff", httpContext.Response.Headers.XContentTypeOptions.ToString());
        Assert.Equal("private, no-store", httpContext.Response.Headers.CacheControl.ToString());
        await ok.FileStream.DisposeAsync();
    }

    [Fact]
    public async Task LocalFileStorage_HonorsReceiptsPath_AndBlocksTraversal()
    {
        var customPath = Path.Combine(_tempRoot, "CustomReceipts");
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Storage:ReceiptsPath"] = customPath })
            .Build();

        var storage = new LocalFileStorage(_tempRoot, cfg);
        Assert.True(Directory.Exists(customPath));

        var blob = $"{Guid.NewGuid():N}.jpg";
        await storage.SaveAsync(blob, new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }), "image/jpeg");
        Assert.True(await storage.ExistsAsync(blob));

        await using (var read = await storage.OpenReadAsync(blob))
        {
            Assert.NotNull(read);
        }

        await storage.DeleteAsync(blob);
        Assert.False(await storage.ExistsAsync(blob));
        await storage.DeleteAsync(blob); // no-op when already deleted
        Assert.Equal("application/octet-stream", ProofFileValidator.GetContentType("unknown.xyz"));

        await Assert.ThrowsAsync<ArgumentException>(() => storage.OpenReadAsync("../escape.pdf"));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveAsync("dir/file.pdf", new MemoryStream(), "application/pdf"));

        var relCfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Storage:ReceiptsPath"] = "relative/path" })
            .Build();
        Assert.Throws<InvalidOperationException>(() => new LocalFileStorage(_tempRoot, relCfg));
    }

    [Fact]
    public void AzureBlobFileStorage_RequiresAccountUrlOrConnectionString()
    {
        var emptyCfg = new ConfigurationBuilder().Build();
        Assert.Throws<InvalidOperationException>(() => new AzureBlobFileStorage(emptyCfg, isDevelopment: false));

        var connCfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:ConnectionString"] = "UseDevelopmentStorage=true",
                ["Storage:ContainerName"] = "receipts-test"
            })
            .Build();
        Assert.NotNull(new AzureBlobFileStorage(connCfg, isDevelopment: true));

        var urlCfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:AccountUrl"] = "https://voyagehubtest.blob.core.windows.net"
            })
            .Build();
        Assert.NotNull(new AzureBlobFileStorage(urlCfg, isDevelopment: false));
    }

    [Fact]
    public async Task AzureBlobFileStorage_CrudAndDevelopmentContainerCreation_WorkWithMockedClients()
    {
        var containerMock = new Mock<BlobContainerClient>();
        var blobMock = new Mock<BlobClient>();
        containerMock.Setup(c => c.GetBlobClient(It.IsAny<string>())).Returns(blobMock.Object);
        containerMock
            .Setup(c => c.CreateIfNotExistsAsync(PublicAccessType.None, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<Response<BlobContainerInfo>>());

        blobMock
            .Setup(b => b.UploadAsync(It.IsAny<Stream>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<Response<BlobContentInfo>>());
        blobMock
            .Setup(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(true, Mock.Of<Response>()));

        var devStorage = new AzureBlobFileStorage(containerMock.Object, isDevelopment: true);
        var blobName = $"{Guid.NewGuid():N}.pdf";

        await devStorage.SaveAsync(blobName, new MemoryStream(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }), "application/pdf");
        await devStorage.SaveAsync(blobName, new MemoryStream(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }), "application/pdf");

        // Cover NullFileStorage no-op fallback
        await NullFileStorage.Instance.SaveAsync(blobName, new MemoryStream(), "application/pdf");
        Assert.Null(await NullFileStorage.Instance.OpenReadAsync(blobName));
        Assert.False(await NullFileStorage.Instance.ExistsAsync(blobName));
        await NullFileStorage.Instance.DeleteAsync(blobName);

        // CreateIfNotExistsAsync only runs once in Development
        containerMock.Verify(
            c => c.CreateIfNotExistsAsync(PublicAccessType.None, null, null, It.IsAny<CancellationToken>()),
            Times.Once);

        blobMock.Setup(b => b.ExistsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(true, Mock.Of<Response>()));
        blobMock.Setup(b => b.OpenReadAsync(It.IsAny<BlobOpenReadOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream(new byte[] { 1, 2, 3 }));
        blobMock.Setup(b => b.OpenReadAsync(It.IsAny<long>(), It.IsAny<int?>(), It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream(new byte[] { 1, 2, 3 }));

        Assert.True(await devStorage.ExistsAsync(blobName));
        await using (var opened = await devStorage.OpenReadAsync(blobName))
        {
            Assert.NotNull(opened);
        }

        // Missing blob returns null
        blobMock.Setup(b => b.ExistsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(false, Mock.Of<Response>()));
        Assert.Null(await devStorage.OpenReadAsync(blobName));

        // 404 RequestFailedException returns null
        blobMock.Setup(b => b.ExistsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException(404, "Not found"));
        Assert.Null(await devStorage.OpenReadAsync(blobName));

        await devStorage.DeleteAsync(blobName);
        blobMock.Verify(
            b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>()),
            Times.Once);

        await Assert.ThrowsAsync<ArgumentException>(() => devStorage.SaveAsync("../bad.pdf", new MemoryStream(), "application/pdf"));
        await Assert.ThrowsAsync<ArgumentException>(() => devStorage.OpenReadAsync("sub/bad.pdf"));
        await Assert.ThrowsAsync<ArgumentException>(() => devStorage.DeleteAsync(string.Empty));
    }

    [Fact]
    public async Task ExpenseService_AttachProof_BestEffortDeletesOldBlob_AndIgnoresDeleteErrors()
    {
        var oldBlob = $"{Guid.NewGuid():N}.pdf";
        var newBlob = $"{Guid.NewGuid():N}.pdf";
        var expenseId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var expense = new Expense
        {
            Id = expenseId,
            ProofPath = $"/api/expenses/proof/{oldBlob}",
            Request = new TravelRequest { EmployeeId = userId }
        };

        var repoMock = new Mock<IExpenseRepository>();
        repoMock.Setup(r => r.GetByIdWithRequestAsync(expenseId, It.IsAny<CancellationToken>())).ReturnsAsync(expense);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.UserId).Returns(userId);
        currentUser.Setup(c => c.UserRole).Returns("Employee");

        var fakeStorage = new InMemoryFakeFileStorage();
        var svc = new ExpenseService(repoMock.Object, Mock.Of<IAuditService>(), currentUser.Object, fakeStorage);

        var (ok1, _, _) = await svc.AttachProofAsync(expenseId, $"/api/expenses/proof/{newBlob}");
        Assert.True(ok1);
        Assert.Contains(oldBlob, fakeStorage.DeletedBlobs);

        // Best-effort: failure on DeleteAsync must not break AttachProofAsync
        fakeStorage.ThrowOnDelete = true;
        var nextBlob = $"{Guid.NewGuid():N}.png";
        var (ok2, _, _) = await svc.AttachProofAsync(expenseId, $"/api/expenses/proof/{nextBlob}");
        Assert.True(ok2);

        // Same proof path skips DeleteAsync; GetExpenseByProofFileNameAsync delegates to repo
        var (ok3, _, _) = await svc.AttachProofAsync(expenseId, $"/api/expenses/proof/{nextBlob}");
        Assert.True(ok3);
        repoMock.Setup(r => r.GetByProofFileNameAsync(nextBlob, It.IsAny<CancellationToken>())).ReturnsAsync(expense);
        Assert.Same(expense, await svc.GetExpenseByProofFileNameAsync(nextBlob));
    }

    [Fact]
    public async Task ExpensesController_AttachProof_DeletesUploadedBlob_WhenExpenseNotFound()
    {
        var expSvc = new Mock<IExpenseService>();
        expSvc.Setup(s => s.AttachProofAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((false, "Expense not found.", string.Empty));

        var fakeStorage = new InMemoryFakeFileStorage();
        var controller = new ExpensesController(expSvc.Object, fakeStorage, new ConfigurationBuilder().Build());

        var pdfBytes = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34 };
        await using var stream = new MemoryStream(pdfBytes);
        var formFile = new FormFile(stream, 0, pdfBytes.Length, "file", "receipt.pdf");

        var result = await controller.AttachProof(Guid.NewGuid(), formFile, CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(result);
        Assert.Single(fakeStorage.DeletedBlobs);
    }
}
