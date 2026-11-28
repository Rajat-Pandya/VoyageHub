using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VoyageHub.Business.Dtos;
using VoyageHub.Business.Services;

namespace VoyageHub.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin")]
public class EmployeesController : ControllerBase
{
    private readonly IEmployeeService _employeeService;

    public EmployeesController(IEmployeeService employeeService)
    {
        _employeeService = employeeService;
    }

    [HttpGet]
    public async Task<ActionResult<List<EmployeeDto>>> GetEmployees(
        [FromQuery] string? search,
        [FromQuery] string? department,
        [FromQuery] string? role,
        CancellationToken cancellationToken)
    {
        var employees = await _employeeService.GetEmployeesAsync(search, department, role, cancellationToken);
        return Ok(employees);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<EmployeeDto>> GetEmployeeById(Guid id, CancellationToken cancellationToken)
    {
        var employee = await _employeeService.GetEmployeeByIdAsync(id, cancellationToken);
        if (employee == null)
        {
            return NotFound(new { message = "Employee not found." });
        }
        return Ok(employee);
    }

    [HttpPost]
    public async Task<ActionResult<EmployeeDto>> CreateEmployee([FromBody] CreateEmployeeDto dto, CancellationToken cancellationToken)
    {
        var (success, message, employee) = await _employeeService.CreateEmployeeAsync(dto, cancellationToken);
        if (!success)
        {
            return BadRequest(new { message });
        }
        if (!string.IsNullOrEmpty(employee?.TemporaryPassword))
        {
            Response.Headers["Cache-Control"] = "no-store";
        }
        return CreatedAtAction(nameof(GetEmployeeById), new { id = employee!.Id }, employee);
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<EmployeeDto>> UpdateEmployee(Guid id, [FromBody] UpdateEmployeeDto dto, CancellationToken cancellationToken)
    {
        var (success, message, employee) = await _employeeService.UpdateEmployeeAsync(id, dto, cancellationToken);
        if (!success)
        {
            return BadRequest(new { message });
        }
        return Ok(employee);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteEmployee(Guid id, CancellationToken cancellationToken)
    {
        var (success, message) = await _employeeService.DeleteEmployeeAsync(id, cancellationToken);
        if (!success)
        {
            return BadRequest(new { message });
        }
        return Ok(new { success = true, message });
    }

    [HttpPost("batch-upload")]
    public async Task<ActionResult<BatchUploadResultDto>> BatchUpload(IFormFile? file, CancellationToken cancellationToken)
    {
        var uploadFile = file;

        if (uploadFile == null || uploadFile.Length == 0)
        {
            return BadRequest(new { message = "Please upload a valid .csv file." });
        }

        if (!uploadFile.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Only .csv files are supported for batch upload." });
        }

        using var stream = uploadFile.OpenReadStream();
        var result = await _employeeService.BatchUploadCsvAsync(stream, cancellationToken);
        if (result.CreatedEmployees.Exists(e => !string.IsNullOrEmpty(e.TemporaryPassword)))
        {
            Response.Headers["Cache-Control"] = "no-store";
        }
        return Ok(result);
    }

    [HttpPost("{id}/resend-credentials")]
    public async Task<ActionResult<EmployeeDto>> ResendCredentials(Guid id, CancellationToken cancellationToken)
    {
        var (success, message, employee) = await _employeeService.ResendCredentialsAsync(id, cancellationToken);
        if (!success)
        {
            return NotFound(new { message });
        }

        if (!string.IsNullOrEmpty(employee?.TemporaryPassword))
        {
            Response.Headers["Cache-Control"] = "no-store";
        }

        return Ok(employee);
    }

    [HttpGet("csv-template")]
    public IActionResult DownloadCsvTemplate()
    {
        var csvBuilder = new StringBuilder();
        csvBuilder.AppendLine("Name,Email,Role,Department");
        csvBuilder.AppendLine("Aarav Patel,aarav.patel@voyagehub.in,Employee,Engineering");
        csvBuilder.AppendLine("Priya Nair,priya.nair@voyagehub.in,Manager,Product Management");
        csvBuilder.AppendLine("Vikram Mehta,vikram.mehta@voyagehub.in,Finance,Finance & Accounts");

        var bytes = Encoding.UTF8.GetBytes(csvBuilder.ToString());
        return File(bytes, "text/csv", "employees_template.csv");
    }
}
