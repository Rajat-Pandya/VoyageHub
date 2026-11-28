using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Azure.Communication.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using VoyageHub.Api.Controllers;
using VoyageHub.Business.Dtos;
using VoyageHub.Business.Services;
using Xunit;
using EmailSendResult = VoyageHub.Business.Services.EmailSendResult;

namespace VoyageHub.Tests;

public class SonarCoverageBoostTests
{
    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static ControllerContext BuildControllerContext(string role, Guid? userId = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.Role, role) };
        if (userId.HasValue)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString()));
        }

        return new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"))
            }
        };
    }

    [Fact]
    public async Task NoneEmailSender_ReturnsNotConfigured()
    {
        var sender = new NoneEmailSender();
        var result = await sender.SendAsync("user@voyagehub.test", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.NotConfigured, result.Status);
    }

    [Fact]
    public async Task SmtpEmailSender_ValidatesFromAndHostConfiguration()
    {
        var logger = Mock.Of<ILogger<SmtpEmailSender>>();

        var missingFrom = new SmtpEmailSender(BuildConfig(new Dictionary<string, string?>()), logger);
        var fromResult = await missingFrom.SendAsync("user@voyagehub.test", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.Failed, fromResult.Status);
        Assert.Contains("Email:From", fromResult.ErrorMessage);

        var missingHost = new SmtpEmailSender(BuildConfig(new Dictionary<string, string?>
        {
            ["Email:From"] = "no-reply@voyagehub.test"
        }), logger);
        var hostResult = await missingHost.SendAsync("user@voyagehub.test", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.Failed, hostResult.Status);
        Assert.Contains("Email:Host", hostResult.ErrorMessage);
    }

    [Fact]
    public async Task AzureCommunicationEmailSender_HandlesValidationMissingConfigNonSucceededAndExceptions()
    {
        var logger = Mock.Of<ILogger<AzureCommunicationEmailSender>>();

        var emptySender = new AzureCommunicationEmailSender(BuildConfig(new Dictionary<string, string?>()), logger);
        var badTo = await emptySender.SendAsync("not-an-email", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.Failed, badTo.Status);

        var badFrom = await emptySender.SendAsync("user@voyagehub.test", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.Failed, badFrom.Status);
        Assert.Contains("Email:From", badFrom.ErrorMessage);

        var missingConn = new AzureCommunicationEmailSender(BuildConfig(new Dictionary<string, string?>
        {
            ["Email:From"] = "no-reply@voyagehub.test"
        }), logger);
        var connRes = await missingConn.SendAsync("user@voyagehub.test", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.Failed, connRes.Status);
        Assert.Contains("AcsConnectionString", connRes.ErrorMessage);

        var validCfg = BuildConfig(new Dictionary<string, string?>
        {
            ["Email:From"] = "no-reply@voyagehub.test",
            ["Email:AcsConnectionString"] = "endpoint=https://example.communication.azure.com/;accesskey=dGVzdA=="
        });

        var canceledMock = new Mock<IAcsEmailClient>();
        canceledMock
            .Setup(c => c.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(EmailSendStatus.Canceled);
        var canceledSender = new AzureCommunicationEmailSender(validCfg, logger, _ => canceledMock.Object);
        var canceledRes = await canceledSender.SendAsync("user@voyagehub.test", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.Failed, canceledRes.Status);

        var throwingMock = new Mock<IAcsEmailClient>();
        throwingMock
            .Setup(c => c.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("ACS failure"));
        var throwingSender = new AzureCommunicationEmailSender(validCfg, logger, _ => throwingMock.Object);
        var exRes = await throwingSender.SendAsync("user@voyagehub.test", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.Failed, exRes.Status);
    }

    [Fact]
    public async Task AuthController_GetQuickPersonas_RespectsFeatureFlag_AndHandlesExceptions()
    {
        var authMock = new Mock<IAuthService>();
        authMock.Setup(a => a.GetPersonasAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UserProfileDto> { new() { Fullname = "Rohan", Email = "rohan@voyagehub.test", Role = "Employee" } });
        authMock.Setup(a => a.LoginAsync(It.IsAny<LoginDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));
        authMock.Setup(a => a.UpdateProfileAsync(It.IsAny<UpdateProfileDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        var envMock = new Mock<IWebHostEnvironment>();
        envMock.Setup(e => e.EnvironmentName).Returns(Environments.Production);

        var disabledController = new AuthController(
            authMock.Object,
            Mock.Of<ILogger<AuthController>>(),
            envMock.Object,
            BuildConfig(new Dictionary<string, string?> { ["Features:EnableDemoPersonas"] = "false" }));

        var notFound = await disabledController.GetQuickPersonas(CancellationToken.None);
        Assert.IsType<NotFoundResult>(notFound.Result);

        var login500 = await disabledController.Login(new LoginDto(), CancellationToken.None);
        var loginObj = Assert.IsType<ObjectResult>(login500.Result);
        Assert.Equal(500, loginObj.StatusCode);

        var profile500 = await disabledController.UpdateProfile(new UpdateProfileDto(), CancellationToken.None);
        var profileObj = Assert.IsType<ObjectResult>(profile500.Result);
        Assert.Equal(500, profileObj.StatusCode);

        var enabledController = new AuthController(
            authMock.Object,
            Mock.Of<ILogger<AuthController>>(),
            envMock.Object,
            BuildConfig(new Dictionary<string, string?> { ["Features:EnableDemoPersonas"] = "true" }));

        var ok = await enabledController.GetQuickPersonas(CancellationToken.None);
        var okObj = Assert.IsType<OkObjectResult>(ok.Result);
        var list = Assert.IsType<List<UserProfileDto>>(okObj.Value);
        Assert.Single(list);
    }

    [Fact]
    public async Task EmployeesController_CreateBatchResendAndTemplate_WorkAndSetNoStoreHeader()
    {
        var empId = Guid.NewGuid();
        var empDto = new EmployeeDto
        {
            Id = empId,
            Name = "Alice",
            Email = "alice@voyagehub.test",
            Role = "Employee",
            TemporaryPassword = "Temp#Pass12345"
        };

        var empServiceMock = new Mock<IEmployeeService>();
        empServiceMock.Setup(s => s.CreateEmployeeAsync(It.IsAny<CreateEmployeeDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, "Created", empDto));
        empServiceMock.Setup(s => s.ResendCredentialsAsync(empId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, "Resent", empDto));
        empServiceMock.Setup(s => s.ResendCredentialsAsync(It.Is<Guid>(g => g != empId), It.IsAny<CancellationToken>()))
            .ReturnsAsync((false, "Employee not found.", null));
        empServiceMock.Setup(s => s.BatchUploadCsvAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BatchUploadResultDto
            {
                TotalProcessed = 1,
                SuccessCount = 1,
                FailureCount = 0,
                CreatedEmployees = new List<EmployeeDto> { empDto }
            });

        var controller = new EmployeesController(empServiceMock.Object)
        {
            ControllerContext = BuildControllerContext("Admin")
        };

        var created = await controller.CreateEmployee(new CreateEmployeeDto { Name = "Alice", Email = "alice@voyagehub.test" }, CancellationToken.None);
        Assert.IsType<CreatedAtActionResult>(created.Result);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());

        controller.Response.Headers.Clear();
        var badBatch = await controller.BatchUpload(null, CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(badBatch.Result);

        var bytes = Encoding.UTF8.GetBytes("Name,Email,Role\nAlice,alice@voyagehub.test,Employee\n");
        var formFile = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "employees.csv");
        var batchOk = await controller.BatchUpload(formFile, CancellationToken.None);
        Assert.IsType<OkObjectResult>(batchOk.Result);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());

        controller.Response.Headers.Clear();
        var resendNotFound = await controller.ResendCredentials(Guid.NewGuid(), CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(resendNotFound.Result);

        var resendOk = await controller.ResendCredentials(empId, CancellationToken.None);
        Assert.IsType<OkObjectResult>(resendOk.Result);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());

        var template = Assert.IsType<FileContentResult>(controller.DownloadCsvTemplate());
        Assert.Equal("text/csv", template.ContentType);
        Assert.Equal("employees_template.csv", template.FileDownloadName);
    }

    [Fact]
    public async Task SupportController_EnforcesEmployeeOwnershipAndHandlesNotFound()
    {
        var callerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();

        var supportMock = new Mock<ISupportService>();
        supportMock.Setup(s => s.GetTicketsAsync(null, callerId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SupportTicketDto> { new() { Id = ticketId, UserId = callerId } });
        supportMock.Setup(s => s.GetTicketByIdAsync(ticketId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SupportTicketDto { Id = ticketId, UserId = callerId });
        supportMock.Setup(s => s.GetTicketByIdAsync(It.Is<Guid>(g => g != ticketId), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SupportTicketDto?)null);

        var currentUserMock = new Mock<ICurrentUserService>();
        currentUserMock.Setup(c => c.UserId).Returns(callerId);

        var controller = new SupportController(supportMock.Object, currentUserMock.Object, Mock.Of<ILogger<SupportController>>())
        {
            ControllerContext = BuildControllerContext("Employee", callerId)
        };

        var forbidTickets = await controller.GetTickets(null, otherId, null, CancellationToken.None);
        Assert.IsType<ForbidResult>(forbidTickets.Result);

        var okTickets = await controller.GetTickets(null, callerId, null, CancellationToken.None);
        Assert.IsType<OkObjectResult>(okTickets.Result);

        var notFoundTicket = await controller.GetTicketById(Guid.NewGuid(), CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(notFoundTicket.Result);

        var okTicket = await controller.GetTicketById(ticketId, CancellationToken.None);
        Assert.IsType<OkObjectResult>(okTicket.Result);

        currentUserMock.Setup(c => c.UserId).Returns(otherId);
        var forbidTicket = await controller.GetTicketById(ticketId, CancellationToken.None);
        Assert.IsType<ForbidResult>(forbidTicket.Result);
    }
}
