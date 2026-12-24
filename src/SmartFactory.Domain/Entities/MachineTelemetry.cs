using SmartFactory.Domain.Enums;

namespace SmartFactory.Domain.Entities;

public class MachineTelemetry
{
    public long Id { get; set; }
    public Guid MachineId { get; set; }
    public Machine? Machine { get; set; }

    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public double TemperatureC { get; set; }
    public double PressureBar { get; set; }
    public double MotorSpeedRpm { get; set; }
    public double VibrationMmS { get; set; }
    public double PowerConsumptionKw { get; set; }
    public long ProductionCount { get; set; }
    public double OperatingTimeHours { get; set; }
    public MachineStatus Status { get; set; }
}

public class MachineEvent
{
    public long Id { get; set; }
    public Guid MachineId { get; set; }
    public Machine? Machine { get; set; }

    public MachineEventType EventType { get; set; }
    public MachineStatus? PreviousStatus { get; set; }
    public MachineStatus? NewStatus { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? TriggeredBy { get; set; }
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
}
