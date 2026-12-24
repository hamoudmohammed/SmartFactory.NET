using SmartFactory.Domain.Enums;

namespace SmartFactory.Domain.StateMachine;

/// <summary>
/// Captures the safety interlock and process-limit conditions evaluated before allowing
/// a simulated machine state transition.
/// </summary>
public sealed record SafetyInterlockContext(
    bool SafetyDoorClosed,
    bool EmergencyStopEngaged,
    bool MaintenanceLockoutActive,
    double TemperatureC,
    double CriticalTemperatureC,
    double PressureBar,
    double CriticalPressureBar,
    double VibrationMmS,
    double CriticalVibrationMmS,
    double PowerConsumptionKw = 0.0,
    double CriticalPowerKw = double.MaxValue,
    bool HasUnacknowledgedCriticalAlarm = false)
{
    public static SafetyInterlockContext SafeDefault() => new(
        SafetyDoorClosed: true,
        EmergencyStopEngaged: false,
        MaintenanceLockoutActive: false,
        TemperatureC: 25.0,
        CriticalTemperatureC: 90.0,
        PressureBar: 0.0,
        CriticalPressureBar: 220.0,
        VibrationMmS: 0.5,
        CriticalVibrationMmS: 11.5,
        PowerConsumptionKw: 1.0,
        CriticalPowerKw: 60.0,
        HasUnacknowledgedCriticalAlarm: false);
}

public sealed record StateTransitionResult(
    bool IsAllowed,
    MachineStatus FromStatus,
    MachineStatus ToStatus,
    string Reason,
    IReadOnlyList<string> ViolatedInterlocks)
{
    public static StateTransitionResult Allowed(MachineStatus from, MachineStatus to, string reason) =>
        new(true, from, to, reason, []);

    public static StateTransitionResult Denied(MachineStatus from, MachineStatus to, string reason, params string[] interlocks) =>
        new(false, from, to, reason, interlocks);
}

/// <summary>
/// Deterministic finite state machine with safety interlocks for simulated industrial machinery.
/// All operations affect simulated equipment only.
/// </summary>
public static class MachineStateMachine
{
    private static readonly IReadOnlyDictionary<MachineStatus, HashSet<MachineStatus>> AllowedTransitions =
        new Dictionary<MachineStatus, HashSet<MachineStatus>>
        {
            [MachineStatus.Idle] =
            [
                MachineStatus.Starting,
                MachineStatus.Maintenance,
                MachineStatus.Fault,
                MachineStatus.EmergencyStop
            ],
            [MachineStatus.Starting] =
            [
                MachineStatus.Running,
                MachineStatus.Idle,
                MachineStatus.Warning,
                MachineStatus.Fault,
                MachineStatus.EmergencyStop
            ],
            [MachineStatus.Running] =
            [
                MachineStatus.Idle,
                MachineStatus.Warning,
                MachineStatus.Fault,
                MachineStatus.EmergencyStop
            ],
            [MachineStatus.Warning] =
            [
                MachineStatus.Running,
                MachineStatus.Idle,
                MachineStatus.Fault,
                MachineStatus.EmergencyStop
            ],
            [MachineStatus.Fault] =
            [
                MachineStatus.Idle,
                MachineStatus.Maintenance,
                MachineStatus.EmergencyStop
            ],
            [MachineStatus.Maintenance] =
            [
                MachineStatus.Idle,
                MachineStatus.EmergencyStop
            ],
            [MachineStatus.EmergencyStop] =
            [
                MachineStatus.Idle,
                MachineStatus.Maintenance
            ]
        };

    public static bool IsTransitionDefined(MachineStatus from, MachineStatus to)
    {
        if (to == MachineStatus.EmergencyStop)
        {
            return true;
        }

        return AllowedTransitions.TryGetValue(from, out var validTargets) && validTargets.Contains(to);
    }

    public static StateTransitionResult EvaluateTransition(
        MachineStatus currentStatus,
        MachineStatus targetStatus,
        SafetyInterlockContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (currentStatus == targetStatus)
        {
            return StateTransitionResult.Allowed(currentStatus, targetStatus, $"Machine is already in {currentStatus} state.");
        }

        // Highest-priority safety rule: Emergency Stop is always permitted from any state.
        if (targetStatus == MachineStatus.EmergencyStop)
        {
            return StateTransitionResult.Allowed(currentStatus, targetStatus, "Emergency stop engaged.");
        }

        if (!IsTransitionDefined(currentStatus, targetStatus))
        {
            return StateTransitionResult.Denied(
                currentStatus,
                targetStatus,
                $"Transition from {currentStatus} to {targetStatus} is not permitted by machine control rules.");
        }

        var violations = new List<string>();

        switch (targetStatus)
        {
            case MachineStatus.Starting:
            case MachineStatus.Running:
                ValidateRunInterlocks(context, violations);
                break;

            case MachineStatus.Idle when currentStatus == MachineStatus.EmergencyStop:
                if (context.EmergencyStopEngaged)
                {
                    violations.Add("Emergency stop button must be physically released before clearing EmergencyStop state.");
                }
                if (!context.SafetyDoorClosed)
                {
                    violations.Add("Safety guard door must be closed before resetting EmergencyStop.");
                }
                break;

            case MachineStatus.Idle when currentStatus == MachineStatus.Fault:
                ValidateFaultResetInterlocks(context, violations);
                break;

            case MachineStatus.Idle when currentStatus == MachineStatus.Maintenance:
                if (context.MaintenanceLockoutActive)
                {
                    violations.Add("Maintenance lockout/tagout (LOTO) must be cleared before leaving Maintenance state.");
                }
                if (!context.SafetyDoorClosed)
                {
                    violations.Add("Safety guard door must be closed before returning to Idle.");
                }
                break;
        }

        if (violations.Count > 0)
        {
            return StateTransitionResult.Denied(
                currentStatus,
                targetStatus,
                $"Safety interlock prevented transition from {currentStatus} to {targetStatus}.",
                violations.ToArray());
        }

        return StateTransitionResult.Allowed(
            currentStatus,
            targetStatus,
            $"Transition from {currentStatus} to {targetStatus} approved.");
    }

    private static void ValidateRunInterlocks(SafetyInterlockContext context, List<string> violations)
    {
        if (context.EmergencyStopEngaged)
        {
            violations.Add("Emergency stop is engaged.");
        }
        if (!context.SafetyDoorClosed)
        {
            violations.Add("Safety guard door is open.");
        }
        if (context.MaintenanceLockoutActive)
        {
            violations.Add("Maintenance lockout (LOTO) is active.");
        }
        if (context.TemperatureC >= context.CriticalTemperatureC)
        {
            violations.Add($"Temperature ({context.TemperatureC:F1} °C) exceeds critical limit ({context.CriticalTemperatureC:F1} °C).");
        }
        if (context.PressureBar >= context.CriticalPressureBar)
        {
            violations.Add($"Pressure ({context.PressureBar:F1} bar) exceeds critical limit ({context.CriticalPressureBar:F1} bar).");
        }
        if (context.VibrationMmS >= context.CriticalVibrationMmS)
        {
            violations.Add($"Vibration ({context.VibrationMmS:F2} mm/s) exceeds critical limit ({context.CriticalVibrationMmS:F2} mm/s).");
        }
        if (context.PowerConsumptionKw >= context.CriticalPowerKw)
        {
            violations.Add($"Power draw ({context.PowerConsumptionKw:F1} kW) exceeds critical limit ({context.CriticalPowerKw:F1} kW).");
        }
        if (context.HasUnacknowledgedCriticalAlarm)
        {
            violations.Add("Unacknowledged critical alarm must be acknowledged before starting.");
        }
    }

    private static void ValidateFaultResetInterlocks(SafetyInterlockContext context, List<string> violations)
    {
        if (context.EmergencyStopEngaged)
        {
            violations.Add("Cannot reset fault while emergency stop is engaged.");
        }
        if (context.HasUnacknowledgedCriticalAlarm)
        {
            violations.Add("Critical alarms must be acknowledged before fault reset.");
        }
        if (context.TemperatureC >= context.CriticalTemperatureC)
        {
            violations.Add($"Temperature ({context.TemperatureC:F1} °C) is still above critical limit ({context.CriticalTemperatureC:F1} °C).");
        }
        if (context.PressureBar >= context.CriticalPressureBar)
        {
            violations.Add($"Pressure ({context.PressureBar:F1} bar) is still above critical limit ({context.CriticalPressureBar:F1} bar).");
        }
        if (context.VibrationMmS >= context.CriticalVibrationMmS)
        {
            violations.Add($"Vibration ({context.VibrationMmS:F2} mm/s) is still above critical limit ({context.CriticalVibrationMmS:F2} mm/s).");
        }
    }
}
