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
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using VoyageHub.Api.Controllers;
using VoyageHub.Business.Dtos;
using VoyageHub.Business.Services;
using VoyageHub.Data;
using VoyageHub.Data.Entities;
using VoyageHub.Data.Repositories;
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

    [Fact]
    public async Task AuthService_ForgotVerifyAndResetPassword_CoverAllBranches()
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Name = "Rohan Sharma",
            Email = "rohan@voyagehub.test",
            Role = "Employee",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPass!123", 11)
        };

        var userRepo = new Mock<IUserRepository>();
        userRepo.Setup(r => r.GetByEmailAsync("missing@voyagehub.test", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        userRepo.Setup(r => r.GetByEmailAsync("rohan@voyagehub.test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        var emailSenderMock = new Mock<IEmailSender>();
        emailSenderMock
            .Setup(e => e.SendAsync("rohan@voyagehub.test", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSendResult(EmailDeliveryStatus.Sent, "msg-1"));

        var loggerMock = new Mock<ILogger<AuthService>>();
        loggerMock.Setup(l => l.IsEnabled(LogLevel.Information)).Returns(true);

        var authService = new AuthService(
            userRepo.Object,
            Mock.Of<IAuditService>(),
            loggerMock.Object,
            Mock.Of<IJwtTokenService>(),
            Mock.Of<ICurrentUserService>(),
            emailSenderMock.Object);

        var (emptyCode, _) = await authService.ForgotPasswordAsync(new ForgotPasswordDto { Email = "" }, true);
        Assert.Equal(400, emptyCode);

        var (unknownCode, unknownResp) = await authService.ForgotPasswordAsync(new ForgotPasswordDto { Email = "missing@voyagehub.test" }, true);
        Assert.Equal(200, unknownCode);
        Assert.Null(unknownResp.ResetToken);

        var (prodCode, prodResp) = await authService.ForgotPasswordAsync(new ForgotPasswordDto { Email = "rohan@voyagehub.test" }, false, "https://app.voyagehub.test/");
        Assert.Equal(200, prodCode);
        Assert.Null(prodResp.ResetToken);
        Assert.Null(prodResp.ResetLink);
        emailSenderMock.Verify(
            e => e.SendAsync("rohan@voyagehub.test", It.IsAny<string>(), It.Is<string>(b => b.Contains("https://app.voyagehub.test/reset-password")), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);

        // Email sender failure in production must not break ForgotPasswordAsync
        emailSenderMock
            .Setup(e => e.SendAsync("rohan@voyagehub.test", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP down"));
        var (prodFailCode, prodFailResp) = await authService.ForgotPasswordAsync(new ForgotPasswordDto { Email = "rohan@voyagehub.test" }, false, "https://app.voyagehub.test/");
        Assert.Equal(200, prodFailCode);
        Assert.Null(prodFailResp.ResetToken);

        var (devCode, devResp) = await authService.ForgotPasswordAsync(new ForgotPasswordDto { Email = "rohan@voyagehub.test" }, true, "https://app.voyagehub.test/");
        Assert.Equal(200, devCode);
        Assert.False(string.IsNullOrWhiteSpace(devResp.ResetToken));
        emailSenderMock.Verify(
            e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));

        var (verifyEmptyCode, _) = await authService.VerifyResetTokenAsync(new VerifyResetTokenDto { Email = "", Token = "" });
        Assert.Equal(400, verifyEmptyCode);

        var (verifyBadCode, _) = await authService.VerifyResetTokenAsync(new VerifyResetTokenDto { Email = "rohan@voyagehub.test", Token = "wrong-token" });
        Assert.Equal(400, verifyBadCode);

        var (verifyOkCode, _) = await authService.VerifyResetTokenAsync(new VerifyResetTokenDto { Email = "rohan@voyagehub.test", Token = devResp.ResetToken! });
        Assert.Equal(200, verifyOkCode);

        var (resetEmptyCode, _) = await authService.ResetPasswordAsync(new ResetPasswordDto { Email = "", Token = "", NewPassword = "NewPassword!9" });
        Assert.Equal(400, resetEmptyCode);

        var (resetShortCode, _) = await authService.ResetPasswordAsync(new ResetPasswordDto { Email = "rohan@voyagehub.test", Token = devResp.ResetToken!, NewPassword = "123" });
        Assert.Equal(400, resetShortCode);

        var (resetBadTokCode, _) = await authService.ResetPasswordAsync(new ResetPasswordDto { Email = "rohan@voyagehub.test", Token = "wrong-token", NewPassword = "NewPassword!9" });
        Assert.Equal(400, resetBadTokCode);

        var (resetOkCode, resetOkResp) = await authService.ResetPasswordAsync(new ResetPasswordDto { Email = "rohan@voyagehub.test", Token = devResp.ResetToken!, NewPassword = "NewPassword!9" });
        Assert.Equal(200, resetOkCode);
        Assert.True(resetOkResp.Success);
        Assert.Null(user.PasswordResetToken);
    }

    [Fact]
    public async Task EmployeeService_BatchUploadValidation_Update_AndShowTempFlag()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        using var context = new AppDbContext(options);
        context.Database.EnsureCreated();

        var dept = new Department { Id = Guid.NewGuid(), Name = "Engineering" };
        var mgr = new User
        {
            Id = Guid.NewGuid(),
            Name = "Priya Manager",
            Email = "priya.mgr@voyagehub.test",
            Role = "Manager",
            DepartmentId = dept.Id,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Secret!123", 11)
        };
        context.Departments.Add(dept);
        context.Users.Add(mgr);
        await context.SaveChangesAsync();

        var cfg = BuildConfig(new Dictionary<string, string?>
        {
            ["Auth:TempPasswordHours"] = "72",
            ["FrontendUrl"] = "https://app.voyagehub.test",
            ["Features:ShowTempPasswordToAdmin"] = "true"
        });
        var emailMock = new Mock<IEmailSender>();
        emailMock.Setup(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSendResult(EmailDeliveryStatus.Sent));

        var svc = new EmployeeService(
            context,
            new UserRepository(context),
            Mock.Of<IAuditService>(),
            Mock.Of<ICurrentUserService>(),
            new TempPasswordGenerator(cfg),
            emailMock.Object,
            cfg);

        var csv = new StringBuilder()
            .AppendLine("Name,Email,Role,Department,Manager")
            .AppendLine(",noname@voyagehub.test,Employee,Engineering,")
            .AppendLine("Bad Email,not-an-email,Employee,Engineering,")
            .AppendLine("Existing,priya.mgr@voyagehub.test,Employee,Engineering,")
            .AppendLine("Bad Role,badrole@voyagehub.test,SuperUser,Engineering,")
            .AppendLine($"Long Dept,longdept@voyagehub.test,Employee,{new string('D', 155)},")
            .AppendLine("Dup1,dup@voyagehub.test,Employee,Product,priya.mgr@voyagehub.test")
            .AppendLine("Dup2,dup@voyagehub.test,Employee,Product,")
            .ToString();

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var batch = await svc.BatchUploadCsvAsync(stream);
        Assert.Equal(1, batch.SuccessCount);
        Assert.Equal(6, batch.FailureCount);
        Assert.Single(batch.CreatedEmployees);
        Assert.False(string.IsNullOrEmpty(batch.CreatedEmployees[0].TemporaryPassword));

        var createdId = batch.CreatedEmployees[0].Id;
        var (resendOk, _, resentDto) = await svc.ResendCredentialsAsync(createdId);
        Assert.True(resendOk);
        Assert.False(string.IsNullOrEmpty(resentDto?.TemporaryPassword));

        var (updNotFound, _, _) = await svc.UpdateEmployeeAsync(Guid.NewGuid(), new UpdateEmployeeDto { Name = "X", Email = "x@voyagehub.test" });
        Assert.False(updNotFound);

        var (updDup, _, _) = await svc.UpdateEmployeeAsync(createdId, new UpdateEmployeeDto { Name = "Dup1", Email = "priya.mgr@voyagehub.test" });
        Assert.False(updDup);

        var (updOk, _, updDto) = await svc.UpdateEmployeeAsync(createdId, new UpdateEmployeeDto
        {
            Name = "Dup1 Updated",
            Email = "dup1.updated@voyagehub.test",
            Role = "Manager",
            DepartmentId = dept.Id,
            ManagerId = mgr.Id,
            Password = "NewPassword!9"
        });
        Assert.True(updOk);
        Assert.Equal("Dup1 Updated", updDto?.Name);
    }

    [Fact]
    public async Task AnalyticsService_AuditService_AndControllers_CoverMethods()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        using var context = new AppDbContext(options);
        context.Database.EnsureCreated();

        var dept = new Department { Id = Guid.NewGuid(), Name = "Engineering" };
        var user = new User
        {
            Id = Guid.NewGuid(),
            Name = "Rohan",
            Email = "rohan@voyagehub.test",
            Role = "Employee",
            DepartmentId = dept.Id,
            PasswordHash = "hash"
        };
        var req = new TravelRequest
        {
            Id = Guid.NewGuid(),
            RequestCode = "REQ-9001",
            EmployeeId = user.Id,
            Destination = "BOM",
            Purpose = "Client",
            StartDate = DateTime.UtcNow.AddDays(-5),
            EndDate = DateTime.UtcNow.AddDays(-2),
            EstimatedBudget = 15000m,
            Status = "Approved",
            CreatedAt = DateTime.UtcNow.AddDays(-6)
        };
        var exp = new Expense
        {
            Id = Guid.NewGuid(),
            RequestId = req.Id,
            Category = "Airfare",
            Amount = 8000m,
            Status = "Approved",
            SubmittedAt = DateTime.UtcNow.AddDays(-1)
        };
        context.Departments.Add(dept);
        context.Users.Add(user);
        context.TravelRequests.Add(req);
        context.Expenses.Add(exp);
        await context.SaveChangesAsync();

        var analyticsSvc = new AnalyticsService(context);
        var overview = await analyticsSvc.GetOverviewAsync();
        Assert.NotEmpty(overview.DepartmentSpend);
        var empReport = await analyticsSvc.GetEmployeeSpendReportAsync();
        Assert.NotEmpty(empReport);
        var costReport = await analyticsSvc.GetCostSummaryReportAsync();
        Assert.NotNull(costReport);

        var auditRepoMock = new Mock<IAuditLogRepository>();
        auditRepoMock.Setup(r => r.GetLogsAsync(null, null, 50, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AuditLog> { new() { Id = Guid.NewGuid(), EntityType = "EMPLOYEE", Action = "Create", ActorName = "Admin", ChangeDetail = "Added", Severity = "LOW" } });
        var auditSvc = new AuditService(auditRepoMock.Object);
        var logs = await auditSvc.GetLogsAsync(null, null);
        Assert.Single(logs);
        await auditSvc.LogAsync("EMPLOYEE", user.Id, "Test", user.Id, "Admin", "Detail");

        var analyticsCtrl = new AnalyticsController(analyticsSvc);
        Assert.IsType<OkObjectResult>((await analyticsCtrl.GetOverview(CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await analyticsCtrl.GetEmployeeReports(CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await analyticsCtrl.GetCostReports(CancellationToken.None)).Result);

        var auditCtrl = new AuditLogsController(auditSvc);
        Assert.IsType<OkObjectResult>((await auditCtrl.GetLogs(null, null)).Result);

        var approvalSvcMock = new Mock<IApprovalService>();
        approvalSvcMock.Setup(a => a.GetQueueAsync(null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApprovalQueueSummaryDto());
        approvalSvcMock.Setup(a => a.TakeActionAsync(It.IsAny<Guid>(), It.IsAny<ApprovalActionDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((false, "Not found"));
        var approvalsCtrl = new ApprovalsController(approvalSvcMock.Object);
        Assert.IsType<OkObjectResult>((await approvalsCtrl.GetQueue(null, null, CancellationToken.None)).Result);
        Assert.IsType<NotFoundObjectResult>(await approvalsCtrl.TakeAction(Guid.NewGuid(), new ApprovalActionDto(), CancellationToken.None));

        var policySvcMock = new Mock<IPolicyService>();
        policySvcMock.Setup(p => p.GetPoliciesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<PolicyConfigDto>());
        policySvcMock.Setup(p => p.GetMyPolicyAsync(It.IsAny<CancellationToken>())).ReturnsAsync((PolicyConfigDto?)null);
        policySvcMock.Setup(p => p.GetAvailableDepartmentsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<string> { "Engineering" });
        policySvcMock.Setup(p => p.UpdatePolicyAsync(It.IsAny<Guid>(), It.IsAny<UpdatePolicyDto>(), It.IsAny<CancellationToken>())).ReturnsAsync((false, "Missing"));
        policySvcMock.Setup(p => p.CreatePolicyAsync(It.IsAny<CreatePolicyDto>(), It.IsAny<CancellationToken>())).ReturnsAsync((false, "Invalid", null));
        policySvcMock.Setup(p => p.DeletePolicyAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((false, "Missing"));
        var policiesCtrl = new PoliciesController(policySvcMock.Object);
        Assert.IsType<OkObjectResult>((await policiesCtrl.GetPolicies(CancellationToken.None)).Result);
        Assert.IsType<NotFoundObjectResult>((await policiesCtrl.GetMyPolicy(CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await policiesCtrl.GetAvailableDepartments(CancellationToken.None)).Result);
        Assert.IsType<NotFoundObjectResult>(await policiesCtrl.UpdatePolicy(Guid.NewGuid(), new UpdatePolicyDto(), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>((await policiesCtrl.CreatePolicy(new CreatePolicyDto(), CancellationToken.None)).Result);
        Assert.IsType<NotFoundObjectResult>(await policiesCtrl.DeletePolicy(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task AuthService_LoginPersonasUpdateProfileAndChangePassword_CoverEdgeBranches()
    {
        var userId = Guid.NewGuid();
        var user = new User
        {
            Id = userId,
            Name = "Admin User",
            Email = "admin@voyagehub.test",
            Role = "Admin",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Strong!123", 11)
        };

        var userRepo = new Mock<IUserRepository>();
        userRepo.Setup(r => r.GetByEmailWithDetailsAsync("unknown@voyagehub.test", It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);
        userRepo.Setup(r => r.GetAllPersonasAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<User> { user });
        userRepo.Setup(r => r.GetByIdWithDetailsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        userRepo.Setup(r => r.GetByIdWithDetailsAsync(It.Is<Guid>(g => g != userId), It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);
        userRepo.Setup(r => r.GetByIdAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.UserRole).Returns("Employee");
        currentUser.Setup(c => c.UserId).Returns(userId);

        var authSvc = new AuthService(
            userRepo.Object,
            Mock.Of<IAuditService>(),
            Mock.Of<ILogger<AuthService>>(),
            Mock.Of<IJwtTokenService>(),
            currentUser.Object);

        var (loginMissing, _) = await authSvc.LoginAsync(new LoginDto { Email = "unknown@voyagehub.test", Password = "x" });
        Assert.Equal(404, loginMissing);

        var personas = await authSvc.GetPersonasAsync();
        Assert.Single(personas);

        var (updForbidden, _) = await authSvc.UpdateProfileAsync(new UpdateProfileDto { UserId = userId, Fullname = "New Name" });
        Assert.Equal(403, updForbidden);

        currentUser.Setup(c => c.UserRole).Returns("Admin");
        var (updNotFound, _) = await authSvc.UpdateProfileAsync(new UpdateProfileDto { UserId = Guid.NewGuid(), Fullname = "New Name" });
        Assert.Equal(404, updNotFound);

        var (updOk, updResp) = await authSvc.UpdateProfileAsync(new UpdateProfileDto { UserId = userId, Fullname = "Admin Renamed" });
        Assert.Equal(200, updOk);
        Assert.Equal("Admin Renamed", updResp.User?.Fullname);

        var (chgShort, _) = await authSvc.ChangePasswordAsync(new ChangePasswordDto { CurrentPassword = "x", NewPassword = "12" });
        Assert.Equal(400, chgShort);

        var (chgWrong, _) = await authSvc.ChangePasswordAsync(new ChangePasswordDto { CurrentPassword = "wrong", NewPassword = "ValidNewPassword!1" });
        Assert.Equal(400, chgWrong);
    }

    [Fact]
    public async Task EmployeeService_DeleteAndBatchEdgeCases_CoverRemainingLines()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        using var context = new AppDbContext(options);
        context.Database.EnsureCreated();

        var mgr = new User { Id = Guid.NewGuid(), Name = "Mgr", Email = "mgr@voyagehub.test", Role = "Manager", PasswordHash = "h" };
        var sub = new User { Id = Guid.NewGuid(), Name = "Sub", Email = "sub@voyagehub.test", Role = "Employee", ManagerId = mgr.Id, PasswordHash = "h" };
        var ticket = new SupportTicket { Id = Guid.NewGuid(), TicketCode = "TKT-1", UserId = mgr.Id, Category = "Other", Priority = "Low", Subject = "S", Description = "D", Status = "Open" };
        context.Users.AddRange(mgr, sub);
        context.SupportTickets.Add(ticket);
        await context.SaveChangesAsync();

        var cfg = BuildConfig(new Dictionary<string, string?> { ["Email:MaxBatchSize"] = "1" });
        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.UserId).Returns(mgr.Id);

        var svc = new EmployeeService(
            context,
            new UserRepository(context),
            Mock.Of<IAuditService>(),
            currentUser.Object,
            new TempPasswordGenerator(cfg),
            new NoneEmailSender(),
            cfg);

        var (selfDel, _) = await svc.DeleteEmployeeAsync(mgr.Id);
        Assert.False(selfDel);

        currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());
        var (delNotFound, _) = await svc.DeleteEmployeeAsync(Guid.NewGuid());
        Assert.False(delNotFound);

        var (delOk, _) = await svc.DeleteEmployeeAsync(mgr.Id);
        Assert.True(delOk);
        Assert.Null((await context.Users.FindAsync(sub.Id))!.ManagerId);

        using var emptyStream = new MemoryStream(Encoding.UTF8.GetBytes(""));
        var emptyBatch = await svc.BatchUploadCsvAsync(emptyStream);
        Assert.NotEmpty(emptyBatch.Errors);

        using var badHeaderStream = new MemoryStream(Encoding.UTF8.GetBytes("Foo,Bar\n1,2\n"));
        var badHeaderBatch = await svc.BatchUploadCsvAsync(badHeaderStream);
        Assert.NotEmpty(badHeaderBatch.Errors);

        using var tooManyStream = new MemoryStream(Encoding.UTF8.GetBytes("Name,Email\nA,a@v.test\nB,b@v.test\n"));
        var tooManyBatch = await svc.BatchUploadCsvAsync(tooManyStream);
        Assert.NotEmpty(tooManyBatch.Errors);
    }

    [Fact]
    public async Task ExpenseService_ReimbursementReportsResubmitAndCsvExport_CoverUncoveredLines()
    {
        var userId = Guid.NewGuid();
        var reqId = Guid.NewGuid();
        var expId = Guid.NewGuid();
        var req = new TravelRequest
        {
            Id = reqId,
            RequestCode = "REQ-500",
            EmployeeId = userId,
            Employee = new User { Id = userId, Name = "Rohan, Jr.", Department = new Department { Name = "Engineering" } },
            Destination = "Mumbai",
            Status = "Approved",
            ItinerarySegments = new List<ItinerarySegment>
            {
                new() { Mode = "Flight", Origin = "DEL", Destination = "BOM", Carrier = "IndiGo", Cost = 5000m, DepartureTime = DateTime.UtcNow }
            },
            Stays = new List<Stay>
            {
                new() { HotelName = "Taj", Nights = 2, Cost = 8000m, CheckIn = DateTime.UtcNow }
            },
            Expenses = new List<Expense>
            {
                new() { Id = expId, RequestId = reqId, Category = "Meals", Amount = 1200m, Status = "Pending", SubmittedAt = DateTime.UtcNow },
                new() { Id = Guid.NewGuid(), RequestId = reqId, Category = "Transport", Amount = 600m, Status = "Reimbursed", SubmittedAt = DateTime.UtcNow.AddHours(-1) }
            }
        };

        var rejectedExp = new Expense
        {
            Id = Guid.NewGuid(),
            RequestId = reqId,
            Category = "Meals",
            Amount = 500m,
            Status = "Rejected",
            Request = req
        };

        var repoMock = new Mock<IExpenseRepository>();
        repoMock.Setup(r => r.GetUserTripsForReimbursementAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TravelRequest> { req });
        repoMock.Setup(r => r.GetByIdWithRequestAsync(rejectedExp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rejectedExp);
        repoMock.Setup(r => r.GetByIdWithRequestAsync(It.Is<Guid>(g => g != rejectedExp.Id), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expense?)null);
        repoMock.Setup(r => r.GetExpensesByFilterAsync("Reimbursed", null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Expense> { rejectedExp });
        repoMock.Setup(r => r.GetPendingExpensesByIdsAsync(It.IsAny<List<Guid>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Expense> { rejectedExp });
        repoMock.Setup(r => r.GetByProofFileNameAsync("receipt.pdf", It.IsAny<CancellationToken>()))
            .ReturnsAsync(rejectedExp);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.UserId).Returns(userId);
        currentUser.Setup(c => c.UserRole).Returns("Employee");

        var svc = new ExpenseService(repoMock.Object, Mock.Of<IAuditService>(), currentUser.Object);

        var reports = await svc.GetMyReimbursementReportsAsync();
        Assert.Single(reports);
        Assert.Equal(1200m, reports[0].PendingAmount);

        var (missingOk, _, _) = await svc.ResubmitExpenseAsync(Guid.NewGuid(), new SubmitExpenseDto());
        Assert.False(missingOk);

        var (resubOk, _, resubExp) = await svc.ResubmitExpenseAsync(rejectedExp.Id, new SubmitExpenseDto
        {
            RequestId = reqId,
            Category = "Lodging",
            Amount = 100m,
            Currency = "USD",
            ExchangeRate = 85m,
            ProofPath = "/api/expenses/proof/new.pdf"
        });
        Assert.True(resubOk);
        Assert.Equal("Pending", resubExp?.Status);

        var csv = await svc.ExportPayoutCsvAsync(null);
        Assert.Contains("REQ-500", csv);
        Assert.Contains("\"Rohan, Jr.\"", csv);

        var (batchOk, _) = await svc.BatchPayoutAsync(new BatchPayoutDto { ExpenseIds = new List<Guid> { rejectedExp.Id } });
        Assert.True(batchOk);
        Assert.Equal("Reimbursed", rejectedExp.Status);

        var (attachMissing, _, _) = await svc.AttachProofAsync(Guid.NewGuid(), "a.pdf");
        Assert.False(attachMissing);

        var (attachOk, _, proofPath) = await svc.AttachProofAsync(rejectedExp.Id, "receipt.pdf");
        Assert.True(attachOk);
        Assert.Equal("receipt.pdf", proofPath);

        var foundProof = await svc.GetExpenseByProofFileNameAsync("receipt.pdf");
        Assert.NotNull(foundProof);
    }

    [Fact]
    public async Task TravelRequestService_GetStatsGetRequestsAndGetDetail_CoverRoleBranches()
    {
        var empId = Guid.NewGuid();
        var mgrId = Guid.NewGuid();
        var reqId = Guid.NewGuid();
        var req = new TravelRequest
        {
            Id = reqId,
            RequestCode = "REQ-777",
            EmployeeId = empId,
            Employee = new User { Id = empId, Name = "Emp", ManagerId = mgrId, Department = new Department { Name = "Eng" } },
            Destination = "BLR",
            Status = "Pending"
        };

        var repoMock = new Mock<ITravelRequestRepository>();
        repoMock.Setup(r => r.GetRequestsAsync(null, null, It.IsAny<Guid?>(), null, It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TravelRequest> { req });
        repoMock.Setup(r => r.GetStatsAsync(It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((1, 2, 3, 4000m));
        repoMock.Setup(r => r.GetDetailAsync(reqId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(req);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.UserId).Returns(mgrId);
        currentUser.Setup(c => c.UserRole).Returns("Manager");

        var svc = new TravelRequestService(repoMock.Object, Mock.Of<IAuditService>(), currentUser.Object);

        var mgrReqs = await svc.GetRequestsAsync(null, null, null, null);
        Assert.Single(mgrReqs);

        var mgrStats = await svc.GetStatsAsync(null);
        Assert.Equal(2, mgrStats.PendingCount);

        currentUser.Setup(c => c.UserRole).Returns("Employee");
        currentUser.Setup(c => c.UserId).Returns(empId);
        var empStats = await svc.GetStatsAsync(null);
        Assert.Equal(4000m, empStats.TotalReimbursement);

        // Employee accessing another employee's detail returns null
        currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());
        Assert.Null(await svc.GetDetailAsync(reqId));

        // Manager accessing non-subordinate detail returns null
        currentUser.Setup(c => c.UserRole).Returns("Manager");
        Assert.Null(await svc.GetDetailAsync(reqId));

        // Manager accessing subordinate detail succeeds
        currentUser.Setup(c => c.UserId).Returns(mgrId);
        Assert.NotNull(await svc.GetDetailAsync(reqId));

        // CreateRequestAsync with validation + segments/stays/selfPaid
        var (badDest, _, _) = await svc.CreateRequestAsync(new CreateTravelRequestDto { Destination = "", Purpose = "P" }, null);
        Assert.False(badDest);

        var (badPurp, _, _) = await svc.CreateRequestAsync(new CreateTravelRequestDto { Destination = "DEL", Purpose = "" }, null);
        Assert.False(badPurp);

        var empWithPolicy = new User
        {
            Id = empId,
            Name = "Emp",
            Role = "Employee",
            Department = new Department { Name = "Engineering" }
        };
        repoMock.Setup(r => r.GetEmployeeWithDepartmentAndManagerAsync(empId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(empWithPolicy);
        repoMock.Setup(r => r.GetCountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(5);

        currentUser.Setup(c => c.UserRole).Returns("Employee");
        currentUser.Setup(c => c.UserId).Returns(empId);
        var (createOk, _, created) = await svc.CreateRequestAsync(new CreateTravelRequestDto
        {
            Destination = "BOM",
            Purpose = "Client",
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddDays(2),
            EstimatedBudget = 20000m,
            SaveAsDraft = false,
            SelfPaidItinerary = true,
            Segments = new List<CreateSegmentDto> { new() { Mode = "Flight", Origin = "DEL", Destination = "BOM", Cost = 5000m, DepartureTime = DateTime.UtcNow, ArrivalTime = DateTime.UtcNow.AddHours(2) } },
            Stays = new List<CreateStayDto> { new() { HotelName = "Taj", Nights = 2, Cost = 8000m, CheckIn = DateTime.UtcNow, CheckOut = DateTime.UtcNow.AddDays(2) } }
        }, null);
        Assert.True(createOk);
        Assert.NotNull(created);
    }
}
