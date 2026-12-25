using Microsoft.EntityFrameworkCore;
using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Application.DTOs;
using SmartFactory.Application.Interfaces;
using SmartFactory.Application.Services;
using SmartFactory.Domain.Entities;
using SmartFactory.Domain.Enums;
using SmartFactory.Domain.Services;
using SmartFactory.Infrastructure.Persistence;
using SmartFactory.Infrastructure.Security;

namespace SmartFactory.Infrastructure.Services;

public sealed class ProductionService(SmartFactoryDbContext db) : IProductionService
{
    public async Task<IReadOnlyList<ProductionOrderDto>> GetOrdersAsync(ProductionOrderStatus? status = null, CancellationToken ct = default)
    {
        var query = db.ProductionOrders.AsNoTracking().Include(o => o.Machine).AsQueryable();
        if (status.HasValue)
        {
            query = query.Where(o => o.Status == status.Value);
        }

        var orders = await query.OrderByDescending(o => o.CreatedAt).ToListAsync(ct);
        return orders.Select(MapOrder).ToList();
    }

    public async Task<ProductionOrderDto?> GetOrderByIdAsync(Guid orderId, CancellationToken ct = default)
    {
        var order = await db.ProductionOrders.AsNoTracking()
            .Include(o => o.Machine)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct);

        return order is null ? null : MapOrder(order);
    }

    public async Task<ProductionOrderDto> CreateOrderAsync(
        CreateProductionOrderRequest request,
        string username,
        Guid? userId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.OrderNumber))
            throw new ArgumentException("OrderNumber is required.");
        if (string.IsNullOrWhiteSpace(request.ProductName))
            throw new ArgumentException("ProductName is required.");
        if (request.TargetQuantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "TargetQuantity must be greater than zero.");
        if (request.IdealCycleTimeSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "IdealCycleTimeSeconds must be greater than zero.");

        var machine = await db.Machines.FirstOrDefaultAsync(m => m.Id == request.MachineId, ct)
            ?? throw new KeyNotFoundException($"Machine {request.MachineId} not found.");

        if (await db.ProductionOrders.AnyAsync(o => o.OrderNumber == request.OrderNumber, ct))
        {
            throw new InvalidOperationException($"Production order '{request.OrderNumber}' already exists.");
        }

        var now = DateTimeOffset.UtcNow;
        var order = new ProductionOrder
        {
            OrderNumber = request.OrderNumber.Trim(),
            ProductName = request.ProductName.Trim(),
            ProductSku = string.IsNullOrWhiteSpace(request.ProductSku) ? "SKU-GEN-001" : request.ProductSku.Trim(),
            MachineId = machine.Id,
            Machine = machine,
            TargetQuantity = request.TargetQuantity,
            IdealCycleTimeSeconds = request.IdealCycleTimeSeconds,
            PlannedProductionTimeMinutes = Math.Max(1, request.PlannedProductionTimeMinutes),
            Status = ProductionOrderStatus.Scheduled,
            ScheduledStartAt = request.ScheduledStartAt ?? now,
            CreatedAt = now
        };

        db.ProductionOrders.Add(order);
        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "ProductionOrder.Create",
            EntityType = nameof(ProductionOrder),
            EntityId = order.OrderNumber,
            Details = $"Assigned to {machine.Code}, Target={order.TargetQuantity} units",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);
        return MapOrder(order);
    }

    public async Task<ProductionOrderDto?> UpdateOrderStatusAsync(
        Guid orderId,
        ProductionOrderStatus newStatus,
        string username,
        Guid? userId,
        CancellationToken ct = default)
    {
        var order = await db.ProductionOrders.Include(o => o.Machine).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var previous = order.Status;
        order.Status = newStatus;

        if (newStatus == ProductionOrderStatus.InProgress && order.StartedAt is null)
        {
            order.StartedAt = now;
        }
        else if (newStatus == ProductionOrderStatus.Completed)
        {
            order.CompletedAt = now;
        }

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "ProductionOrder.StatusChanged",
            EntityType = nameof(ProductionOrder),
            EntityId = order.OrderNumber,
            Details = $"{previous} -> {newStatus}",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);
        return MapOrder(order);
    }

    public async Task<ProductionOrderDto?> RecordProductionBatchAsync(
        Guid orderId,
        RecordProductionBatchRequest request,
        string username,
        Guid? userId,
        CancellationToken ct = default)
    {
        if (request.UnitsProduced < 0 || request.UnitsRejected < 0 || request.UnitsRejected > request.UnitsProduced)
        {
            throw new ArgumentException("UnitsProduced and UnitsRejected must be non-negative and rejected cannot exceed produced.");
        }

        var order = await db.ProductionOrders.Include(o => o.Machine).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        if (order.Status == ProductionOrderStatus.Scheduled)
        {
            order.Status = ProductionOrderStatus.InProgress;
            order.StartedAt ??= now;
        }

        order.CompletedUnits += request.UnitsProduced;
        order.RejectedUnits += request.UnitsRejected;
        order.ActualRunTimeMinutes += Math.Max(0, request.RunTimeMinutesDelta);

        var cycleTime = request.UnitsProduced > 0 && request.RunTimeMinutesDelta > 0
            ? Math.Round((request.RunTimeMinutesDelta * 60.0) / request.UnitsProduced, 2)
            : order.IdealCycleTimeSeconds;

        db.ProductionRecords.Add(new ProductionRecord
        {
            ProductionOrderId = order.Id,
            MachineId = order.MachineId,
            UnitsProduced = request.UnitsProduced,
            UnitsRejected = request.UnitsRejected,
            CycleTimeSeconds = cycleTime,
            EnergyConsumedKwh = Math.Max(0, request.EnergyConsumedKwh),
            RecordedAt = now
        });

        if (order.CompletedUnits >= order.TargetQuantity)
        {
            order.Status = ProductionOrderStatus.Completed;
            order.CompletedAt = now;
        }

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "ProductionOrder.RecordBatch",
            EntityType = nameof(ProductionOrder),
            EntityId = order.OrderNumber,
            Details = $"+{request.UnitsProduced} units ({request.UnitsRejected} rejected)",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);
        return MapOrder(order);
    }

    public static ProductionOrderDto MapOrder(ProductionOrder o)
    {
        var oee = OeeCalculator.Calculate(
            o.PlannedProductionTimeMinutes,
            o.ActualRunTimeMinutes,
            o.IdealCycleTimeSeconds,
            o.CompletedUnits,
            o.RejectedUnits);

        return new ProductionOrderDto(
            o.Id, o.OrderNumber, o.ProductName, o.ProductSku,
            o.MachineId, o.Machine?.Code ?? string.Empty, o.Machine?.Name ?? string.Empty,
            o.TargetQuantity, o.CompletedUnits, o.RejectedUnits, o.GoodUnits,
            o.ProgressPercentage, o.IdealCycleTimeSeconds, o.ActualCycleTimeSeconds,
            o.PlannedProductionTimeMinutes, Math.Round(o.ActualRunTimeMinutes, 2),
            oee.AvailabilityPercent, oee.PerformancePercent, oee.QualityPercent, oee.OeePercent,
            o.Status, o.ScheduledStartAt, o.StartedAt, o.CompletedAt);
    }
}

public sealed class AlarmService(
    SmartFactoryDbContext db,
    IMqttCommunicationService mqtt,
    IRealtimeNotificationService realtime) : IAlarmService
{
    public async Task<IReadOnlyList<AlarmDto>> GetAlarmsAsync(
        AlarmStatus? status = null,
        Guid? machineId = null,
        int limit = 100,
        CancellationToken ct = default)
    {
        var query = db.Alarms.AsNoTracking().Include(a => a.Machine).AsQueryable();

        if (status.HasValue)
        {
            query = query.Where(a => a.Status == status.Value);
        }
        if (machineId.HasValue)
        {
            query = query.Where(a => a.MachineId == machineId.Value);
        }

        var rows = await query
            .OrderByDescending(a => a.TriggeredAt)
            .Take(Math.Clamp(limit, 1, 300))
            .ToListAsync(ct);

        return rows.Select(MapAlarm).ToList();
    }

    public async Task<AlarmDto?> AcknowledgeAsync(Guid alarmId, string username, Guid? userId, CancellationToken ct = default)
    {
        var alarm = await db.Alarms.Include(a => a.Machine).FirstOrDefaultAsync(a => a.Id == alarmId, ct);
        if (alarm is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        alarm.Status = AlarmStatus.Acknowledged;
        alarm.AcknowledgedAt = now;
        alarm.AcknowledgedBy = username;

        db.MachineEvents.Add(new MachineEvent
        {
            MachineId = alarm.MachineId,
            EventType = MachineEventType.AlarmAcknowledged,
            Message = $"Alarm {alarm.Code} ({alarm.Title}) acknowledged by {username}.",
            TriggeredBy = username,
            Timestamp = now
        });

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "Alarm.Acknowledge",
            EntityType = nameof(Alarm),
            EntityId = alarm.Id.ToString(),
            Details = $"{alarm.Machine?.Code}: {alarm.Code}",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);
        var dto = MapAlarm(alarm);
        await realtime.BroadcastAlarmAsync(dto, ct);
        return dto;
    }

    public async Task<AlarmDto?> ResolveAsync(Guid alarmId, string username, Guid? userId, CancellationToken ct = default)
    {
        var alarm = await db.Alarms.Include(a => a.Machine).FirstOrDefaultAsync(a => a.Id == alarmId, ct);
        if (alarm is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        alarm.Status = AlarmStatus.Resolved;
        alarm.ResolvedAt = now;
        alarm.AcknowledgedAt ??= now;
        alarm.AcknowledgedBy ??= username;

        db.MachineEvents.Add(new MachineEvent
        {
            MachineId = alarm.MachineId,
            EventType = MachineEventType.AlarmResolved,
            Message = $"Alarm {alarm.Code} resolved by {username}.",
            TriggeredBy = username,
            Timestamp = now
        });

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "Alarm.Resolve",
            EntityType = nameof(Alarm),
            EntityId = alarm.Id.ToString(),
            Details = $"{alarm.Machine?.Code}: {alarm.Code}",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);
        var dto = MapAlarm(alarm);
        await realtime.BroadcastAlarmAsync(dto, ct);
        return dto;
    }

    public async Task<AlarmDto> SimulateFaultAsync(Guid machineId, SimulateFaultRequest request, string username, Guid? userId, CancellationToken ct = default)
    {
        var machine = await db.Machines.FirstOrDefaultAsync(m => m.Id == machineId, ct)
            ?? throw new KeyNotFoundException($"Machine {machineId} not found.");

        var now = DateTimeOffset.UtcNow;
        var faultCode = string.IsNullOrWhiteSpace(request.FaultCode) ? "OVERHEAT" : request.FaultCode.Trim().ToUpperInvariant();
        var previousStatus = machine.Status;
        machine.Status = MachineStatus.Fault;
        machine.UpdatedAt = now;

        var alarm = new Alarm
        {
            MachineId = machine.Id,
            Machine = machine,
            Code = $"FAULT_{faultCode}",
            ParameterName = faultCode switch
            {
                "OVERPRESSURE" => "PressureBar",
                "VIBRATION_SPIKE" => "VibrationMmS",
                "POWER_SURGE" => "PowerConsumptionKw",
                _ => "TemperatureC"
            },
            Title = $"Simulated Fault: {faultCode}",
            Description = string.IsNullOrWhiteSpace(request.Description)
                ? $"Operator-triggered simulated fault '{faultCode}' on {machine.Code}."
                : request.Description.Trim(),
            Severity = AlarmSeverity.Critical,
            Status = AlarmStatus.Active,
            MeasuredValue = faultCode switch
            {
                "OVERPRESSURE" => machine.CriticalPressureBar + 12.0,
                "VIBRATION_SPIKE" => machine.CriticalVibrationMmS + 2.5,
                "POWER_SURGE" => machine.CriticalPowerKw + 8.0,
                _ => machine.CriticalTemperatureC + 6.5
            },
            ThresholdValue = faultCode switch
            {
                "OVERPRESSURE" => machine.CriticalPressureBar,
                "VIBRATION_SPIKE" => machine.CriticalVibrationMmS,
                "POWER_SURGE" => machine.CriticalPowerKw,
                _ => machine.CriticalTemperatureC
            },
            TriggeredAt = now
        };

        db.Alarms.Add(alarm);
        var machineEvent = new MachineEvent
        {
            MachineId = machine.Id,
            EventType = MachineEventType.FaultInjected,
            PreviousStatus = previousStatus,
            NewStatus = MachineStatus.Fault,
            Message = alarm.Description,
            TriggeredBy = username,
            Timestamp = now
        };
        db.MachineEvents.Add(machineEvent);

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "Alarm.SimulateFault",
            EntityType = nameof(Machine),
            EntityId = machine.Code,
            Details = $"FaultCode={faultCode}",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);

        await mqtt.PublishAsync(MqttTopics.Commands(machine.Code), new MachineCommandMqttMessage(
            Guid.NewGuid(), machine.Code, MachineCommandType.InjectFault, username, now, FaultCode: faultCode), ct);

        var dto = MapAlarm(alarm);
        await realtime.BroadcastAlarmAsync(dto, ct);
        var activeAlarms = await db.Alarms.CountAsync(a => a.MachineId == machine.Id && a.Status != AlarmStatus.Resolved, ct);
        await realtime.BroadcastMachineUpdatedAsync(MachineService.MapToSummary(machine, activeAlarms), ct);
        await realtime.BroadcastEventAsync(MachineService.MapToEventDto(machineEvent, machine.Code), ct);

        return dto;
    }

    private static AlarmDto MapAlarm(Alarm a) => new(
        a.Id, a.MachineId, a.Machine?.Code ?? string.Empty, a.Machine?.Name ?? string.Empty,
        a.Code, a.ParameterName, a.Title, a.Description,
        a.Severity, a.Status, a.MeasuredValue, a.ThresholdValue,
        a.TriggeredAt, a.AcknowledgedAt, a.AcknowledgedBy, a.ResolvedAt);
}

public sealed class MaintenanceService(SmartFactoryDbContext db) : IMaintenanceService
{
    public async Task<IReadOnlyList<MaintenanceRecordDto>> GetRecordsAsync(
        Guid? machineId = null,
        MaintenanceStatus? status = null,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var query = db.MaintenanceRecords.AsNoTracking().Include(r => r.Machine).AsQueryable();

        if (machineId.HasValue)
        {
            query = query.Where(r => r.MachineId == machineId.Value);
        }
        if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        var rows = await query.OrderBy(r => r.ScheduledDate).ToListAsync(ct);

        return rows.Select(r =>
        {
            var effectiveStatus = r.Status == MaintenanceStatus.Scheduled && r.ScheduledDate < now
                ? MaintenanceStatus.Overdue
                : r.Status;

            return new MaintenanceRecordDto(
                r.Id, r.MachineId, r.Machine?.Code ?? string.Empty, r.Machine?.Name ?? string.Empty,
                r.Type, effectiveStatus, r.Title, r.Description, r.TechnicianName,
                r.MachineHoursAtService, r.NextDueAtHours, r.ScheduledDate, r.CompletedDate, r.Notes);
        }).ToList();
    }

    public async Task<MaintenanceRecordDto> ScheduleAsync(
        CreateMaintenanceRecordRequest request,
        string username,
        Guid? userId,
        CancellationToken ct = default)
    {
        var machine = await db.Machines.FirstOrDefaultAsync(m => m.Id == request.MachineId, ct)
            ?? throw new KeyNotFoundException($"Machine {request.MachineId} not found.");

        var now = DateTimeOffset.UtcNow;
        var record = new MaintenanceRecord
        {
            MachineId = machine.Id,
            Machine = machine,
            Type = request.Type,
            Status = request.ScheduledDate < now ? MaintenanceStatus.Overdue : MaintenanceStatus.Scheduled,
            Title = request.Title.Trim(),
            Description = request.Description.Trim(),
            TechnicianName = request.TechnicianName.Trim(),
            MachineHoursAtService = Math.Round(machine.TotalOperatingHours, 2),
            NextDueAtHours = Math.Round(machine.TotalOperatingHours + machine.MaintenanceIntervalHours, 1),
            ScheduledDate = request.ScheduledDate,
            Notes = request.Notes
        };

        db.MaintenanceRecords.Add(record);
        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "Maintenance.Schedule",
            EntityType = nameof(MaintenanceRecord),
            EntityId = record.Id.ToString(),
            Details = $"{machine.Code}: {record.Title}",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);

        return new MaintenanceRecordDto(
            record.Id, record.MachineId, machine.Code, machine.Name,
            record.Type, record.Status, record.Title, record.Description, record.TechnicianName,
            record.MachineHoursAtService, record.NextDueAtHours, record.ScheduledDate, record.CompletedDate, record.Notes);
    }

    public async Task<MaintenanceRecordDto?> CompleteAsync(
        Guid recordId,
        CompleteMaintenanceRequest request,
        string username,
        Guid? userId,
        CancellationToken ct = default)
    {
        var record = await db.MaintenanceRecords.Include(r => r.Machine).FirstOrDefaultAsync(r => r.Id == recordId, ct);
        if (record is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        record.Status = MaintenanceStatus.Completed;
        record.CompletedDate = now;
        if (!string.IsNullOrWhiteSpace(request.TechnicianName))
        {
            record.TechnicianName = request.TechnicianName.Trim();
        }
        record.Notes = request.Notes ?? record.Notes;

        if (record.Machine is not null)
        {
            record.MachineHoursAtService = Math.Round(record.Machine.TotalOperatingHours, 2);
            record.Machine.LastMaintenanceHours = record.Machine.TotalOperatingHours;
            record.NextDueAtHours = Math.Round(record.Machine.TotalOperatingHours + record.Machine.MaintenanceIntervalHours, 1);

            db.MachineEvents.Add(new MachineEvent
            {
                MachineId = record.MachineId,
                EventType = MachineEventType.MaintenanceLogged,
                Message = $"Maintenance '{record.Title}' completed by {record.TechnicianName}.",
                TriggeredBy = username,
                Timestamp = now
            });
        }

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = "Maintenance.Complete",
            EntityType = nameof(MaintenanceRecord),
            EntityId = record.Id.ToString(),
            Details = $"{record.Machine?.Code}: {record.Title}",
            Timestamp = now
        });

        await db.SaveChangesAsync(ct);

        return new MaintenanceRecordDto(
            record.Id, record.MachineId, record.Machine?.Code ?? string.Empty, record.Machine?.Name ?? string.Empty,
            record.Type, record.Status, record.Title, record.Description, record.TechnicianName,
            record.MachineHoursAtService, record.NextDueAtHours, record.ScheduledDate, record.CompletedDate, record.Notes);
    }

    public async Task<IReadOnlyList<RuleAnomalyAlertDto>> GetRuleAnomaliesAsync(CancellationToken ct = default)
    {
        var machines = await db.Machines.AsNoTracking().ToListAsync(ct);
        var alerts = new List<RuleAnomalyAlertDto>();

        foreach (var machine in machines)
        {
            var recent = await db.MachineTelemetry.AsNoTracking()
                .Where(t => t.MachineId == machine.Id)
                .OrderByDescending(t => t.Timestamp)
                .Take(10)
                .ToListAsync(ct);

            recent.Reverse();
            alerts.AddRange(RuleBasedAnomalyDetector.Analyze(machine, recent));
        }

        return alerts.OrderByDescending(a => a.DetectedAt).ToList();
    }
}

public sealed class DashboardService(
    SmartFactoryDbContext db,
    IMqttCommunicationService mqtt,
    IMaintenanceService maintenanceService) : IDashboardService
{
    public async Task<DashboardOverviewDto> GetOverviewAsync(CancellationToken ct = default)
    {
        var machines = await db.Machines.AsNoTracking().OrderBy(m => m.Code).ToListAsync(ct);
        var openAlarms = await db.Alarms.AsNoTracking().Where(a => a.Status != AlarmStatus.Resolved).ToListAsync(ct);
        var orders = await db.ProductionOrders.AsNoTracking().Where(o => o.ActualRunTimeMinutes > 0).ToListAsync(ct);
        var events = await db.MachineEvents.AsNoTracking()
            .Include(e => e.Machine)
            .OrderByDescending(e => e.Timestamp)
            .Take(20)
            .ToListAsync(ct);

        var alarmCounts = openAlarms.GroupBy(a => a.MachineId).ToDictionary(g => g.Key, g => g.Count());
        var machineDtos = machines.Select(m => MachineService.MapToSummary(m, alarmCounts.GetValueOrDefault(m.Id))).ToList();

        var oeeList = orders.Select(o => OeeCalculator.Calculate(
            o.PlannedProductionTimeMinutes, o.ActualRunTimeMinutes, o.IdealCycleTimeSeconds, o.CompletedUnits, o.RejectedUnits)).ToList();

        var avgAvailability = oeeList.Count > 0 ? Math.Round(oeeList.Average(x => x.AvailabilityPercent), 2) : 0;
        var avgPerformance = oeeList.Count > 0 ? Math.Round(oeeList.Average(x => x.PerformancePercent), 2) : 0;
        var avgQuality = oeeList.Count > 0 ? Math.Round(oeeList.Average(x => x.QualityPercent), 2) : 0;
        var avgOee = oeeList.Count > 0 ? Math.Round(oeeList.Average(x => x.OeePercent), 2) : 0;

        return new DashboardOverviewDto(
            TotalMachines: machines.Count,
            RunningMachines: machines.Count(m => m.Status is MachineStatus.Running or MachineStatus.Starting or MachineStatus.Warning),
            StoppedMachines: machines.Count(m => m.Status is MachineStatus.Idle or MachineStatus.Maintenance or MachineStatus.EmergencyStop or MachineStatus.Fault),
            WarningMachines: machines.Count(m => m.Status == MachineStatus.Warning),
            FaultedMachines: machines.Count(m => m.Status is MachineStatus.Fault or MachineStatus.EmergencyStop),
            ActiveAlarms: openAlarms.Count,
            CriticalAlarms: openAlarms.Count(a => a.Severity == AlarmSeverity.Critical),
            TotalProductionOutput: machines.Sum(m => m.TotalProductionCount),
            TotalPowerConsumptionKw: Math.Round(machines.Sum(m => m.LastPowerConsumptionKw), 2),
            AverageOeePercent: avgOee,
            AverageAvailabilityPercent: avgAvailability,
            AveragePerformancePercent: avgPerformance,
            AverageQualityPercent: avgQuality,
            MaintenanceDueCount: machines.Count(m => m.IsMaintenanceDue),
            MqttConnected: mqtt.IsConnected,
            GeneratedAt: DateTimeOffset.UtcNow,
            Machines: machineDtos,
            RecentEvents: events.Select(e => MachineService.MapToEventDto(e)).ToList());
    }

    public async Task<AnalyticsSummaryDto> GetAnalyticsAsync(CancellationToken ct = default)
    {
        var machines = await db.Machines.AsNoTracking().OrderBy(m => m.Code).ToListAsync(ct);
        var orders = await db.ProductionOrders.AsNoTracking().ToListAsync(ct);
        var cutoff = DateTimeOffset.UtcNow.AddHours(-24);
        var alarms = await db.Alarms.AsNoTracking().ToListAsync(ct);
        var recentAlarmsCount = alarms.Count(a => a.TriggeredAt >= cutoff);

        var breakdown = new List<MachineAnalyticsItemDto>(machines.Count);
        foreach (var machine in machines)
        {
            var machineOrders = orders.Where(o => o.MachineId == machine.Id && o.ActualRunTimeMinutes > 0).ToList();
            var oeeMetrics = machineOrders.Count > 0
                ? OeeCalculator.Calculate(
                    machineOrders.Sum(o => o.PlannedProductionTimeMinutes),
                    machineOrders.Sum(o => o.ActualRunTimeMinutes),
                    machineOrders.Average(o => o.IdealCycleTimeSeconds),
                    machineOrders.Sum(o => o.CompletedUnits),
                    machineOrders.Sum(o => o.RejectedUnits))
                : new OeeMetrics(0, 0, 0, 0);

            var recentTelemetry = await db.MachineTelemetry.AsNoTracking()
                .Where(t => t.MachineId == machine.Id)
                .OrderByDescending(t => t.Timestamp)
                .Take(50)
                .ToListAsync(ct);

            var avgPower = recentTelemetry.Count > 0 ? Math.Round(recentTelemetry.Average(t => t.PowerConsumptionKw), 2) : machine.LastPowerConsumptionKw;
            var avgTemp = recentTelemetry.Count > 0 ? Math.Round(recentTelemetry.Average(t => t.TemperatureC), 2) : machine.LastTemperatureC;

            breakdown.Add(new MachineAnalyticsItemDto(
                machine.Id, machine.Code, machine.Name, machine.Type,
                oeeMetrics.OeePercent, oeeMetrics.AvailabilityPercent, oeeMetrics.PerformancePercent, oeeMetrics.QualityPercent,
                avgPower, avgTemp, machine.TotalProductionCount,
                alarms.Count(a => a.MachineId == machine.Id),
                Math.Round(machine.TotalOperatingHours, 2)));
        }

        var activeMetrics = breakdown.Where(b => b.OeePercent > 0).ToList();
        var anomalies = await maintenanceService.GetRuleAnomaliesAsync(ct);

        return new AnalyticsSummaryDto(
            FactoryOeePercent: activeMetrics.Count > 0 ? Math.Round(activeMetrics.Average(x => x.OeePercent), 2) : 0,
            FactoryAvailabilityPercent: activeMetrics.Count > 0 ? Math.Round(activeMetrics.Average(x => x.AvailabilityPercent), 2) : 0,
            FactoryPerformancePercent: activeMetrics.Count > 0 ? Math.Round(activeMetrics.Average(x => x.PerformancePercent), 2) : 0,
            FactoryQualityPercent: activeMetrics.Count > 0 ? Math.Round(activeMetrics.Average(x => x.QualityPercent), 2) : 0,
            TotalEstimatedEnergyKwh: Math.Round(breakdown.Sum(x => x.AveragePowerKw * 8.0), 1),
            TotalCompletedUnits: orders.Sum(o => (long)o.CompletedUnits),
            TotalRejectedUnits: orders.Sum(o => (long)o.RejectedUnits),
            TotalAlarmsLast24Hours: recentAlarmsCount,
            MachineBreakdown: breakdown,
            ActiveRuleAnomalies: anomalies);
    }

    public async Task<IReadOnlyList<AuditLogDto>> GetAuditLogsAsync(int limit = 100, CancellationToken ct = default)
    {
        var logs = await db.AuditLogs.AsNoTracking()
            .OrderByDescending(a => a.Timestamp)
            .Take(Math.Clamp(limit, 1, 300))
            .ToListAsync(ct);

        return logs.Select(a => new AuditLogDto(a.Id, a.Username, a.Action, a.EntityType, a.EntityId, a.Details, a.Timestamp)).ToList();
    }
}

public sealed class AuthService(SmartFactoryDbContext db, JwtTokenGenerator tokenGenerator) : IAuthService
{
    public async Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return null;
        }

        var normalized = request.Username.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == normalized && u.IsActive, ct);
        if (user is null || !PasswordHasher.Verify(request.Password, user.PasswordHash))
        {
            return null;
        }

        user.LastLoginAt = DateTimeOffset.UtcNow;
        db.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            Username = user.Username,
            Action = "Auth.Login",
            EntityType = nameof(User),
            EntityId = user.Id.ToString(),
            Details = $"Role={user.Role}",
            Timestamp = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);

        var (token, expiresAt) = tokenGenerator.Generate(user);
        return new LoginResponse(token, expiresAt, MapUser(user));
    }

    public async Task<IReadOnlyList<UserDto>> GetUsersAsync(CancellationToken ct = default)
    {
        var users = await db.Users.AsNoTracking().OrderBy(u => u.Username).ToListAsync(ct);
        return users.Select(MapUser).ToList();
    }

    public async Task<UserDto> RegisterUserAsync(
        RegisterUserRequest request,
        string createdBy,
        Guid? createdByUserId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length < 3)
            throw new ArgumentException("Username must be at least 3 characters.");
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            throw new ArgumentException("Password must be at least 8 characters.");
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
            throw new ArgumentException("A valid email address is required.");

        var normalizedUsername = request.Username.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Username.ToLower() == normalizedUsername || u.Email.ToLower() == request.Email.Trim().ToLower(), ct))
        {
            throw new InvalidOperationException("A user with this username or email already exists.");
        }

        var user = new User
        {
            Username = request.Username.Trim(),
            FullName = request.FullName.Trim(),
            Email = request.Email.Trim(),
            PasswordHash = PasswordHasher.Hash(request.Password),
            Role = request.Role,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Users.Add(user);
        db.AuditLogs.Add(new AuditLog
        {
            UserId = createdByUserId,
            Username = createdBy,
            Action = "User.Register",
            EntityType = nameof(User),
            EntityId = user.Username,
            Details = $"Role={user.Role}",
            Timestamp = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(ct);
        return MapUser(user);
    }

    private static UserDto MapUser(User u) => new(u.Id, u.Username, u.FullName, u.Email, u.Role, u.IsActive, u.LastLoginAt);
}
