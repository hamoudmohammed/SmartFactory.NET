using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Application.DTOs;
using SmartFactory.Application.Interfaces;
using SmartFactory.Domain.Entities;
using SmartFactory.Domain.Enums;
using SmartFactory.Domain.Services;
using SmartFactory.Domain.StateMachine;
using SmartFactory.Infrastructure.Persistence;

namespace SmartFactory.Infrastructure.Services;

public sealed class MachineService(
    SmartFactoryDbContext db,
    IMqttCommunicationService mqtt,
    IRealtimeNotificationService realtime,
    ILogger<MachineService> logger) : IMachineService
{
    public async Task<IReadOnlyList<MachineSummaryDto>> GetAllAsync(CancellationToken ct = default)
    {
        var machines = await db.Machines.AsNoTracking().OrderBy(m => m.Code).ToListAsync(ct);
        var activeAlarmCounts = await db.Alarms.AsNoTracking()
            .Where(a => a.Status != AlarmStatus.Resolved)
            .GroupBy(a => a.MachineId)
            .Select(g => new { MachineId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.MachineId, x => x.Count, ct);

        return machines.Select(m => MapToSummary(m, activeAlarmCounts.GetValueOrDefault(m.Id))).ToList();
    }

    public async Task<MachineDetailDto?> GetByIdAsync(Guid machineId, CancellationToken ct = default)
    {
        var machine = await db.Machines.AsNoTracking().FirstOrDefaultAsync(m => m.Id == machineId, ct);
        return machine is null ? null : MapToDetail(machine);
    }

    public async Task<MachineDetailDto?> GetByCodeAsync(string machineCode, CancellationToken ct = default)
    {
        var machine = await db.Machines.AsNoTracking().FirstOrDefaultAsync(m => m.Code == machineCode, ct);
        return machine is null ? null : MapToDetail(machine);
    }

    public async Task<IReadOnlyList<MachineTelemetryDto>> GetTelemetryHistoryAsync(Guid machineId, int limit = 100, CancellationToken ct = default)
    {
        var clampedLimit = Math.Clamp(limit, 1, 500);
        var machineCode = await db.Machines.AsNoTracking()
            .Where(m => m.Id == machineId)
            .Select(m => m.Code)
            .FirstOrDefaultAsync(ct);

        if (machineCode is null)
        {
            return [];
        }

        var rows = await db.MachineTelemetry.AsNoTracking()
            .Where(t => t.MachineId == machineId)
            .OrderByDescending(t => t.Timestamp)
            .Take(clampedLimit)
            .ToListAsync(ct);

        rows.Reverse();
        return rows.Select(t => MapToTelemetryDto(t, machineCode)).ToList();
    }

    public async Task<IReadOnlyList<MachineEventDto>> GetRecentEventsAsync(Guid? machineId = null, int limit = 50, CancellationToken ct = default)
    {
        var clampedLimit = Math.Clamp(limit, 1, 200);
        var query = db.MachineEvents.AsNoTracking().Include(e => e.Machine).AsQueryable();

        if (machineId.HasValue)
        {
            query = query.Where(e => e.MachineId == machineId.Value);
        }

        var rows = await query
            .OrderByDescending(e => e.Timestamp)
            .Take(clampedLimit)
            .ToListAsync(ct);

        return rows.Select(e => MapToEventDto(e)).ToList();
    }

    public async Task<CommandExecutionResultDto> ExecuteCommandAsync(
        Guid machineId,
        MachineCommandRequest request,
        string username,
        Guid? userId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var machine = await db.Machines.FirstOrDefaultAsync(m => m.Id == machineId, ct);
        if (machine is null)
        {
            return new CommandExecutionResultDto(false, string.Empty, MachineStatus.Idle, "Machine not found.", []);
        }

        var hasUnackCritical = await db.Alarms.AnyAsync(
            a => a.MachineId == machine.Id && a.Severity == AlarmSeverity.Critical && a.Status == AlarmStatus.Active,
            ct);

        var previousStatus = machine.Status;
        var now = DateTimeOffset.UtcNow;

        var targetStatus = ResolveTargetStatus(machine, request);
        var interlocks = new SafetyInterlockContext(
            SafetyDoorClosed: request.CommandType == MachineCommandType.ToggleSafetyDoor
                ? (request.SafetyDoorClosed ?? !machine.SafetyDoorClosed)
                : machine.SafetyDoorClosed,
            EmergencyStopEngaged: request.CommandType == MachineCommandType.ReleaseEmergencyStop
                ? false
                : machine.EmergencyStopEngaged,
            MaintenanceLockoutActive: request.CommandType == MachineCommandType.ExitMaintenance
                ? false
                : machine.MaintenanceLockoutActive,
            TemperatureC: request.CommandType == MachineCommandType.ResetFault
                ? Math.Min(machine.LastTemperatureC, machine.WarningTemperatureC - 5.0)
                : machine.LastTemperatureC,
            CriticalTemperatureC: machine.CriticalTemperatureC,
            PressureBar: request.CommandType == MachineCommandType.ResetFault
                ? Math.Min(machine.LastPressureBar, machine.TargetPressureBar * 0.5)
                : machine.LastPressureBar,
            CriticalPressureBar: machine.CriticalPressureBar,
            VibrationMmS: request.CommandType == MachineCommandType.ResetFault
                ? Math.Min(machine.LastVibrationMmS, 0.5)
                : machine.LastVibrationMmS,
            CriticalVibrationMmS: machine.CriticalVibrationMmS,
            PowerConsumptionKw: machine.LastPowerConsumptionKw,
            CriticalPowerKw: machine.CriticalPowerKw,
            HasUnacknowledgedCriticalAlarm: hasUnackCritical);

        if (targetStatus.HasValue)
        {
            var evaluation = MachineStateMachine.EvaluateTransition(machine.Status, targetStatus.Value, interlocks);
            if (!evaluation.IsAllowed)
            {
                var rejectedEvent = new MachineEvent
                {
                    MachineId = machine.Id,
                    EventType = MachineEventType.CommandRejected,
                    PreviousStatus = machine.Status,
                    NewStatus = machine.Status,
                    Message = $"Command {request.CommandType} rejected: {evaluation.Reason} {string.Join(" ", evaluation.ViolatedInterlocks)}".Trim(),
                    TriggeredBy = username,
                    Timestamp = now
                };
                db.MachineEvents.Add(rejectedEvent);
                await db.SaveChangesAsync(ct);

                await realtime.BroadcastEventAsync(MapToEventDto(rejectedEvent, machine.Code), ct);
                return new CommandExecutionResultDto(false, machine.Code, machine.Status, evaluation.Reason, evaluation.ViolatedInterlocks);
            }

            machine.Status = targetStatus.Value;
        }

        // Apply command side-effects on simulated machine state
        switch (request.CommandType)
        {
            case MachineCommandType.EmergencyStop:
                machine.EmergencyStopEngaged = true;
                machine.LastMotorSpeedRpm = 0;
                machine.LastPressureBar = 0;
                break;
            case MachineCommandType.ReleaseEmergencyStop:
                machine.EmergencyStopEngaged = false;
                break;
            case MachineCommandType.EnterMaintenance:
                machine.MaintenanceLockoutActive = true;
                machine.LastMotorSpeedRpm = 0;
                break;
            case MachineCommandType.ExitMaintenance:
                machine.MaintenanceLockoutActive = false;
                break;
            case MachineCommandType.Start:
                // When MQTT simulator is offline, transition cleanly to Running after Starting
                if (!mqtt.IsConnected)
                {
                    machine.Status = MachineStatus.Running;
                }
                break;
            case MachineCommandType.Stop:
                machine.LastMotorSpeedRpm = 0;
                break;
            case MachineCommandType.ToggleSafetyDoor:
                machine.SafetyDoorClosed = request.SafetyDoorClosed ?? !machine.SafetyDoorClosed;
                if (!machine.SafetyDoorClosed && previousStatus is MachineStatus.Running or MachineStatus.Starting or MachineStatus.Warning)
                {
                    machine.Status = MachineStatus.Fault;
                }
                break;
            case MachineCommandType.UpdateParameters:
                if (request.TargetRpm is > 0 and <= 30000)
                {
                    machine.TargetRpm = request.TargetRpm.Value;
                }
                if (request.TargetPressureBar is >= 0 and <= 500)
                {
                    machine.TargetPressureBar = request.TargetPressureBar.Value;
                }
                break;
        }

        machine.UpdatedAt = now;

        var machineEvent = new MachineEvent
        {
            MachineId = machine.Id,
            EventType = previousStatus != machine.Status ? MachineEventType.StateChanged : MachineEventType.CommandReceived,
            PreviousStatus = previousStatus,
            NewStatus = machine.Status,
            Message = $"Command {request.CommandType} executed by {username}.{(string.IsNullOrWhiteSpace(request.Notes) ? string.Empty : $" Notes: {request.Notes}")}",
            TriggeredBy = username,
            Timestamp = now
        };
        db.MachineEvents.Add(machineEvent);

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = $"Machine.{request.CommandType}",
            EntityType = nameof(Machine),
            EntityId = machine.Code,
            Details = $"Status {previousStatus} -> {machine.Status}",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);

        // Dispatch command over MQTT to simulated equipment
        var mqttCommand = new MachineCommandMqttMessage(
            CommandId: Guid.NewGuid(),
            MachineCode: machine.Code,
            CommandType: request.CommandType,
            RequestedBy: username,
            Timestamp: now,
            TargetRpm: request.TargetRpm,
            TargetPressureBar: request.TargetPressureBar,
            FaultCode: request.FaultCode,
            SafetyDoorClosed: request.SafetyDoorClosed,
            Notes: request.Notes);

        await mqtt.PublishAsync(MqttTopics.Commands(machine.Code), mqttCommand, ct);

        var activeAlarms = await db.Alarms.CountAsync(a => a.MachineId == machine.Id && a.Status != AlarmStatus.Resolved, ct);
        await realtime.BroadcastMachineUpdatedAsync(MapToSummary(machine, activeAlarms), ct);
        await realtime.BroadcastEventAsync(MapToEventDto(machineEvent, machine.Code), ct);

        return new CommandExecutionResultDto(
            true,
            machine.Code,
            machine.Status,
            $"Command {request.CommandType} applied to {machine.Code}.",
            []);
    }

    public async Task<MachineDetailDto?> UpdateParametersAsync(
        Guid machineId,
        UpdateMachineParametersRequest request,
        string username,
        Guid? userId,
        CancellationToken ct = default)
    {
        if (request.TargetRpm is <= 0 or > 30000)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "TargetRpm must be between 1 and 30000.");
        }
        if (request.TargetPressureBar is < 0 or > 500)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "TargetPressureBar must be between 0 and 500.");
        }
        if (request.IdealCycleTimeSeconds is <= 0 or > 3600)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "IdealCycleTimeSeconds must be between 1 and 3600.");
        }

        var machine = await db.Machines.FirstOrDefaultAsync(m => m.Id == machineId, ct);
        if (machine is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        machine.TargetRpm = request.TargetRpm;
        machine.TargetPressureBar = request.TargetPressureBar;
        machine.IdealCycleTimeSeconds = request.IdealCycleTimeSeconds;
        machine.UpdatedAt = now;

        db.MachineEvents.Add(new MachineEvent
        {
            MachineId = machine.Id,
            EventType = MachineEventType.ParametersUpdated,
            PreviousStatus = machine.Status,
            NewStatus = machine.Status,
            Message = $"Operating setpoints updated: RPM={request.TargetRpm:F0}, Pressure={request.TargetPressureBar:F1} bar, IdealCycle={request.IdealCycleTimeSeconds:F1}s.",
            TriggeredBy = username,
            Timestamp = now
        });

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "Machine.UpdateParameters",
            EntityType = nameof(Machine),
            EntityId = machine.Code,
            Details = $"RPM={request.TargetRpm}, Pressure={request.TargetPressureBar}, Cycle={request.IdealCycleTimeSeconds}",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);

        await mqtt.PublishAsync(MqttTopics.Commands(machine.Code), new MachineCommandMqttMessage(
            Guid.NewGuid(),
            machine.Code,
            MachineCommandType.UpdateParameters,
            username,
            now,
            TargetRpm: request.TargetRpm,
            TargetPressureBar: request.TargetPressureBar), ct);

        return MapToDetail(machine);
    }

    public async Task<MachineDetailDto?> UpdateThresholdsAsync(
        Guid machineId,
        UpdateThresholdsRequest request,
        string username,
        Guid? userId,
        CancellationToken ct = default)
    {
        if (request.WarningTemperatureC >= request.CriticalTemperatureC ||
            request.WarningPressureBar >= request.CriticalPressureBar ||
            request.WarningVibrationMmS >= request.CriticalVibrationMmS ||
            request.WarningPowerKw >= request.CriticalPowerKw)
        {
            throw new ArgumentException("All warning thresholds must be strictly lower than their corresponding critical thresholds.");
        }

        var machine = await db.Machines.FirstOrDefaultAsync(m => m.Id == machineId, ct);
        if (machine is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        machine.WarningTemperatureC = request.WarningTemperatureC;
        machine.CriticalTemperatureC = request.CriticalTemperatureC;
        machine.WarningPressureBar = request.WarningPressureBar;
        machine.CriticalPressureBar = request.CriticalPressureBar;
        machine.WarningVibrationMmS = request.WarningVibrationMmS;
        machine.CriticalVibrationMmS = request.CriticalVibrationMmS;
        machine.WarningPowerKw = request.WarningPowerKw;
        machine.CriticalPowerKw = request.CriticalPowerKw;
        machine.UpdatedAt = now;

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "Machine.UpdateThresholds",
            EntityType = nameof(Machine),
            EntityId = machine.Code,
            Details = $"Temp={request.WarningTemperatureC}/{request.CriticalTemperatureC}, Press={request.WarningPressureBar}/{request.CriticalPressureBar}",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);
        return MapToDetail(machine);
    }

    public async Task IngestTelemetryAsync(TelemetryMqttMessage message, CancellationToken ct = default)
    {
        var machine = await db.Machines.FirstOrDefaultAsync(m => m.Code == message.MachineCode, ct);
        if (machine is null)
        {
            logger.LogWarning("Telemetry received for unknown machine code '{MachineCode}'.", message.MachineCode);
            return;
        }

        var telemetry = new MachineTelemetry
        {
            MachineId = machine.Id,
            Timestamp = message.Timestamp,
            TemperatureC = message.TemperatureC,
            PressureBar = message.PressureBar,
            MotorSpeedRpm = message.MotorSpeedRpm,
            VibrationMmS = message.VibrationMmS,
            PowerConsumptionKw = message.PowerConsumptionKw,
            ProductionCount = message.ProductionCount,
            OperatingTimeHours = message.OperatingTimeHours,
            Status = message.Status
        };

        var validation = TelemetryValidator.Validate(telemetry);
        if (!validation.IsValid)
        {
            logger.LogWarning("Rejected invalid telemetry for {MachineCode}: {Errors}",
                message.MachineCode, string.Join("; ", validation.Errors));
            return;
        }

        var deltaUnits = Math.Max(0, message.ProductionCount - machine.TotalProductionCount);

        machine.Status = message.Status;
        machine.SafetyDoorClosed = message.SafetyDoorClosed;
        machine.EmergencyStopEngaged = message.EmergencyStopEngaged;
        machine.MaintenanceLockoutActive = message.MaintenanceLockoutActive;
        machine.LastTemperatureC = message.TemperatureC;
        machine.LastPressureBar = message.PressureBar;
        machine.LastMotorSpeedRpm = message.MotorSpeedRpm;
        machine.LastVibrationMmS = message.VibrationMmS;
        machine.LastPowerConsumptionKw = message.PowerConsumptionKw;
        machine.TotalProductionCount = Math.Max(machine.TotalProductionCount, message.ProductionCount);
        machine.TotalOperatingHours = Math.Max(machine.TotalOperatingHours, message.OperatingTimeHours);
        machine.LastTelemetryAt = message.Timestamp;
        machine.UpdatedAt = DateTimeOffset.UtcNow;

        db.MachineTelemetry.Add(telemetry);

        // Progress active production order assigned to this machine if new units were produced
        if (deltaUnits > 0)
        {
            var activeOrder = await db.ProductionOrders
                .Where(o => o.MachineId == machine.Id && o.Status == ProductionOrderStatus.InProgress)
                .OrderBy(o => o.ScheduledStartAt)
                .FirstOrDefaultAsync(ct);

            if (activeOrder is not null)
            {
                activeOrder.CompletedUnits += (int)Math.Min(int.MaxValue, deltaUnits);
                activeOrder.ActualRunTimeMinutes += Math.Max(0.025, (deltaUnits * machine.IdealCycleTimeSeconds) / 60.0);
                if (activeOrder.CompletedUnits >= activeOrder.TargetQuantity)
                {
                    activeOrder.CompletedUnits = activeOrder.TargetQuantity;
                    activeOrder.Status = ProductionOrderStatus.Completed;
                    activeOrder.CompletedAt = message.Timestamp;
                }
            }
        }

        // Evaluate threshold alarms
        var violations = ThresholdEvaluator.Evaluate(machine, telemetry);
        var openAlarms = await db.Alarms
            .Where(a => a.MachineId == machine.Id && a.Status != AlarmStatus.Resolved)
            .ToListAsync(ct);

        var newlyCreatedAlarms = new List<Alarm>();

        foreach (var violation in violations)
        {
            var existing = openAlarms.FirstOrDefault(a => a.Code == violation.Code);
            if (existing is null)
            {
                var alarm = new Alarm
                {
                    MachineId = machine.Id,
                    Code = violation.Code,
                    ParameterName = violation.ParameterName,
                    Title = violation.Title,
                    Description = violation.Description,
                    Severity = violation.Severity,
                    Status = AlarmStatus.Active,
                    MeasuredValue = violation.MeasuredValue,
                    ThresholdValue = violation.ThresholdValue,
                    TriggeredAt = message.Timestamp
                };
                db.Alarms.Add(alarm);
                openAlarms.Add(alarm);
                newlyCreatedAlarms.Add(alarm);

                db.MachineEvents.Add(new MachineEvent
                {
                    MachineId = machine.Id,
                    EventType = MachineEventType.AlarmRaised,
                    PreviousStatus = machine.Status,
                    NewStatus = machine.Status,
                    Message = $"{violation.Severity} alarm raised: {violation.Description}",
                    TriggeredBy = "ThresholdEvaluator",
                    Timestamp = message.Timestamp
                });
            }
            else
            {
                existing.MeasuredValue = violation.MeasuredValue;
            }
        }

        // Auto-resolve warning alarms whose parameter dropped cleanly below threshold
        var activeViolationParams = violations.Select(v => v.ParameterName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var alarm in openAlarms.Where(a => a.Severity == AlarmSeverity.Warning && !activeViolationParams.Contains(a.ParameterName)))
        {
            alarm.Status = AlarmStatus.Resolved;
            alarm.ResolvedAt = message.Timestamp;
        }

        await db.SaveChangesAsync(ct);

        await realtime.BroadcastTelemetryAsync(MapToTelemetryDto(telemetry, machine.Code), ct);
        var activeCount = openAlarms.Count(a => a.Status != AlarmStatus.Resolved);
        await realtime.BroadcastMachineUpdatedAsync(MapToSummary(machine, activeCount), ct);

        foreach (var alarm in newlyCreatedAlarms)
        {
            await realtime.BroadcastAlarmAsync(new AlarmDto(
                alarm.Id, machine.Id, machine.Code, machine.Name,
                alarm.Code, alarm.ParameterName, alarm.Title, alarm.Description,
                alarm.Severity, alarm.Status, alarm.MeasuredValue, alarm.ThresholdValue,
                alarm.TriggeredAt, alarm.AcknowledgedAt, alarm.AcknowledgedBy, alarm.ResolvedAt), ct);
        }
    }

    public async Task IngestStatusUpdateAsync(StatusMqttMessage message, CancellationToken ct = default)
    {
        var machine = await db.Machines.FirstOrDefaultAsync(m => m.Code == message.MachineCode, ct);
        if (machine is null)
        {
            return;
        }

        machine.Status = message.NewStatus;
        machine.UpdatedAt = DateTimeOffset.UtcNow;

        var machineEvent = new MachineEvent
        {
            MachineId = machine.Id,
            EventType = MachineEventType.StateChanged,
            PreviousStatus = message.PreviousStatus,
            NewStatus = message.NewStatus,
            Message = message.Reason,
            TriggeredBy = message.TriggeredBy ?? "Simulator",
            Timestamp = message.Timestamp
        };
        db.MachineEvents.Add(machineEvent);
        await db.SaveChangesAsync(ct);

        var activeAlarms = await db.Alarms.CountAsync(a => a.MachineId == machine.Id && a.Status != AlarmStatus.Resolved, ct);
        await realtime.BroadcastMachineUpdatedAsync(MapToSummary(machine, activeAlarms), ct);
        await realtime.BroadcastEventAsync(MapToEventDto(machineEvent, machine.Code), ct);
    }

    private static MachineStatus? ResolveTargetStatus(Machine machine, MachineCommandRequest request) =>
        request.CommandType switch
        {
            MachineCommandType.Start => MachineStatus.Starting,
            MachineCommandType.Stop => MachineStatus.Idle,
            MachineCommandType.EmergencyStop => MachineStatus.EmergencyStop,
            MachineCommandType.ReleaseEmergencyStop => MachineStatus.Idle,
            MachineCommandType.ResetFault => MachineStatus.Idle,
            MachineCommandType.EnterMaintenance => MachineStatus.Maintenance,
            MachineCommandType.ExitMaintenance => MachineStatus.Idle,
            MachineCommandType.InjectFault => MachineStatus.Fault,
            _ => null
        };

    public static MachineSummaryDto MapToSummary(Machine m, int activeAlarmCount) => new(
        m.Id, m.Code, m.Name, m.Type, m.Location, m.Status,
        m.SafetyDoorClosed, m.EmergencyStopEngaged, m.MaintenanceLockoutActive,
        m.LastTemperatureC, m.LastPressureBar, m.LastMotorSpeedRpm, m.LastVibrationMmS, m.LastPowerConsumptionKw,
        m.TotalProductionCount, Math.Round(m.TotalOperatingHours, 2), Math.Round(m.HoursUntilNextMaintenance, 1),
        m.IsMaintenanceDue, activeAlarmCount, m.LastTelemetryAt);

    public static MachineDetailDto MapToDetail(Machine m) => new(
        m.Id, m.Code, m.Name, m.Type, m.Location, m.Status,
        m.SafetyDoorClosed, m.EmergencyStopEngaged, m.MaintenanceLockoutActive,
        m.TargetRpm, m.TargetPressureBar, m.IdealCycleTimeSeconds,
        m.WarningTemperatureC, m.CriticalTemperatureC,
        m.WarningPressureBar, m.CriticalPressureBar,
        m.WarningVibrationMmS, m.CriticalVibrationMmS,
        m.WarningPowerKw, m.CriticalPowerKw,
        m.LastTemperatureC, m.LastPressureBar, m.LastMotorSpeedRpm, m.LastVibrationMmS, m.LastPowerConsumptionKw,
        m.TotalProductionCount, Math.Round(m.TotalOperatingHours, 2),
        m.MaintenanceIntervalHours, m.LastMaintenanceHours, Math.Round(m.HoursUntilNextMaintenance, 1),
        m.IsMaintenanceDue, m.LastTelemetryAt);

    public static MachineTelemetryDto MapToTelemetryDto(MachineTelemetry t, string machineCode) => new(
        t.Id, t.MachineId, machineCode, t.Timestamp,
        t.TemperatureC, t.PressureBar, t.MotorSpeedRpm, t.VibrationMmS, t.PowerConsumptionKw,
        t.ProductionCount, t.OperatingTimeHours, t.Status);

    public static MachineEventDto MapToEventDto(MachineEvent e, string? codeOverride = null) => new(
        e.Id, e.MachineId, codeOverride ?? e.Machine?.Code ?? string.Empty,
        e.EventType, e.PreviousStatus, e.NewStatus, e.Message, e.TriggeredBy, e.Timestamp);
}
