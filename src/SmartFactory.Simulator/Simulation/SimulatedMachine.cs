using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Domain.Entities;
using SmartFactory.Domain.Enums;
using SmartFactory.Domain.Services;
using SmartFactory.Domain.StateMachine;

namespace SmartFactory.Simulator.Simulation;

public sealed record SimulationTickOutput(
    TelemetryMqttMessage Telemetry,
    StatusMqttMessage? StatusChanged);

public sealed record SimulatedCommandOutcome(
    bool Succeeded,
    string Reason,
    StatusMqttMessage? StatusChanged,
    IReadOnlyList<string> ViolatedInterlocks);

/// <summary>
/// Thread-safe simulated industrial machine instance with physics-inspired telemetry
/// and safety-interlocked state transitions. Affects simulated equipment only.
/// </summary>
public sealed class SimulatedMachine
{
    private readonly Lock _sync = new();
    private readonly Random _rng;
    private readonly Machine _thresholdModel;

    private MachineStatus _status;
    private bool _safetyDoorClosed = true;
    private bool _emergencyStopEngaged;
    private bool _maintenanceLockoutActive;

    private double _targetRpm;
    private double _targetPressureBar;
    private double _temperatureC;
    private double _pressureBar;
    private double _motorSpeedRpm;
    private double _vibrationMmS;
    private double _powerConsumptionKw;
    private double _operatingTimeHours;
    private long _productionCount;

    private double _startupElapsedSeconds;
    private double _cycleAccumulatorSeconds;

    // Injected fault offsets (reset when fault is cleared)
    private double _faultTempOffset;
    private double _faultPressureOffset;
    private double _faultVibrationOffset;
    private double _faultPowerOffset;

    public MachineProfile Profile { get; }

    public SimulatedMachine(MachineProfile profile, int? seed = null)
    {
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _rng = seed.HasValue ? new Random(seed.Value) : new Random(HashCode.Combine(profile.Code, Environment.TickCount));

        _status = profile.InitialStatus;
        _targetRpm = profile.TargetRpm;
        _targetPressureBar = profile.TargetPressureBar;
        _operatingTimeHours = profile.InitialOperatingHours;
        _productionCount = profile.InitialProductionCount;

        if (_status == MachineStatus.Running)
        {
            _temperatureC = profile.NominalOperatingTempC;
            _pressureBar = profile.TargetPressureBar;
            _motorSpeedRpm = profile.TargetRpm;
            _vibrationMmS = profile.NominalVibrationMmS;
            _powerConsumptionKw = profile.NominalPowerKw;
        }
        else
        {
            _temperatureC = profile.AmbientTemperatureC;
            _pressureBar = 0.0;
            _motorSpeedRpm = 0.0;
            _vibrationMmS = 0.15;
            _powerConsumptionKw = profile.IdlePowerKw;
        }

        _thresholdModel = new Machine
        {
            Code = profile.Code,
            WarningTemperatureC = profile.WarningTemperatureC,
            CriticalTemperatureC = profile.CriticalTemperatureC,
            WarningPressureBar = profile.WarningPressureBar,
            CriticalPressureBar = profile.CriticalPressureBar,
            WarningVibrationMmS = profile.WarningVibrationMmS,
            CriticalVibrationMmS = profile.CriticalVibrationMmS,
            WarningPowerKw = profile.WarningPowerKw,
            CriticalPowerKw = profile.CriticalPowerKw
        };
    }

    public MachineStatus CurrentStatus
    {
        get { lock (_sync) return _status; }
    }

    public TelemetryMqttMessage GetSnapshot(DateTimeOffset? timestamp = null)
    {
        lock (_sync)
        {
            return BuildTelemetryMessage(timestamp ?? DateTimeOffset.UtcNow);
        }
    }

    public SimulationTickOutput Tick(TimeSpan delta, DateTimeOffset? nowUtc = null)
    {
        var dt = Math.Clamp(delta.TotalSeconds, 0.1, 30.0);
        var now = nowUtc ?? DateTimeOffset.UtcNow;

        lock (_sync)
        {
            StatusMqttMessage? statusChange = null;
            var previousStatus = _status;

            if (_status == MachineStatus.Starting)
            {
                _startupElapsedSeconds += dt;
                if (_startupElapsedSeconds >= 3.0)
                {
                    var transition = MachineStateMachine.EvaluateTransition(_status, MachineStatus.Running, BuildInterlockContext());
                    if (transition.IsAllowed)
                    {
                        _status = MachineStatus.Running;
                        _startupElapsedSeconds = 0;
                        statusChange = new StatusMqttMessage(Profile.Code, previousStatus, _status, "Startup sequence complete.", "Simulator", now);
                    }
                    else
                    {
                        _status = MachineStatus.Fault;
                        statusChange = new StatusMqttMessage(Profile.Code, previousStatus, _status, transition.Reason, "SafetyInterlock", now);
                    }
                }
            }

            UpdatePhysics(dt);

            // Evaluate thresholds while operating
            if (_status is MachineStatus.Running or MachineStatus.Warning)
            {
                var telemetryEntity = new MachineTelemetry
                {
                    TemperatureC = _temperatureC,
                    PressureBar = _pressureBar,
                    MotorSpeedRpm = _motorSpeedRpm,
                    VibrationMmS = _vibrationMmS,
                    PowerConsumptionKw = _powerConsumptionKw,
                    Status = _status
                };

                var violations = ThresholdEvaluator.Evaluate(_thresholdModel, telemetryEntity);
                if (violations.Any(v => v.Severity == AlarmSeverity.Critical))
                {
                    var from = _status;
                    _status = MachineStatus.Fault;
                    statusChange = new StatusMqttMessage(
                        Profile.Code,
                        from,
                        MachineStatus.Fault,
                        violations.First(v => v.Severity == AlarmSeverity.Critical).Description,
                        "ThresholdController",
                        now);
                }
                else if (violations.Any(v => v.Severity == AlarmSeverity.Warning) && _status == MachineStatus.Running)
                {
                    _status = MachineStatus.Warning;
                    statusChange = new StatusMqttMessage(
                        Profile.Code,
                        MachineStatus.Running,
                        MachineStatus.Warning,
                        violations.First().Description,
                        "ThresholdController",
                        now);
                }
                else if (violations.Count == 0 && _status == MachineStatus.Warning)
                {
                    _status = MachineStatus.Running;
                    statusChange = new StatusMqttMessage(
                        Profile.Code,
                        MachineStatus.Warning,
                        MachineStatus.Running,
                        "Operating telemetry returned within normal limits.",
                        "ThresholdController",
                        now);
                }
            }

            return new SimulationTickOutput(BuildTelemetryMessage(now), statusChange);
        }
    }

    public SimulatedCommandOutcome ApplyCommand(MachineCommandMqttMessage command, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = nowUtc ?? DateTimeOffset.UtcNow;

        lock (_sync)
        {
            var previousStatus = _status;

            switch (command.CommandType)
            {
                case MachineCommandType.Start:
                    return TryTransition(MachineStatus.Starting, command.RequestedBy, "Start command accepted; initiating ramp-up.", now, () =>
                    {
                        _startupElapsedSeconds = 0;
                    });

                case MachineCommandType.Stop:
                    return TryTransition(MachineStatus.Idle, command.RequestedBy, "Controlled stop executed.", now);

                case MachineCommandType.EmergencyStop:
                    _emergencyStopEngaged = true;
                    _status = MachineStatus.EmergencyStop;
                    _motorSpeedRpm = 0;
                    _pressureBar = Math.Min(_pressureBar, 1.0);
                    return new SimulatedCommandOutcome(
                        true,
                        "Emergency stop engaged immediately.",
                        previousStatus != _status
                            ? new StatusMqttMessage(Profile.Code, previousStatus, _status, "Emergency stop engaged.", command.RequestedBy, now)
                            : null,
                        []);

                case MachineCommandType.ReleaseEmergencyStop:
                    _emergencyStopEngaged = false;
                    return TryTransition(MachineStatus.Idle, command.RequestedBy, "Emergency stop released; machine returned to Idle.", now);

                case MachineCommandType.ResetFault:
                    ClearFaultOffsets();
                    // Allow immediate cooling step when resetting simulated fault after operator inspection
                    if (_temperatureC >= Profile.CriticalTemperatureC)
                    {
                        _temperatureC = Profile.WarningTemperatureC - 8.0;
                    }
                    if (_pressureBar >= Profile.CriticalPressureBar)
                    {
                        _pressureBar = Profile.TargetPressureBar * 0.3;
                    }
                    if (_vibrationMmS >= Profile.CriticalVibrationMmS)
                    {
                        _vibrationMmS = 0.3;
                    }
                    return TryTransition(MachineStatus.Idle, command.RequestedBy, "Fault reset approved; machine returned to Idle.", now);

                case MachineCommandType.EnterMaintenance:
                    return TryTransition(MachineStatus.Maintenance, command.RequestedBy, "Maintenance mode activated (LOTO engaged).", now, () =>
                    {
                        _maintenanceLockoutActive = true;
                    });

                case MachineCommandType.ExitMaintenance:
                    _maintenanceLockoutActive = false;
                    var exitOutcome = TryTransition(MachineStatus.Idle, command.RequestedBy, "Maintenance completed; LOTO cleared.", now);
                    if (!exitOutcome.Succeeded)
                    {
                        _maintenanceLockoutActive = true;
                    }
                    return exitOutcome;

                case MachineCommandType.UpdateParameters:
                    if (command.TargetRpm is > 0 and <= 30000)
                    {
                        _targetRpm = command.TargetRpm.Value;
                    }
                    if (command.TargetPressureBar is >= 0 and <= 500)
                    {
                        _targetPressureBar = command.TargetPressureBar.Value;
                    }
                    return new SimulatedCommandOutcome(
                        true,
                        $"Updated setpoints: TargetRPM={_targetRpm:F0}, TargetPressure={_targetPressureBar:F1} bar.",
                        null,
                        []);

                case MachineCommandType.ToggleSafetyDoor:
                    _safetyDoorClosed = command.SafetyDoorClosed ?? !_safetyDoorClosed;
                    if (!_safetyDoorClosed && _status is MachineStatus.Running or MachineStatus.Starting or MachineStatus.Warning)
                    {
                        _status = MachineStatus.Fault;
                        return new SimulatedCommandOutcome(
                            true,
                            "Safety guard door opened during operation; safety interlock halted machine.",
                            new StatusMqttMessage(Profile.Code, previousStatus, MachineStatus.Fault, "Safety guard door opened during run.", command.RequestedBy, now),
                            ["Safety guard door is open."]);
                    }
                    return new SimulatedCommandOutcome(true, $"Safety guard door is now {(_safetyDoorClosed ? "Closed" : "Open")}.", null, []);

                case MachineCommandType.InjectFault:
                    InjectSimulatedFault(command.FaultCode);
                    _status = MachineStatus.Fault;
                    return new SimulatedCommandOutcome(
                        true,
                        $"Simulated fault '{command.FaultCode ?? "OVERHEAT"}' injected.",
                        new StatusMqttMessage(Profile.Code, previousStatus, MachineStatus.Fault, $"Simulated fault injected: {command.FaultCode ?? "OVERHEAT"}.", command.RequestedBy, now),
                        []);

                default:
                    return new SimulatedCommandOutcome(false, $"Unsupported command {command.CommandType}.", null, []);
            }
        }
    }

    private SimulatedCommandOutcome TryTransition(
        MachineStatus target,
        string requestedBy,
        string successMessage,
        DateTimeOffset now,
        Action? onApproved = null)
    {
        var previous = _status;
        var result = MachineStateMachine.EvaluateTransition(previous, target, BuildInterlockContext());
        if (!result.IsAllowed)
        {
            return new SimulatedCommandOutcome(false, result.Reason, null, result.ViolatedInterlocks);
        }

        onApproved?.Invoke();
        _status = target;

        var statusEvent = previous != target
            ? new StatusMqttMessage(Profile.Code, previous, target, successMessage, requestedBy, now)
            : null;

        return new SimulatedCommandOutcome(true, successMessage, statusEvent, []);
    }

    private void UpdatePhysics(double dt)
    {
        var noise = () => (_rng.NextDouble() - 0.5) * 2.0;

        switch (_status)
        {
            case MachineStatus.Starting:
                _motorSpeedRpm = Approach(_motorSpeedRpm, _targetRpm * 0.7, dt * 0.65) + noise() * 25.0;
                _pressureBar = Approach(_pressureBar, _targetPressureBar * 0.75, dt * 0.6);
                _temperatureC = Approach(_temperatureC, Profile.NominalOperatingTempC * 0.85 + _faultTempOffset, dt * 0.12);
                _vibrationMmS = Math.Max(0.2, Profile.NominalVibrationMmS * 0.85 + _faultVibrationOffset + noise() * 0.25);
                _powerConsumptionKw = Math.Max(0.5, Profile.NominalPowerKw * 1.15 + _faultPowerOffset + noise() * 0.8);
                break;

            case MachineStatus.Running:
            case MachineStatus.Warning:
                var rpmScale = _targetRpm / Math.Max(1.0, Profile.TargetRpm);
                _motorSpeedRpm = Math.Max(0, Approach(_motorSpeedRpm, _targetRpm, dt * 0.8) + noise() * (_targetRpm * 0.008));
                _pressureBar = Math.Max(0, Approach(_pressureBar, _targetPressureBar + _faultPressureOffset, dt * 0.7) + noise() * Math.Max(0.25, _targetPressureBar * 0.015));

                var targetTemp = Profile.NominalOperatingTempC * (0.85 + 0.15 * rpmScale) + _faultTempOffset;
                _temperatureC = Approach(_temperatureC, targetTemp, dt * 0.08) + noise() * 0.35;

                var targetVib = Profile.NominalVibrationMmS * (0.6 + 0.4 * rpmScale) + _faultVibrationOffset;
                _vibrationMmS = Math.Max(0.1, Approach(_vibrationMmS, targetVib, dt * 0.5) + noise() * 0.22);

                var targetPower = Profile.NominalPowerKw * (0.5 + 0.5 * rpmScale) + _faultPowerOffset;
                _powerConsumptionKw = Math.Max(0.5, Approach(_powerConsumptionKw, targetPower, dt * 0.6) + noise() * 0.7);

                _operatingTimeHours += dt / 3600.0;
                _cycleAccumulatorSeconds += dt;
                var effectiveCycle = Math.Max(2.0, Profile.IdealCycleTimeSeconds / Math.Clamp(rpmScale, 0.4, 1.8));
                while (_cycleAccumulatorSeconds >= effectiveCycle)
                {
                    _cycleAccumulatorSeconds -= effectiveCycle;
                    _productionCount++;
                }
                break;

            default: // Idle, Fault, Maintenance, EmergencyStop
                _motorSpeedRpm = Math.Max(0, Approach(_motorSpeedRpm, 0.0, dt * 1.4));
                _pressureBar = Math.Max(0, Approach(_pressureBar, _faultPressureOffset > 0 ? _pressureBar * 0.95 : 0.0, dt * 0.9));
                var coolTarget = Profile.AmbientTemperatureC + (_faultTempOffset > 0 ? _faultTempOffset * 0.5 : 0.0);
                _temperatureC = Approach(_temperatureC, coolTarget, dt * 0.05) + noise() * 0.1;
                _vibrationMmS = Math.Max(0.05, Approach(_vibrationMmS, 0.15, dt * 1.2) + Math.Abs(noise() * 0.04));
                _powerConsumptionKw = Math.Max(0.2, Approach(_powerConsumptionKw, Profile.IdlePowerKw, dt * 1.0) + noise() * 0.06);
                break;
        }
    }

    private void InjectSimulatedFault(string? faultCode)
    {
        var normalized = (faultCode ?? "OVERHEAT").Trim().ToUpperInvariant();
        switch (normalized)
        {
            case "OVERPRESSURE":
                _faultPressureOffset = Profile.CriticalPressureBar * 0.35;
                _pressureBar = Profile.CriticalPressureBar + 12.0;
                break;
            case "VIBRATION_SPIKE":
                _faultVibrationOffset = Profile.CriticalVibrationMmS;
                _vibrationMmS = Profile.CriticalVibrationMmS + 2.5;
                break;
            case "POWER_SURGE":
                _faultPowerOffset = Profile.CriticalPowerKw * 0.4;
                _powerConsumptionKw = Profile.CriticalPowerKw + 8.0;
                break;
            default: // OVERHEAT
                _faultTempOffset = 38.0;
                _temperatureC = Profile.CriticalTemperatureC + 6.5;
                break;
        }
    }

    private void ClearFaultOffsets()
    {
        _faultTempOffset = 0;
        _faultPressureOffset = 0;
        _faultVibrationOffset = 0;
        _faultPowerOffset = 0;
    }

    private SafetyInterlockContext BuildInterlockContext() => new(
        SafetyDoorClosed: _safetyDoorClosed,
        EmergencyStopEngaged: _emergencyStopEngaged,
        MaintenanceLockoutActive: _maintenanceLockoutActive,
        TemperatureC: _temperatureC,
        CriticalTemperatureC: Profile.CriticalTemperatureC,
        PressureBar: _pressureBar,
        CriticalPressureBar: Profile.CriticalPressureBar,
        VibrationMmS: _vibrationMmS,
        CriticalVibrationMmS: Profile.CriticalVibrationMmS,
        PowerConsumptionKw: _powerConsumptionKw,
        CriticalPowerKw: Profile.CriticalPowerKw);

    private TelemetryMqttMessage BuildTelemetryMessage(DateTimeOffset timestamp) => new(
        MachineCode: Profile.Code,
        Timestamp: timestamp,
        TemperatureC: Math.Round(_temperatureC, 2),
        PressureBar: Math.Round(_pressureBar, 2),
        MotorSpeedRpm: Math.Round(_motorSpeedRpm, 1),
        VibrationMmS: Math.Round(_vibrationMmS, 2),
        PowerConsumptionKw: Math.Round(_powerConsumptionKw, 2),
        ProductionCount: _productionCount,
        OperatingTimeHours: Math.Round(_operatingTimeHours, 4),
        Status: _status,
        SafetyDoorClosed: _safetyDoorClosed,
        EmergencyStopEngaged: _emergencyStopEngaged,
        MaintenanceLockoutActive: _maintenanceLockoutActive);

    private static double Approach(double current, double target, double alpha)
    {
        var clampedAlpha = Math.Clamp(alpha, 0.0, 1.0);
        return current + (target - current) * clampedAlpha;
    }
}
