using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartFactory.Application.DTOs;
using SmartFactory.Application.Interfaces;
using SmartFactory.Application.Services;
using SmartFactory.Domain.Enums;

namespace SmartFactory.Api.Controllers;

[ApiController]
[Route("api/production-orders")]
[Authorize]
public sealed class ProductionOrdersController(IProductionService productionService) : FactoryControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ProductionOrderDto>>> GetAll(
        [FromQuery] ProductionOrderStatus? status = null,
        CancellationToken ct = default) =>
        Ok(await productionService.GetOrdersAsync(status, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ProductionOrderDto>> GetById(Guid id, CancellationToken ct)
    {
        var order = await productionService.GetOrderByIdAsync(id, ct);
        return order is null ? NotFound() : Ok(order);
    }

    [HttpPost]
    [Authorize(Roles = "Operator,Administrator")]
    public async Task<ActionResult<ProductionOrderDto>> Create(
        [FromBody] CreateProductionOrderRequest request,
        CancellationToken ct)
    {
        var created = await productionService.CreateOrderAsync(request, CurrentUsername, CurrentUserId, ct);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPatch("{id:guid}/status")]
    [Authorize(Roles = "Operator,Administrator")]
    public async Task<ActionResult<ProductionOrderDto>> UpdateStatus(
        Guid id,
        [FromQuery] ProductionOrderStatus status,
        CancellationToken ct)
    {
        var updated = await productionService.UpdateOrderStatusAsync(id, status, CurrentUsername, CurrentUserId, ct);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpPost("{id:guid}/records")]
    [Authorize(Roles = "Operator,Administrator")]
    public async Task<ActionResult<ProductionOrderDto>> RecordBatch(
        Guid id,
        [FromBody] RecordProductionBatchRequest request,
        CancellationToken ct)
    {
        var updated = await productionService.RecordProductionBatchAsync(id, request, CurrentUsername, CurrentUserId, ct);
        return updated is null ? NotFound() : Ok(updated);
    }
}

[ApiController]
[Route("api/[controller]")]
[Authorize]
public sealed class AlarmsController(IAlarmService alarmService) : FactoryControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AlarmDto>>> GetAll(
        [FromQuery] AlarmStatus? status = null,
        [FromQuery] Guid? machineId = null,
        [FromQuery] int limit = 100,
        CancellationToken ct = default) =>
        Ok(await alarmService.GetAlarmsAsync(status, machineId, limit, ct));

    [HttpGet("export")]
    [Produces("text/csv")]
    public async Task<IActionResult> ExportCsv(
        [FromQuery] AlarmStatus? status = null,
        [FromQuery] Guid? machineId = null,
        [FromQuery] int limit = 500,
        CancellationToken ct = default)
    {
        var clampedLimit = Math.Clamp(limit, 1, 5000);
        var alarms = await alarmService.GetAlarmsAsync(status, machineId, clampedLimit, ct);
        var csv = CsvExporter.ExportAlarms(alarms);
        var fileName = $"smartfactory-alarms-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.csv";
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", fileName);
    }

    [HttpPost("{id:guid}/acknowledge")]
    [Authorize(Roles = "Operator,Administrator")]
    public async Task<ActionResult<AlarmDto>> Acknowledge(Guid id, CancellationToken ct)
    {
        var alarm = await alarmService.AcknowledgeAsync(id, CurrentUsername, CurrentUserId, ct);
        return alarm is null ? NotFound() : Ok(alarm);
    }

    [HttpPost("{id:guid}/resolve")]
    [Authorize(Roles = "Operator,Administrator")]
    public async Task<ActionResult<AlarmDto>> Resolve(Guid id, CancellationToken ct)
    {
        var alarm = await alarmService.ResolveAsync(id, CurrentUsername, CurrentUserId, ct);
        return alarm is null ? NotFound() : Ok(alarm);
    }

    [HttpPost("simulate-fault/{machineId:guid}")]
    [Authorize(Roles = "Administrator")]
    public async Task<ActionResult<AlarmDto>> SimulateFault(
        Guid machineId,
        [FromBody] SimulateFaultRequest request,
        CancellationToken ct) =>
        Ok(await alarmService.SimulateFaultAsync(machineId, request, CurrentUsername, CurrentUserId, ct));
}

[ApiController]
[Route("api/[controller]")]
[Authorize]
public sealed class MaintenanceController(IMaintenanceService maintenanceService) : FactoryControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MaintenanceRecordDto>>> GetAll(
        [FromQuery] Guid? machineId = null,
        [FromQuery] MaintenanceStatus? status = null,
        CancellationToken ct = default) =>
        Ok(await maintenanceService.GetRecordsAsync(machineId, status, ct));

    [HttpPost]
    [Authorize(Roles = "Operator,Administrator")]
    public async Task<ActionResult<MaintenanceRecordDto>> Schedule(
        [FromBody] CreateMaintenanceRecordRequest request,
        CancellationToken ct)
    {
        var created = await maintenanceService.ScheduleAsync(request, CurrentUsername, CurrentUserId, ct);
        return CreatedAtAction(nameof(GetAll), new { machineId = created.MachineId }, created);
    }

    [HttpPost("{id:guid}/complete")]
    [Authorize(Roles = "Operator,Administrator")]
    public async Task<ActionResult<MaintenanceRecordDto>> Complete(
        Guid id,
        [FromBody] CompleteMaintenanceRequest request,
        CancellationToken ct)
    {
        var completed = await maintenanceService.CompleteAsync(id, request, CurrentUsername, CurrentUserId, ct);
        return completed is null ? NotFound() : Ok(completed);
    }

    [HttpGet("anomalies")]
    public async Task<ActionResult<IReadOnlyList<RuleAnomalyAlertDto>>> GetRuleAnomalies(CancellationToken ct) =>
        Ok(await maintenanceService.GetRuleAnomaliesAsync(ct));
}

[ApiController]
[Route("api/[controller]")]
[Authorize]
public sealed class DashboardController(IDashboardService dashboardService) : FactoryControllerBase
{
    [HttpGet("overview")]
    public async Task<ActionResult<DashboardOverviewDto>> GetOverview(CancellationToken ct) =>
        Ok(await dashboardService.GetOverviewAsync(ct));

    [HttpGet("analytics")]
    public async Task<ActionResult<AnalyticsSummaryDto>> GetAnalytics(CancellationToken ct) =>
        Ok(await dashboardService.GetAnalyticsAsync(ct));

    [HttpGet("audit-logs")]
    [Authorize(Roles = "Administrator")]
    public async Task<ActionResult<IReadOnlyList<AuditLogDto>>> GetAuditLogs(
        [FromQuery] int limit = 100,
        CancellationToken ct = default) =>
        Ok(await dashboardService.GetAuditLogsAsync(limit, ct));

    [HttpGet("audit-logs/export")]
    [Authorize(Roles = "Administrator")]
    [Produces("text/csv")]
    public async Task<IActionResult> ExportAuditLogsCsv(
        [FromQuery] int limit = 500,
        CancellationToken ct = default)
    {
        var clampedLimit = Math.Clamp(limit, 1, 5000);
        var logs = await dashboardService.GetAuditLogsAsync(clampedLimit, ct);
        var csv = CsvExporter.ExportAuditLogs(logs);
        var fileName = $"smartfactory-audit-logs-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.csv";
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", fileName);
    }
}
