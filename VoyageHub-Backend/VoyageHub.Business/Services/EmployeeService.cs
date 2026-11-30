using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using VoyageHub.Business.Dtos;
using VoyageHub.Data;
using VoyageHub.Data.Entities;
using VoyageHub.Data.Repositories;

namespace VoyageHub.Business.Services;

public class EmployeeService : IEmployeeService
{
    private static readonly HashSet<string> ValidRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Employee", "Manager", "Finance", "Admin"
    };

    private readonly AppDbContext _context;
    private readonly IUserRepository _userRepository;
    private readonly IAuditService _auditService;
    private readonly ICurrentUserService _currentUserService;
    private readonly ITempPasswordGenerator _tempPasswordGenerator;
    private readonly IEmailSender _emailSender;
    private readonly IConfiguration _configuration;

    public EmployeeService(
        AppDbContext context,
        IUserRepository userRepository,
        IAuditService auditService,
        ICurrentUserService currentUserService,
        ITempPasswordGenerator tempPasswordGenerator,
        IEmailSender emailSender,
        IConfiguration configuration)
    {
        _context = context;
        _userRepository = userRepository;
        _auditService = auditService;
        _currentUserService = currentUserService;
        _tempPasswordGenerator = tempPasswordGenerator;
        _emailSender = emailSender;
        _configuration = configuration;
    }

    public async Task<List<EmployeeDto>> GetEmployeesAsync(
        string? search = null,
        string? department = null,
        string? role = null,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Users
            .Include(u => u.Department)
            .Include(u => u.Manager)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(u => EF.Functions.Like(u.Name, $"%{term}%") || EF.Functions.Like(u.Email, $"%{term}%"));
        }

        if (!string.IsNullOrWhiteSpace(department) && !department.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var deptTerm = department.Trim().ToLower();
            query = query.Where(u => u.Department != null && EF.Functions.Like(u.Department.Name, deptTerm));
        }

        if (!string.IsNullOrWhiteSpace(role) && !role.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var roleTerm = role.Trim().ToLower();
            query = query.Where(u => EF.Functions.Like(u.Role, roleTerm));
        }

        var users = await query
            .OrderBy(u => u.Name)
            .ToListAsync(cancellationToken);

        return users.Select(MapToDto).ToList();
    }

    public async Task<EmployeeDto?> GetEmployeeByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var user = await _context.Users
            .Include(u => u.Department)
            .Include(u => u.Manager)
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

        return user != null ? MapToDto(user) : null;
    }

    public async Task<(bool Success, string Message, EmployeeDto? Employee)> CreateEmployeeAsync(
        CreateEmployeeDto dto,
        CancellationToken cancellationToken = default)
    {
        if (dto == null)
            return (false, "Employee data is required.", null);

        var name = dto.Name?.Trim() ?? string.Empty;
        var email = dto.Email?.Trim().ToLowerInvariant() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(name))
            return (false, "Full Name is required.", null);

        if (!EmailAddressValidator.TryValidate(dto.Email, out var mailbox, out _))
            return (false, "A valid email address is required.", null);

        email = mailbox!.Address.ToLowerInvariant();

        var existingUser = await _context.Users
            .AnyAsync(u => EF.Functions.Like(u.Email, email), cancellationToken);
        if (existingUser)
            return (false, $"An account with email '{email}' already exists.", null);

        var role = NormalizeRole(dto.Role);

        Guid? deptId = dto.DepartmentId;
        if (!deptId.HasValue && !string.IsNullOrWhiteSpace(dto.DepartmentName))
        {
            deptId = await ResolveOrCreateDepartmentIdAsync(dto.DepartmentName.Trim(), cancellationToken);
        }

        var tempPassword = _tempPasswordGenerator.Generate();
        var passwordHash = _tempPasswordGenerator.HashPassword(tempPassword);
        var expiresAt = _tempPasswordGenerator.GetExpiryUtc();

        var newUser = new User
        {
            Id = Guid.NewGuid(),
            Name = name,
            Email = email,
            PasswordHash = passwordHash,
            Role = role,
            DepartmentId = deptId,
            ManagerId = dto.ManagerId,
            EmployeeCode = NormalizeOptional(dto.EmployeeCode),
            PhoneNumber = NormalizeOptional(dto.PhoneNumber),
            HomeCity = NormalizeOptional(dto.HomeCity),
            MustChangePassword = true,
            TempPasswordExpiresAt = expiresAt,
            CredentialsEmailStatus = "NotSent",
            CreatedAt = DateTime.UtcNow
        };

        await _context.Users.AddAsync(newUser, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);

        await SendCredentialsEmailAsync(newUser, tempPassword, cancellationToken);

        await _auditService.LogAsync(
            entityType: "EMPLOYEE",
            entityId: newUser.Id,
            action: "Create Employee",
            actorId: _currentUserService.UserId,
            actorName: _currentUserService.UserName ?? "System Admin",
            changeDetail: $"Created employee account '{newUser.Name}' ({newUser.Email}) with role '{newUser.Role}'. Credentials email status: {newUser.CredentialsEmailStatus}",
            severity: "MEDIUM",
            cancellationToken: cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);

        var created = await GetEmployeeByIdAsync(newUser.Id, cancellationToken);
        if (created != null && ShowTempPasswordToAdmin())
        {
            created.TemporaryPassword = tempPassword;
        }
        return (true, "Employee created successfully.", created);
    }

    public async Task<(bool Success, string Message, EmployeeDto? Employee)> ResendCredentialsAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var user = await _context.Users
            .Include(u => u.Department)
            .Include(u => u.Manager)
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

        if (user == null)
        {
            return (false, "Employee not found.", null);
        }

        var tempPassword = _tempPasswordGenerator.Generate();
        user.PasswordHash = _tempPasswordGenerator.HashPassword(tempPassword);
        user.MustChangePassword = true;
        user.TempPasswordExpiresAt = _tempPasswordGenerator.GetExpiryUtc();
        user.CredentialsEmailStatus = "NotSent";
        user.CredentialsEmailSentAt = null;
        await _context.SaveChangesAsync(cancellationToken);

        await SendCredentialsEmailAsync(user, tempPassword, cancellationToken);

        await _auditService.LogAsync(
            entityType: "EMPLOYEE",
            entityId: user.Id,
            action: "Resend Credentials",
            actorId: _currentUserService.UserId,
            actorName: _currentUserService.UserName ?? "System Admin",
            changeDetail: $"Reissued temporary credentials for '{user.Name}' ({user.Email}). Credentials email status: {user.CredentialsEmailStatus}",
            severity: "MEDIUM",
            cancellationToken: cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);

        var dto = MapToDto(user);
        if (ShowTempPasswordToAdmin())
        {
            dto.TemporaryPassword = tempPassword;
        }

        return (true, "Temporary credentials reissued.", dto);
    }

    public async Task<(bool Success, string Message, EmployeeDto? Employee)> UpdateEmployeeAsync(
        Guid id,
        UpdateEmployeeDto dto,
        CancellationToken cancellationToken = default)
    {
        if (dto == null)
            return (false, "Employee data is required.", null);

        var user = await _context.Users
            .Include(u => u.Department)
            .Include(u => u.Manager)
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

        if (user == null)
            return (false, "Employee not found.", null);

        var name = dto.Name?.Trim() ?? string.Empty;
        var email = dto.Email?.Trim().ToLowerInvariant() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(name))
            return (false, "Full Name is required.", null);

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            return (false, "A valid email address is required.", null);

        var duplicateEmail = await _context.Users
            .AnyAsync(u => u.Id != id && EF.Functions.Like(u.Email, email), cancellationToken);
        if (duplicateEmail)
            return (false, $"Email '{email}' is already in use by another account.", null);

        var oldRole = user.Role;
        user.Name = name;
        user.Email = email;
        user.Role = NormalizeRole(dto.Role);

        if (dto.DepartmentId.HasValue)
        {
            user.DepartmentId = dto.DepartmentId.Value;
        }
        else if (!string.IsNullOrWhiteSpace(dto.DepartmentName))
        {
            user.DepartmentId = await ResolveOrCreateDepartmentIdAsync(dto.DepartmentName.Trim(), cancellationToken);
        }

        if (dto.ManagerId.HasValue && dto.ManagerId.Value != id)
        {
            user.ManagerId = dto.ManagerId.Value;
        }
        else if (!dto.ManagerId.HasValue)
        {
            user.ManagerId = null;
        }

        user.EmployeeCode = NormalizeOptional(dto.EmployeeCode);
        user.PhoneNumber = NormalizeOptional(dto.PhoneNumber);
        user.HomeCity = NormalizeOptional(dto.HomeCity);

        if (!string.IsNullOrWhiteSpace(dto.Password))
        {
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password.Trim());
        }

        await _context.SaveChangesAsync(cancellationToken);

        await _auditService.LogAsync(
            entityType: "EMPLOYEE",
            entityId: user.Id,
            action: "Update Employee",
            actorId: _currentUserService.UserId,
            actorName: _currentUserService.UserName ?? "System Admin",
            changeDetail: $"Updated employee '{user.Name}' ({user.Email}) [Role: {oldRole} → {user.Role}]",
            severity: "LOW",
            cancellationToken: cancellationToken);

        var updated = await GetEmployeeByIdAsync(user.Id, cancellationToken);
        return (true, "Employee updated successfully.", updated);
    }

    public async Task<(bool Success, string Message)> DeleteEmployeeAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var user = await _context.Users
            .Include(u => u.Subordinates)
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

        if (user == null)
            return (false, "Employee not found.");

        if (_currentUserService.UserId.HasValue && _currentUserService.UserId.Value == id)
            return (false, "You cannot delete your own active administrator account.");

        // Clear subordinate manager references
        var subordinates = await _context.Users
            .Where(u => u.ManagerId == id)
            .ToListAsync(cancellationToken);
        foreach (var sub in subordinates)
        {
            sub.ManagerId = null;
        }

        // Clear approver references on approval steps
        var steps = await _context.ApprovalSteps
            .Where(s => s.ApproverId == id)
            .ToListAsync(cancellationToken);
        foreach (var s in steps)
        {
            s.ApproverId = null;
        }

        // Clear user references on support tickets
        var tickets = await _context.SupportTickets
            .Where(t => t.UserId == id)
            .ToListAsync(cancellationToken);
        foreach (var t in tickets)
        {
            t.UserId = null;
        }

        _context.Users.Remove(user);
        await _context.SaveChangesAsync(cancellationToken);

        await _auditService.LogAsync(
            entityType: "EMPLOYEE",
            entityId: id,
            action: "Delete Employee",
            actorId: _currentUserService.UserId,
            actorName: _currentUserService.UserName ?? "System Admin",
            changeDetail: $"Deleted employee record for '{user.Name}' ({user.Email})",
            severity: "HIGH",
            cancellationToken: cancellationToken);

        return (true, $"Employee '{user.Name}' deleted successfully.");
    }

    public async Task<BatchUploadResultDto> BatchUploadCsvAsync(
        Stream csvStream,
        CancellationToken cancellationToken = default)
    {
        var result = new BatchUploadResultDto();
        using var reader = new StreamReader(csvStream);

        var headerLine = await reader.ReadLineAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(headerLine))
        {
            result.Errors.Add("CSV file is empty.");
            return result;
        }

        var delimiter = headerLine.Contains(';') ? ';' : ',';
        var headers = ParseCsvRow(headerLine, delimiter)
            .Select(h => h.Trim().ToLowerInvariant())
            .ToList();

        int nameCol = headers.FindIndex(h => h == "name" || h == "fullname" || h == "full name");
        int emailCol = headers.FindIndex(h => h == "email" || h == "emailaddress" || h == "work email");
        int roleCol = headers.FindIndex(h => h == "role" || h == "designation");
        int deptCol = headers.FindIndex(h => h == "department" || h == "departmentname" || h == "dept");
        int mgrCol = headers.FindIndex(h => h == "manager" || h == "manageremail" || h == "manager name");

        if (nameCol < 0 || emailCol < 0)
        {
            result.Errors.Add("CSV must contain at least 'Name' and 'Email' columns in the header.");
            return result;
        }

        var dataLines = new List<(int LineNumber, string Line)>();
        int lineNumber = 1;
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken)) != null)
        {
            lineNumber++;
            if (!string.IsNullOrWhiteSpace(line))
            {
                dataLines.Add((lineNumber, line));
            }
        }

        var maxBatchSize = int.TryParse(_configuration["Email:MaxBatchSize"], out var maxBatch) && maxBatch > 0 ? maxBatch : 50;
        if (dataLines.Count > maxBatchSize)
        {
            result.Errors.Add($"CSV batch contains {dataLines.Count} rows, which exceeds Email:MaxBatchSize ({maxBatchSize}).");
            return result;
        }

        var existingEmails = (await _context.Users
            .Select(u => u.Email.ToLower())
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var existingDepartments = await _context.Departments
            .ToListAsync(cancellationToken);

        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validRows = new List<(int LineNumber, string Name, string Email, string Role, string? DeptName, string? MgrVal)>();

        foreach (var entry in dataLines)
        {
            result.TotalProcessed++;
            var values = ParseCsvRow(entry.Line, delimiter);
            var rowName = nameCol < values.Count ? values[nameCol].Trim() : string.Empty;
            var rawEmail = emailCol < values.Count ? values[emailCol].Trim() : string.Empty;

            if (string.IsNullOrWhiteSpace(rowName))
            {
                result.FailureCount++;
                var msg = $"Row {entry.LineNumber}: Employee name is missing.";
                result.Errors.Add(msg);
                result.Rows.Add(new BatchRowResultDto { RowNumber = entry.LineNumber, Name = rowName, Email = rawEmail, Status = "Invalid", Message = msg });
                continue;
            }

            if (!EmailAddressValidator.TryValidate(rawEmail, out var mailbox, out var emailErr))
            {
                result.FailureCount++;
                var msg = $"Row {entry.LineNumber}: {emailErr ?? "Invalid email."}";
                result.Errors.Add(msg);
                result.Rows.Add(new BatchRowResultDto { RowNumber = entry.LineNumber, Name = rowName, Email = rawEmail, Status = "Invalid", Message = msg });
                continue;
            }

            var normalizedEmail = mailbox!.Address.ToLowerInvariant();
            if (!seenEmails.Add(normalizedEmail))
            {
                result.FailureCount++;
                var msg = $"Row {entry.LineNumber}: Duplicate email '{normalizedEmail}' in CSV file.";
                result.Errors.Add(msg);
                result.Rows.Add(new BatchRowResultDto { RowNumber = entry.LineNumber, Name = rowName, Email = normalizedEmail, Status = "Skipped", Message = msg });
                continue;
            }

            if (existingEmails.Contains(normalizedEmail))
            {
                result.FailureCount++;
                var msg = $"Row {entry.LineNumber}: Email '{normalizedEmail}' already exists.";
                result.Errors.Add(msg);
                result.Rows.Add(new BatchRowResultDto { RowNumber = entry.LineNumber, Name = rowName, Email = normalizedEmail, Status = "Skipped", Message = msg });
                continue;
            }

            string normalizedRole = "Employee";
            if (roleCol >= 0 && roleCol < values.Count && !string.IsNullOrWhiteSpace(values[roleCol]))
            {
                var rawRole = values[roleCol].Trim();
                if (!ValidRoles.TryGetValue(rawRole, out var validRole))
                {
                    result.FailureCount++;
                    var msg = $"Row {entry.LineNumber}: Invalid role '{rawRole}'.";
                    result.Errors.Add(msg);
                    result.Rows.Add(new BatchRowResultDto { RowNumber = entry.LineNumber, Name = rowName, Email = normalizedEmail, Status = "Invalid", Message = msg });
                    continue;
                }
                normalizedRole = validRole;
            }

            string? deptName = (deptCol >= 0 && deptCol < values.Count && !string.IsNullOrWhiteSpace(values[deptCol]))
                ? values[deptCol].Trim()
                : null;

            if (deptName != null && deptName.Length > 150)
            {
                result.FailureCount++;
                var msg = $"Row {entry.LineNumber}: Department name exceeds 150 characters.";
                result.Errors.Add(msg);
                result.Rows.Add(new BatchRowResultDto { RowNumber = entry.LineNumber, Name = rowName, Email = normalizedEmail, Status = "Invalid", Message = msg });
                continue;
            }

            var mgrVal = (mgrCol >= 0 && mgrCol < values.Count && !string.IsNullOrWhiteSpace(values[mgrCol]))
                ? values[mgrCol].Trim().ToLowerInvariant()
                : null;

            validRows.Add((entry.LineNumber, rowName, normalizedEmail, normalizedRole, deptName, mgrVal));
        }

        var delayMs = int.TryParse(_configuration["Email:DelayBetweenSendsMs"], out var dMs) && dMs > 0 ? dMs : 0;
        var showTemp = ShowTempPasswordToAdmin();
        int sentCount = 0, failedEmailCount = 0;

        for (int i = 0; i < validRows.Count; i++)
        {
            var row = validRows[i];

            Guid? deptId = null;
            if (!string.IsNullOrWhiteSpace(row.DeptName))
            {
                var matchDept = existingDepartments.FirstOrDefault(d => d.Name.Equals(row.DeptName, StringComparison.OrdinalIgnoreCase));
                if (matchDept == null)
                {
                    matchDept = new Department { Id = Guid.NewGuid(), Name = row.DeptName };
                    await _context.Departments.AddAsync(matchDept, cancellationToken);
                    await _context.SaveChangesAsync(cancellationToken);
                    existingDepartments.Add(matchDept);
                }
                deptId = matchDept.Id;
            }

            Guid? mgrId = null;
            if (!string.IsNullOrWhiteSpace(row.MgrVal))
            {
                var mgrUser = await _context.Users
                    .FirstOrDefaultAsync(u => EF.Functions.Like(u.Email, row.MgrVal) || EF.Functions.Like(u.Name, row.MgrVal), cancellationToken);
                if (mgrUser != null)
                {
                    mgrId = mgrUser.Id;
                }
            }

            var tempPassword = _tempPasswordGenerator.Generate();
            var passwordHash = _tempPasswordGenerator.HashPassword(tempPassword);
            var expiresAt = _tempPasswordGenerator.GetExpiryUtc();

            var newUser = new User
            {
                Id = Guid.NewGuid(),
                Name = row.Name,
                Email = row.Email,
                PasswordHash = passwordHash,
                Role = row.Role,
                DepartmentId = deptId,
                ManagerId = mgrId,
                MustChangePassword = true,
                TempPasswordExpiresAt = expiresAt,
                CredentialsEmailStatus = "NotSent",
                CreatedAt = DateTime.UtcNow
            };

            await _context.Users.AddAsync(newUser, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);

            var sendRes = await SendCredentialsEmailAsync(newUser, tempPassword, cancellationToken);
            if (sendRes.Status == EmailDeliveryStatus.Sent) sentCount++;
            else if (sendRes.Status == EmailDeliveryStatus.Failed) failedEmailCount++;

            var rowStatus = sendRes.Status switch
            {
                EmailDeliveryStatus.Sent => "CreatedAndEmailed",
                EmailDeliveryStatus.Failed => "CreatedEmailFailed",
                _ => "CreatedEmailNotConfigured"
            };

            result.SuccessCount++;
            result.CreatedEmployees.Add(new EmployeeDto
            {
                Id = newUser.Id,
                Name = newUser.Name,
                Email = newUser.Email,
                Role = newUser.Role,
                DepartmentId = newUser.DepartmentId,
                DepartmentName = row.DeptName ?? "General",
                MustChangePassword = newUser.MustChangePassword,
                TempPasswordExpiresAt = newUser.TempPasswordExpiresAt,
                CredentialsEmailStatus = newUser.CredentialsEmailStatus,
                CredentialsEmailSentAt = newUser.CredentialsEmailSentAt,
                TemporaryPassword = showTemp ? tempPassword : null,
                CreatedAt = newUser.CreatedAt
            });
            result.Rows.Add(new BatchRowResultDto
            {
                RowNumber = row.LineNumber,
                Name = newUser.Name,
                Email = newUser.Email,
                Status = rowStatus,
                Message = sendRes.ErrorMessage,
                EmployeeId = newUser.Id,
                CredentialsEmailStatus = newUser.CredentialsEmailStatus,
                TemporaryPassword = showTemp ? tempPassword : null
            });

            if (delayMs > 0 && i < validRows.Count - 1)
            {
                await Task.Delay(delayMs, cancellationToken);
            }
        }

        if (result.SuccessCount > 0)
        {
            await _auditService.LogAsync(
                entityType: "EMPLOYEE",
                entityId: _currentUserService.UserId ?? Guid.Empty,
                action: "Batch CSV Upload",
                actorId: _currentUserService.UserId,
                actorName: _currentUserService.UserName ?? "System Admin",
                changeDetail: $"Imported {result.SuccessCount} employees from CSV ({sentCount} emailed, {failedEmailCount} email failed, {result.FailureCount} skipped/invalid)",
                severity: "MEDIUM",
                cancellationToken: cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        return result;
    }

    private async Task<Guid?> ResolveOrCreateDepartmentIdAsync(string departmentName, CancellationToken cancellationToken)
    {
        var lower = departmentName.ToLower();
        var dept = await _context.Departments
            .FirstOrDefaultAsync(d => EF.Functions.Like(d.Name, lower), cancellationToken);

        if (dept == null)
        {
            dept = new Department
            {
                Id = Guid.NewGuid(),
                Name = departmentName
            };
            await _context.Departments.AddAsync(dept, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        return dept.Id;
    }

    private static string NormalizeRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return "Employee";
        var trimmed = role.Trim();
        if (ValidRoles.TryGetValue(trimmed, out var valid))
        {
            return valid;
        }
        return "Employee";
    }

    private static EmployeeDto MapToDto(User u)
    {
        return new EmployeeDto
        {
            Id = u.Id,
            Name = u.Name,
            Email = u.Email,
            Role = u.Role,
            DepartmentId = u.DepartmentId,
            DepartmentName = u.Department != null ? u.Department.Name : "General",
            ManagerId = u.ManagerId,
            ManagerName = u.Manager != null ? u.Manager.Name : null,
            EmployeeCode = u.EmployeeCode,
            PhoneNumber = u.PhoneNumber,
            HomeCity = u.HomeCity,
            MustChangePassword = u.MustChangePassword,
            TempPasswordExpiresAt = u.TempPasswordExpiresAt,
            CredentialsEmailStatus = u.CredentialsEmailStatus,
            CredentialsEmailSentAt = u.CredentialsEmailSentAt,
            CreatedAt = u.CreatedAt
        };
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<EmailSendResult> SendCredentialsEmailAsync(
        User user,
        string tempPassword,
        CancellationToken cancellationToken)
    {
        var expiresAt = user.TempPasswordExpiresAt ?? _tempPasswordGenerator.GetExpiryUtc();
        var (subject, htmlBody, textBody) = CredentialEmailTemplate.Build(
            user.Name,
            user.Email,
            tempPassword,
            expiresAt,
            _configuration["FrontendUrl"]);

        EmailSendResult sendResult;
        try
        {
            sendResult = await _emailSender.SendAsync(user.Email, subject, htmlBody, textBody, cancellationToken);
        }
        catch
        {
            sendResult = new EmailSendResult(EmailDeliveryStatus.Failed, "Email delivery failed.");
        }

        user.CredentialsEmailStatus = sendResult.Status switch
        {
            EmailDeliveryStatus.Sent => "Sent",
            EmailDeliveryStatus.NotConfigured => "NotConfigured",
            _ => "Failed"
        };
        user.CredentialsEmailSentAt = sendResult.Status == EmailDeliveryStatus.Sent ? DateTime.UtcNow : null;
        await _context.SaveChangesAsync(cancellationToken);

        return sendResult;
    }

    private bool ShowTempPasswordToAdmin()
    {
        var raw = _configuration["Features:ShowTempPasswordToAdmin"];
        if (bool.TryParse(raw, out var flag))
        {
            return flag;
        }
        var env = _configuration["ASPNETCORE_ENVIRONMENT"];
        return string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> ParseCsvRow(string row, char delimiter)
    {
        var list = new List<string>();
        var pattern = string.Format(@"(?<=^|{0})(\""(?:[^\""]|\""\"")*\""|[^\""{0}]*)", Regex.Escape(delimiter.ToString()));
        var matches = Regex.Matches(row, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));

        foreach (Match match in matches)
        {
            var val = match.Value;
            if (val.StartsWith('\"') && val.EndsWith('\"') && val.Length >= 2)
            {
                val = val.Substring(1, val.Length - 2).Replace("\"\"", "\"");
            }
            list.Add(val);
        }

        return list;
    }
}
