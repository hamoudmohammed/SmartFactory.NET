using SmartFactory.Domain.Enums;

namespace SmartFactory.Domain.Entities;

public class Machine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public MachineType Type { get; set; }
    public string Location { get; set; } = string.Empty;
    public MachineStatus Status { get; set; } = MachineStatus.Idle;

    // Safety interlock states (simulated equipment only)
    public bool SafetyDoorClosed { get; set; } = true;
    public bool EmergencyStopEngaged { get; set; }
    public bool MaintenanceLockoutActive { get; set; }

    // Operating setpoints
    public double TargetRpm { get; set; }
    public double TargetPressureBar { get; set; }
    public double IdealCycleTimeSeconds { get; set; } = 15.0;

    // Configurable warning and critical thresholds
    public double WarningTemperatureC { get; set; } = 75.0;
    public double CriticalTemperatureC { get; set; } = 90.0;
    public double WarningPressureBar { get; set; } = 180.0;
    public double CriticalPressureBar { get; set; } = 220.0;
    public double WarningVibrationMmS { get; set; } = 7.5;
    public double CriticalVibrationMmS { get; set; } = 11.5;
    public double WarningPowerKw { get; set; } = 45.0;
    public double CriticalPowerKw { get; set; } = 60.0;

    // Cumulative counters & maintenance tracking
    public double TotalOperatingHours { get; set; }
    public double MaintenanceIntervalHours { get; set; } = 250.0;
    public double LastMaintenanceHours { get; set; }
    public long TotalProductionCount { get; set; }

    // Latest snapshot metrics for fast dashboard queries
    public double LastTemperatureC { get; set; } = 24.0;
    public double LastPressureBar { get; set; }
    public double LastMotorSpeedRpm { get; set; }
    public double LastVibrationMmS { get; set; }
    public double LastPowerConsumptionKw { get; set; }
    public DateTimeOffset? LastTelemetryAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    // Navigation properties
    public ICollection<MachineTelemetry> TelemetryRecords { get; set; } = [];
    public ICollection<MachineEvent> Events { get; set; } = [];
    public ICollection<Alarm> Alarms { get; set; } = [];
    public ICollection<ProductionOrder> ProductionOrders { get; set; } = [];
    public ICollection<MaintenanceRecord> MaintenanceRecords { get; set; } = [];

    public double HoursUntilNextMaintenance =>
        Math.Max(0, (LastMaintenanceHours + MaintenanceIntervalHours) - TotalOperatingHours);

    public bool IsMaintenanceDue => TotalOperatingHours >= (LastMaintenanceHours + MaintenanceIntervalHours);
}
