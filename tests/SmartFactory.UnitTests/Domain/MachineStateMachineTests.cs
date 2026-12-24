using SmartFactory.Domain.Enums;
using SmartFactory.Domain.StateMachine;
using Xunit;

namespace SmartFactory.UnitTests.Domain;

public class MachineStateMachineTests
{
    [Theory]
    [InlineData(MachineStatus.Idle, MachineStatus.Starting)]
    [InlineData(MachineStatus.Starting, MachineStatus.Running)]
    [InlineData(MachineStatus.Running, MachineStatus.Idle)]
    [InlineData(MachineStatus.Running, MachineStatus.Warning)]
    [InlineData(MachineStatus.Warning, MachineStatus.Running)]
    [InlineData(MachineStatus.Warning, MachineStatus.Fault)]
    [InlineData(MachineStatus.Fault, MachineStatus.Idle)]
    [InlineData(MachineStatus.Idle, MachineStatus.Maintenance)]
    [InlineData(MachineStatus.Maintenance, MachineStatus.Idle)]
    public void EvaluateTransition_ValidTransitionsWithSafeInterlocks_AreAllowed(
        MachineStatus from,
        MachineStatus to)
    {
        var result = MachineStateMachine.EvaluateTransition(from, to, SafetyInterlockContext.SafeDefault());

        Assert.True(result.IsAllowed);
        Assert.Empty(result.ViolatedInterlocks);
    }

    [Theory]
    [InlineData(MachineStatus.Idle)]
    [InlineData(MachineStatus.Starting)]
    [InlineData(MachineStatus.Running)]
    [InlineData(MachineStatus.Warning)]
    [InlineData(MachineStatus.Fault)]
    [InlineData(MachineStatus.Maintenance)]
    public void EvaluateTransition_EmergencyStop_IsAlwaysAllowedFromAnyState(MachineStatus from)
    {
        var unsafeContext = SafetyInterlockContext.SafeDefault() with
        {
            SafetyDoorClosed = false,
            TemperatureC = 150.0
        };

        var result = MachineStateMachine.EvaluateTransition(from, MachineStatus.EmergencyStop, unsafeContext);

        Assert.True(result.IsAllowed);
        Assert.Equal(MachineStatus.EmergencyStop, result.ToStatus);
    }

    [Theory]
    [InlineData(MachineStatus.Idle, MachineStatus.Running)]
    [InlineData(MachineStatus.Running, MachineStatus.Maintenance)]
    [InlineData(MachineStatus.EmergencyStop, MachineStatus.Running)]
    [InlineData(MachineStatus.EmergencyStop, MachineStatus.Starting)]
    [InlineData(MachineStatus.Fault, MachineStatus.Running)]
    [InlineData(MachineStatus.Maintenance, MachineStatus.Running)]
    public void EvaluateTransition_DisallowedDirectTransitions_AreDenied(
        MachineStatus from,
        MachineStatus to)
    {
        var result = MachineStateMachine.EvaluateTransition(from, to, SafetyInterlockContext.SafeDefault());

        Assert.False(result.IsAllowed);
    }

    [Fact]
    public void EvaluateTransition_StartWithOpenSafetyDoor_IsBlockedByInterlock()
    {
        var context = SafetyInterlockContext.SafeDefault() with { SafetyDoorClosed = false };

        var result = MachineStateMachine.EvaluateTransition(MachineStatus.Idle, MachineStatus.Starting, context);

        Assert.False(result.IsAllowed);
        Assert.Contains(result.ViolatedInterlocks, v => v.Contains("door", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EvaluateTransition_StartWithMaintenanceLockout_IsBlockedByInterlock()
    {
        var context = SafetyInterlockContext.SafeDefault() with { MaintenanceLockoutActive = true };

        var result = MachineStateMachine.EvaluateTransition(MachineStatus.Idle, MachineStatus.Starting, context);

        Assert.False(result.IsAllowed);
        Assert.Contains(result.ViolatedInterlocks, v => v.Contains("LOTO", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EvaluateTransition_StartAboveCriticalTemperature_IsBlockedByInterlock()
    {
        var context = SafetyInterlockContext.SafeDefault() with
        {
            TemperatureC = 95.0,
            CriticalTemperatureC = 90.0
        };

        var result = MachineStateMachine.EvaluateTransition(MachineStatus.Idle, MachineStatus.Starting, context);

        Assert.False(result.IsAllowed);
        Assert.Contains(result.ViolatedInterlocks, v => v.Contains("Temperature", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EvaluateTransition_ClearEmergencyStopWhileStillEngaged_IsBlocked()
    {
        var context = SafetyInterlockContext.SafeDefault() with { EmergencyStopEngaged = true };

        var result = MachineStateMachine.EvaluateTransition(MachineStatus.EmergencyStop, MachineStatus.Idle, context);

        Assert.False(result.IsAllowed);
        Assert.Contains(result.ViolatedInterlocks, v => v.Contains("Emergency stop", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EvaluateTransition_FaultResetWithUnacknowledgedCriticalAlarm_IsBlocked()
    {
        var context = SafetyInterlockContext.SafeDefault() with { HasUnacknowledgedCriticalAlarm = true };

        var result = MachineStateMachine.EvaluateTransition(MachineStatus.Fault, MachineStatus.Idle, context);

        Assert.False(result.IsAllowed);
        Assert.Contains(result.ViolatedInterlocks, v => v.Contains("Critical alarms", StringComparison.OrdinalIgnoreCase));
    }
}
