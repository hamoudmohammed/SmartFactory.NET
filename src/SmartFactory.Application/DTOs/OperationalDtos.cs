using SmartFactory.Domain.Enums;

namespace SmartFactory.Application.DTOs;

public sealed record ProductionOrderDto(
    Guid Id,
    string OrderNumber,
    string ProductName,
    string ProductSku,
    Guid MachineId,
    string MachineCode,
    string MachineName,
    int TargetQuantity,
    int CompletedUnits,
    int RejectedUnits,
    int GoodUnits,
    double ProgressPercentage,
    double IdealCycleTimeSeconds,
    double ActualCycleTimeSeconds,
    double PlannedProductionTimeMinutes,
    double ActualRunTimeMinutes,
    double AvailabilityPercent,
    double PerformancePercent,
    double QualityPercent,
    double OeePercent,
    ProductionOrderStatus Status,
    DateTimeOffset ScheduledStartAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt);

public sealed record CreateProductionOrderRequest(
    string OrderNumber,
    string ProductName,
    string ProductSku,
    Guid MachineId,
    int TargetQuantity,
    double IdealCycleTimeSeconds,
    double PlannedProductionTimeMinutes,
    DateTimeOffset? ScheduledStartAt = null);

public sealed record RecordProductionBatchRequest(
    int UnitsProduced,
    int UnitsRejected,
    double RunTimeMinutesDelta,
    double EnergyConsumedKwh);

public sealed record AlarmDto(
    Guid Id,
    Guid MachineId,
    string MachineCode,
    string MachineName,
    string Code,
    string ParameterName,
    string Title,
    string Description,
    AlarmSeverity Severity,
    AlarmStatus Status,
    double MeasuredValue,
    double ThresholdValue,
    DateTimeOffset TriggeredAt,
    DateTimeOffset? AcknowledgedAt,
    string? AcknowledgedBy,
    DateTimeOffset? ResolvedAt);

public sealed record SimulateFaultRequest(
    string FaultCode,
    string? Description = null);

public sealed record MaintenanceRecordDto(
    Guid Id,
    Guid MachineId,
    string MachineCode,
    string MachineName,
    MaintenanceType Type,
    MaintenanceStatus Status,
    string Title,
    string Description,
    string TechnicianName,
    double MachineHoursAtService,
    double? NextDueAtHours,
    DateTimeOffset ScheduledDate,
    DateTimeOffset? CompletedDate,
    string? Notes);

public sealed record CreateMaintenanceRecordRequest(
    Guid MachineId,
    MaintenanceType Type,
    string Title,
    string Description,
    string TechnicianName,
    DateTimeOffset ScheduledDate,
    string? Notes = null);

public sealed record CompleteMaintenanceRequest(
    string TechnicianName,
    string? Notes = null);

public sealed record RuleAnomalyAlertDto(
    string MachineCode,
    string RuleCode,
    string Title,
    string Explanation,
    AlarmSeverity Severity,
    DateTimeOffset DetectedAt);

public sealed record DashboardOverviewDto(
    int TotalMachines,
    int RunningMachines,
    int StoppedMachines,
    int WarningMachines,
    int FaultedMachines,
    int ActiveAlarms,
    int CriticalAlarms,
    long TotalProductionOutput,
    double TotalPowerConsumptionKw,
    double AverageOeePercent,
    double AverageAvailabilityPercent,
    double AveragePerformancePercent,
    double AverageQualityPercent,
    int MaintenanceDueCount,
    bool MqttConnected,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<MachineSummaryDto> Machines,
    IReadOnlyList<MachineEventDto> RecentEvents);

public sealed record MachineAnalyticsItemDto(
    Guid MachineId,
    string MachineCode,
    string MachineName,
    MachineType MachineType,
    double OeePercent,
    double AvailabilityPercent,
    double PerformancePercent,
    double QualityPercent,
    double AveragePowerKw,
    double AverageTemperatureC,
    long TotalUnitsProduced,
    int TotalAlarms,
    double OperatingHours);

public sealed record AnalyticsSummaryDto(
    double FactoryOeePercent,
    double FactoryAvailabilityPercent,
    double FactoryPerformancePercent,
    double FactoryQualityPercent,
    double TotalEstimatedEnergyKwh,
    long TotalCompletedUnits,
    long TotalRejectedUnits,
    int TotalAlarmsLast24Hours,
    IReadOnlyList<MachineAnalyticsItemDto> MachineBreakdown,
    IReadOnlyList<RuleAnomalyAlertDto> ActiveRuleAnomalies);

public sealed record AuditLogDto(
    long Id,
    string Username,
    string Action,
    string EntityType,
    string EntityId,
    string? Details,
    DateTimeOffset Timestamp);

public sealed record LoginRequest(string Username, string Password);

public sealed record LoginResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    UserDto User);

public sealed record UserDto(
    Guid Id,
    string Username,
    string FullName,
    string Email,
    UserRole Role,
    bool IsActive,
    DateTimeOffset? LastLoginAt);

public sealed record RegisterUserRequest(
    string Username,
    string FullName,
    string Email,
    string Password,
    UserRole Role);
