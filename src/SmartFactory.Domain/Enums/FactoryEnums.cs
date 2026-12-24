namespace SmartFactory.Domain.Enums;

public enum MachineType
{
    CncMilling = 1,
    LaserCutting = 2,
    HydraulicPress = 3,
    ConveyorBelt = 4,
    RoboticArm = 5,
    PackagingMachine = 6
}

public enum MachineStatus
{
    Idle = 0,
    Starting = 1,
    Running = 2,
    Warning = 3,
    Fault = 4,
    Maintenance = 5,
    EmergencyStop = 6
}

public enum MachineCommandType
{
    Start = 1,
    Stop = 2,
    EmergencyStop = 3,
    ReleaseEmergencyStop = 4,
    ResetFault = 5,
    EnterMaintenance = 6,
    ExitMaintenance = 7,
    UpdateParameters = 8,
    InjectFault = 9,
    ToggleSafetyDoor = 10
}

public enum AlarmSeverity
{
    Warning = 1,
    Critical = 2
}

public enum AlarmStatus
{
    Active = 1,
    Acknowledged = 2,
    Resolved = 3
}

public enum ProductionOrderStatus
{
    Scheduled = 1,
    InProgress = 2,
    Paused = 3,
    Completed = 4,
    Cancelled = 5
}

public enum MaintenanceType
{
    Preventive = 1,
    Corrective = 2,
    Inspection = 3,
    Calibration = 4
}

public enum MaintenanceStatus
{
    Scheduled = 1,
    InProgress = 2,
    Completed = 3,
    Overdue = 4
}

public enum UserRole
{
    Operator = 1,
    Administrator = 2
}

public enum MachineEventType
{
    StateChanged = 1,
    CommandReceived = 2,
    CommandRejected = 3,
    AlarmRaised = 4,
    AlarmAcknowledged = 5,
    AlarmResolved = 6,
    FaultInjected = 7,
    MaintenanceLogged = 8,
    AnomalyDetected = 9,
    ParametersUpdated = 10
}
