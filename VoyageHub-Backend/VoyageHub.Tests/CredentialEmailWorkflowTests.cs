using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Azure.Communication.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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

public class CredentialEmailWorkflowTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly AppDbContext _context;
    private readonly IConfiguration _defaultConfig;
    private readonly ITempPasswordGenerator _generator;

    public CredentialEmailWorkflowTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        _context = new AppDbContext(options);
        _context.Database.EnsureCreated();

        _defaultConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:TempPasswordHours"] = "72",
                ["FrontendUrl"] = "https://app.voyagehub.test",
                ["Features:ShowTempPasswordToAdmin"] = "false",
                ["Jwt:Key"] = "TestSigningKeyWithAtLeastThirtyTwoCharacters123!",
                ["Jwt:Issuer"] = "VoyageHub.Api",
                ["Jwt:Audience"] = "VoyageHub.Client",
                ["Email:From"] = "no-reply@voyagehub.test",
                ["Email:AcsConnectionString"] = "endpoint=https://example.communication.azure.com/;accesskey=dGVzdA=="
            })
            .Build();

        _generator = new TempPasswordGenerator(_defaultConfig);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void TempPasswordGenerator_MeetsLengthClassesNoLookAlikesAndUniqueness()
    {
        var lookAlikes = new[] { '0', 'O', 'o', '1', 'l', 'I', '|' };
        var generated = new HashSet<string>();

        for (int i = 0; i < 20; i++)
        {
            var pwd = _generator.Generate();
            Assert.Equal(14, pwd.Length);
            Assert.Contains(pwd, char.IsUpper);
            Assert.Contains(pwd, char.IsLower);
            Assert.Contains(pwd, char.IsDigit);
            Assert.Contains(pwd, c => !char.IsLetterOrDigit(c));
            Assert.DoesNotContain(pwd, c => lookAlikes.Contains(c));
            Assert.True(generated.Add(pwd));
        }
    }

    [Fact]
    public async Task CreateEmployee_HashesPasswordSetsExpirySendsEmailAndNeverLogsOrAuditsSecret()
    {
        string? capturedHtml = null;
        string? capturedText = null;
        string? capturedSubject = null;
        var emailMock = new Mock<IEmailSender>();
        emailMock
            .Setup(e => e.SendAsync("alice@voyagehub.test", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, string, CancellationToken>((_, subj, html, text, _) =>
            {
                capturedSubject = subj;
                capturedHtml = html;
                capturedText = text;
            })
            .ReturnsAsync(new EmailSendResult(EmailDeliveryStatus.Sent));

        var auditDetails = new List<string>();
        var auditMock = new Mock<IAuditService>();
        auditMock
            .Setup(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid?, string, Guid?, string, string, string, CancellationToken>((_, _, _, _, _, detail, _, _) => auditDetails.Add(detail))
            .Returns(Task.CompletedTask);

        var currentUserMock = new Mock<ICurrentUserService>();
        currentUserMock.Setup(u => u.UserId).Returns(Guid.NewGuid());
        currentUserMock.Setup(u => u.UserName).Returns("Admin");

        var svc = new EmployeeService(_context, new UserRepository(_context), auditMock.Object, currentUserMock.Object, _generator, emailMock.Object, _defaultConfig);
        var (success, _, created) = await svc.CreateEmployeeAsync(new CreateEmployeeDto
        {
            Name = "Alice <Admin>",
            Email = "alice@voyagehub.test",
            Role = "Employee",
            DepartmentName = "Engineering"
        });

        Assert.True(success);
        Assert.NotNull(created);
        Assert.Null(created!.TemporaryPassword);
        Assert.True(created.MustChangePassword);
        Assert.Equal("Sent", created.CredentialsEmailStatus);
        Assert.NotNull(created.TempPasswordExpiresAt);

        var dbUser = await _context.Users.SingleAsync(u => u.Id == created.Id);
        Assert.StartsWith("$2", dbUser.PasswordHash);
        Assert.NotNull(capturedHtml);
        Assert.NotNull(capturedText);
        Assert.Contains("Alice &lt;Admin&gt;", capturedHtml);

        var pwdLine = capturedText!.Split('\n').First(l => l.Contains("Temporary Password:", StringComparison.Ordinal));
        var tempPwd = pwdLine.Split("Temporary Password:")[1].Trim();
        Assert.DoesNotContain(tempPwd, capturedSubject!);
        Assert.True(BCrypt.Net.BCrypt.Verify(tempPwd, dbUser.PasswordHash));
        Assert.All(auditDetails, d => Assert.DoesNotContain(tempPwd, d));
    }

    [Fact]
    public async Task CreateEmployee_EmailFails_KeepsUserAndSetsFailedStatus()
    {
        var emailMock = new Mock<IEmailSender>();
        emailMock
            .Setup(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP down"));

        var svc = new EmployeeService(_context, new UserRepository(_context), Mock.Of<IAuditService>(), Mock.Of<ICurrentUserService>(), _generator, emailMock.Object, _defaultConfig);
        var (success, _, created) = await svc.CreateEmployeeAsync(new CreateEmployeeDto
        {
            Name = "Bob",
            Email = "bob@voyagehub.test",
            Role = "Employee"
        });

        Assert.True(success);
        Assert.NotNull(created);
        Assert.Equal("Failed", created!.CredentialsEmailStatus);
        Assert.Null(created.CredentialsEmailSentAt);
        Assert.Equal(1, await _context.Users.CountAsync(u => u.Email == "bob@voyagehub.test"));
    }

    [Fact]
    public async Task CsvBatch_PartialFailure_CreatesValidRowsAndReportsPerRowStatus()
    {
        var emailMock = new Mock<IEmailSender>();
        int call = 0;
        emailMock
            .Setup(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (++call == 2) ? new EmailSendResult(EmailDeliveryStatus.Failed, "Relay error") : new EmailSendResult(EmailDeliveryStatus.Sent));

        var svc = new EmployeeService(_context, new UserRepository(_context), Mock.Of<IAuditService>(), Mock.Of<ICurrentUserService>(), _generator, emailMock.Object, _defaultConfig);
        var csv = string.Join('\n',
            "Name,Email,Role,Department",
            "User One,u1@voyagehub.test,Employee,Sales",
            "User Two,u2@voyagehub.test,Manager,Sales",
            "User Dup,u1@voyagehub.test,Employee,Sales",
            "User Bad,not-an-email,Employee,Sales",
            "User Three,u3@voyagehub.test,Finance,Finance");

        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var res = await svc.BatchUploadCsvAsync(ms);

        Assert.Equal(5, res.TotalProcessed);
        Assert.Equal(3, res.SuccessCount);
        Assert.Equal(2, res.FailureCount);
        Assert.Contains(res.Rows, r => r.Email == "u1@voyagehub.test" && r.Status == "CreatedAndEmailed");
        Assert.Contains(res.Rows, r => r.Email == "u2@voyagehub.test" && r.Status == "CreatedEmailFailed");
        Assert.Contains(res.Rows, r => r.Status == "Skipped");
        Assert.Contains(res.Rows, r => r.Status == "Invalid");
        Assert.Equal(3, await _context.Users.CountAsync());
    }

    [Fact]
    public async Task ResendCredentials_InvalidatesOldTempPassword()
    {
        var sentPwds = new List<string>();
        var emailMock = new Mock<IEmailSender>();
        emailMock
            .Setup(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, string, CancellationToken>((_, _, _, text, _) =>
            {
                var line = text.Split('\n').First(l => l.Contains("Temporary Password:", StringComparison.Ordinal));
                sentPwds.Add(line.Split("Temporary Password:")[1].Trim());
            })
            .ReturnsAsync(new EmailSendResult(EmailDeliveryStatus.Sent));

        var svc = new EmployeeService(_context, new UserRepository(_context), Mock.Of<IAuditService>(), Mock.Of<ICurrentUserService>(), _generator, emailMock.Object, _defaultConfig);
        var (_, _, created) = await svc.CreateEmployeeAsync(new CreateEmployeeDto { Name = "Carol", Email = "carol@voyagehub.test", Role = "Employee" });
        var (ok, _, resent) = await svc.ResendCredentialsAsync(created!.Id);

        Assert.True(ok);
        Assert.NotNull(resent);
        Assert.Equal(2, sentPwds.Count);
        Assert.NotEqual(sentPwds[0], sentPwds[1]);

        var dbUser = await _context.Users.SingleAsync(u => u.Id == created.Id);
        Assert.False(BCrypt.Net.BCrypt.Verify(sentPwds[0], dbUser.PasswordHash));
        Assert.True(BCrypt.Net.BCrypt.Verify(sentPwds[1], dbUser.PasswordHash));
    }

    [Fact]
    public async Task AuthFlow_ExpiredTempPwdBlocked_ValidForcesChangeThenUnlocks()
    {
        var tempPwd = _generator.Generate();
        var user = new User
        {
            Id = Guid.NewGuid(),
            Name = "Dave",
            Email = "dave@voyagehub.test",
            PasswordHash = _generator.HashPassword(tempPwd),
            Role = "Employee",
            MustChangePassword = true,
            TempPasswordExpiresAt = DateTime.UtcNow.AddMinutes(-5)
        };
        await _context.Users.AddAsync(user);
        await _context.SaveChangesAsync();

        var currentUserMock = new Mock<ICurrentUserService>();
        currentUserMock.Setup(u => u.UserId).Returns(user.Id);
        currentUserMock.Setup(u => u.UserName).Returns(user.Name);

        var jwtService = new JwtTokenService(_defaultConfig);
        var authService = new AuthService(new UserRepository(_context), Mock.Of<IAuditService>(), Mock.Of<ILogger<AuthService>>(), jwtService, currentUserMock.Object);

        // Expired temp password refused
        var (expiredCode, expiredResp) = await authService.LoginAsync(new LoginDto { Email = user.Email, Password = tempPwd });
        Assert.Equal(401, expiredCode);
        Assert.Contains("resend", expiredResp.Message, StringComparison.OrdinalIgnoreCase);

        // Extend expiry -> login succeeds with must_change_password claim
        user.TempPasswordExpiresAt = DateTime.UtcNow.AddHours(24);
        await _context.SaveChangesAsync();
        var (loginCode, loginResp) = await authService.LoginAsync(new LoginDto { Email = user.Email, Password = tempPwd });
        Assert.Equal(200, loginCode);
        Assert.True(loginResp.User!.MustChangePassword);
        var jwt1 = new JwtSecurityTokenHandler().ReadJwtToken(loginResp.Token!);
        Assert.Contains(jwt1.Claims, c => c.Type == "must_change_password" && c.Value == "true");

        // Reusing temp password is rejected
        var (reuseCode, _) = await authService.ChangePasswordAsync(new ChangePasswordDto { UserId = user.Id, CurrentPassword = tempPwd, NewPassword = tempPwd });
        Assert.Equal(400, reuseCode);

        // Changing to new password clears flag and issues clean token
        var (chgCode, chgResp) = await authService.ChangePasswordAsync(new ChangePasswordDto { UserId = user.Id, CurrentPassword = tempPwd, NewPassword = "MyNewStrongPassword!9" });
        Assert.Equal(200, chgCode);
        Assert.False(chgResp.User!.MustChangePassword);
        var jwt2 = new JwtSecurityTokenHandler().ReadJwtToken(chgResp.Token!);
        Assert.DoesNotContain(jwt2.Claims, c => c.Type == "must_change_password");
    }

    [Fact]
    public async Task EmailSenders_AddressInjectionRejected_AndAcsFakeSucceeds()
    {
        var loggerMock = new Mock<ILogger<SmtpEmailSender>>();
        var smtp = new SmtpEmailSender(_defaultConfig, loggerMock.Object);
        var inj = await smtp.SendAsync("victim@test.com\r\nBcc:evil@test.com", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.Failed, inj.Status);

        var acsClientMock = new Mock<IAcsEmailClient>();
        acsClientMock
            .Setup(c => c.SendAsync("no-reply@voyagehub.test", "user@voyagehub.test", "Subj", "<p>hi</p>", "hi", It.IsAny<CancellationToken>()))
            .ReturnsAsync(EmailSendStatus.Succeeded);

        var acsSender = new AzureCommunicationEmailSender(_defaultConfig, Mock.Of<ILogger<AzureCommunicationEmailSender>>(), _ => acsClientMock.Object);
        var acsRes = await acsSender.SendAsync("user@voyagehub.test", "Subj", "<p>hi</p>", "hi");
        Assert.Equal(EmailDeliveryStatus.Sent, acsRes.Status);
    }

    [Fact]
    public void EmployeesController_RequiresAdminRole()
    {
        var attr = typeof(EmployeesController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().FirstOrDefault();
        Assert.NotNull(attr);
        Assert.Equal("Admin", attr!.Roles);

        var resendMethod = typeof(EmployeesController).GetMethod(nameof(EmployeesController.ResendCredentials));
        Assert.NotNull(resendMethod);
        Assert.Empty(resendMethod!.GetCustomAttributes(typeof(AllowAnonymousAttribute), true));
    }
}
