using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartFactory.Application.DTOs;
using SmartFactory.Application.Interfaces;
using SmartFactory.Application.Services;

namespace SmartFactory.Api.Controllers;

public abstract class FactoryControllerBase : ControllerBase
{
    protected string CurrentUsername => User.Identity?.Name ?? "anonymous";

    protected Guid? CurrentUserId
    {
        get
        {
            var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }
}

[ApiController]
[Route("api/[controller]")]
public sealed class AuthController(IAuthService authService) : FactoryControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var result = await authService.LoginAsync(request, ct);
        return result is null ? Unauthorized(new { message = "Invalid username or password." }) : Ok(result);
    }

    [HttpGet("me")]
    [Authorize]
    public ActionResult<object> Me() => Ok(new
    {
        id = CurrentUserId,
        username = CurrentUsername,
        fullName = User.FindFirstValue("fullName"),
        email = User.FindFirstValue(ClaimTypes.Email),
        role = User.FindFirstValue(ClaimTypes.Role)
    });

    [HttpGet("users")]
    [Authorize(Roles = "Administrator")]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> GetUsers(CancellationToken ct) =>
        Ok(await authService.GetUsersAsync(ct));

    [HttpPost("register")]
    [Authorize(Roles = "Administrator")]
    public async Task<ActionResult<UserDto>> Register([FromBody] RegisterUserRequest request, CancellationToken ct)
    {
        var created = await authService.RegisterUserAsync(request, CurrentUsername, CurrentUserId, ct);
        return CreatedAtAction(nameof(GetUsers), new { id = created.Id }, created);
    }
}

[ApiController]
[Route("api/[controller]")]
[Authorize]
public sealed class MachinesController(IMachineService machineService) : FactoryControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MachineSummaryDto>>> GetAll(CancellationToken ct) =>
        Ok(await machineService.GetAllAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<MachineDetailDto>> GetById(Guid id, CancellationToken ct)
    {
        var machine = await machineService.GetByIdAsync(id, ct);
        return machine is null ? NotFound() : Ok(machine);
    }

    [HttpGet("{id:guid}/telemetry")]
    public async Task<ActionResult<IReadOnlyList<MachineTelemetryDto>>> GetTelemetry(
        Guid id,
        [FromQuery] int limit = 100,
        CancellationToken ct = default) =>
        Ok(await machineService.GetTelemetryHistoryAsync(id, limit, ct));

    [HttpGet("{id:guid}/telemetry/export")]
    [Produces("text/csv")]
    public async Task<IActionResult> ExportTelemetryCsv(
        Guid id,
        [FromQuery] int limit = 500,
        CancellationToken ct = default)
    {
        var machine = await machineService.GetByIdAsync(id, ct);
        if (machine is null)
        {
            return NotFound();
        }

        var clampedLimit = Math.Clamp(limit, 1, 5000);
        var telemetry = await machineService.GetTelemetryHistoryAsync(id, clampedLimit, ct);
        var csv = CsvExporter.ExportTelemetry(telemetry);
        var fileName = $"smartfactory-telemetry-{machine.Code}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.csv";
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", fileName);
    }

    [HttpGet("{id:guid}/events")]
    public async Task<ActionResult<IReadOnlyList<MachineEventDto>>> GetEvents(
        Guid id,
        [FromQuery] int limit = 50,
        CancellationToken ct = default) =>
        Ok(await machineService.GetRecentEventsAsync(id, limit, ct));

    [HttpPost("{id:guid}/commands")]
    [Authorize(Roles = "Operator,Administrator")]
    public async Task<ActionResult<CommandExecutionResultDto>> ExecuteCommand(
        Guid id,
        [FromBody] MachineCommandRequest request,
        CancellationToken ct)
    {
        var result = await machineService.ExecuteCommandAsync(id, request, CurrentUsername, CurrentUserId, ct);
        return result.Succeeded ? Ok(result) : UnprocessableEntity(result);
    }

    [HttpPut("{id:guid}/parameters")]
    [Authorize(Roles = "Operator,Administrator")]
    public async Task<ActionResult<MachineDetailDto>> UpdateParameters(
        Guid id,
        [FromBody] UpdateMachineParametersRequest request,
        CancellationToken ct)
    {
        var updated = await machineService.UpdateParametersAsync(id, request, CurrentUsername, CurrentUserId, ct);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpPut("{id:guid}/thresholds")]
    [Authorize(Roles = "Administrator")]
    public async Task<ActionResult<MachineDetailDto>> UpdateThresholds(
        Guid id,
        [FromBody] UpdateThresholdsRequest request,
        CancellationToken ct)
    {
        var updated = await machineService.UpdateThresholdsAsync(id, request, CurrentUsername, CurrentUserId, ct);
        return updated is null ? NotFound() : Ok(updated);
    }
}
