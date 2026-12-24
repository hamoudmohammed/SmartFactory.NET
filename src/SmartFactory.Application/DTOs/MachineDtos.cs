using SmartFactory.Domain.Enums;

namespace SmartFactory.Application.DTOs;

public sealed record MachineSummaryDto(
    Guid Id,
    string Code,
    string Name,
    MachineType Type,
    string Location,
    MachineStatus Status,
    bool SafetyDoorClosed,
    bool EmergencyStopEngaged,
    bool MaintenanceLockoutActive,
    double TemperatureC,
    double PressureBar,
    double MotorSpeedRpm,
    double VibrationMmS,
    double PowerConsumptionKw,
    long TotalProductionCount,
    double TotalOperatingHours,
    double HoursUntilNextMaintenance,
    bool IsMaintenanceDue,
    int ActiveAlarmCount,
    DateTimeOffset? LastTelemetryAt);

public sealed record MachineDetailDto(
    Guid Id,
    string Code,
    string Name,
    MachineType Type,
    string Location,
    MachineStatus Status,
    bool SafetyDoorClosed,
    bool EmergencyStopEngaged,
    bool MaintenanceLockoutActive,
    double TargetRpm,
    double TargetPressureBar,
    double IdealCycleTimeSeconds,
    double WarningTemperatureC,
    double CriticalTemperatureC,
    double WarningPressureBar,
    double CriticalPressureBar,
    double WarningVibrationMmS,
    double CriticalVibrationMmS,
    double WarningPowerKw,
    double CriticalPowerKw,
    double TemperatureC,
    double PressureBar,
    double MotorSpeedRpm,
    double VibrationMmS,
    double PowerConsumptionKw,
    long TotalProductionCount,
    double TotalOperatingHours,
    double MaintenanceIntervalHours,
    double LastMaintenanceHours,
    double HoursUntilNextMaintenance,
    bool IsMaintenanceDue,
    DateTimeOffset? LastTelemetryAt);

public sealed record MachineTelemetryDto(
    long Id,
    Guid MachineId,
    string MachineCode,
    DateTimeOffset Timestamp,
    double TemperatureC,
    double PressureBar,
    double MotorSpeedRpm,
    double VibrationMmS,
    double PowerConsumptionKw,
    long ProductionCount,
    double OperatingTimeHours,
    MachineStatus Status);

public sealed record MachineEventDto(
    long Id,
    Guid MachineId,
    string MachineCode,
    MachineEventType EventType,
    MachineStatus? PreviousStatus,
    MachineStatus? NewStatus,
    string Message,
    string? TriggeredBy,
    DateTimeOffset Timestamp);

public sealed record MachineCommandRequest(
    MachineCommandType CommandType,
    double? TargetRpm = null,
    double? TargetPressureBar = null,
    string? FaultCode = null,
    bool? SafetyDoorClosed = null,
    string? Notes = null);

public sealed record UpdateMachineParametersRequest(
    double TargetRpm,
    double TargetPressureBar,
    double IdealCycleTimeSeconds);

public sealed record UpdateThresholdsRequest(
    double WarningTemperatureC,
    double CriticalTemperatureC,
    double WarningPressureBar,
    double CriticalPressureBar,
    double WarningVibrationMmS,
    double CriticalVibrationMmS,
    double WarningPowerKw,
    double CriticalPowerKw);

public sealed record CommandExecutionResultDto(
    bool Succeeded,
    string MachineCode,
    MachineStatus CurrentStatus,
    string Message,
    IReadOnlyList<string> ViolatedInterlocks);
