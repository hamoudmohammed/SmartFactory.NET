using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Domain.Enums;
using SmartFactory.Domain.Services;
using SmartFactory.Simulator.Simulation;
using Xunit;

namespace SmartFactory.UnitTests.Simulator;

public class SimulatedMachineTests
{
    [Fact]
    public void FactorySimulatorEngine_InitializesAllSixIndustrialMachines()
    {
        var engine = new FactorySimulatorEngine();

        Assert.Equal(6, engine.Machines.Count);
        Assert.NotNull(engine.GetMachine("CNC-01"));
        Assert.NotNull(engine.GetMachine("LASER-01"));
        Assert.NotNull(engine.GetMachine("PRESS-01"));
        Assert.NotNull(engine.GetMachine("CONV-01"));
        Assert.NotNull(engine.GetMachine("ROBOT-01"));
        Assert.NotNull(engine.GetMachine("PACK-01"));
    }

    [Fact]
    public void SimulatedMachine_StartFromIdle_TransitionsStartingThenRunningAndProducesUnits()
    {
        var packProfile = MachineProfile.CreateDefaultFactoryProfiles().Single(p => p.Code == "PACK-01");
        var machine = new SimulatedMachine(packProfile, seed: 100);

        Assert.Equal(MachineStatus.Idle, machine.CurrentStatus);

        var startOutcome = machine.ApplyCommand(new MachineCommandMqttMessage(
            Guid.NewGuid(), "PACK-01", MachineCommandType.Start, "operator", DateTimeOffset.UtcNow));

        Assert.True(startOutcome.Succeeded);
        Assert.Equal(MachineStatus.Starting, machine.CurrentStatus);

        // Advance past 3s startup sequence
        machine.Tick(TimeSpan.FromSeconds(2));
        Assert.Equal(MachineStatus.Starting, machine.CurrentStatus);

        var runningTick = machine.Tick(TimeSpan.FromSeconds(2));
        Assert.Equal(MachineStatus.Running, machine.CurrentStatus);
        Assert.NotNull(runningTick.StatusChanged);
        Assert.Equal(MachineStatus.Running, runningTick.StatusChanged!.NewStatus);

        var beforeCount = runningTick.Telemetry.ProductionCount;
        // Advance 20 seconds -> ideal cycle time is 8s -> at least 2 units produced
        var laterTick = machine.Tick(TimeSpan.FromSeconds(20));
        Assert.True(laterTick.Telemetry.ProductionCount > beforeCount);
        Assert.True(TelemetryValidator.Validate(new SmartFactory.Domain.Entities.MachineTelemetry
        {
            Timestamp = laterTick.Telemetry.Timestamp,
            TemperatureC = laterTick.Telemetry.TemperatureC,
            PressureBar = laterTick.Telemetry.PressureBar,
            MotorSpeedRpm = laterTick.Telemetry.MotorSpeedRpm,
            VibrationMmS = laterTick.Telemetry.VibrationMmS,
            PowerConsumptionKw = laterTick.Telemetry.PowerConsumptionKw,
            ProductionCount = laterTick.Telemetry.ProductionCount,
            OperatingTimeHours = laterTick.Telemetry.OperatingTimeHours,
            Status = laterTick.Telemetry.Status
        }).IsValid);
    }

    [Fact]
    public void SimulatedMachine_EmergencyStopAndFaultInjection_EnforceSafetyInterlocks()
    {
        var cncProfile = MachineProfile.CreateDefaultFactoryProfiles().Single(p => p.Code == "CNC-01");
        var machine = new SimulatedMachine(cncProfile, seed: 42);

        // Trigger Emergency Stop from Running
        var eStop = machine.ApplyCommand(new MachineCommandMqttMessage(
            Guid.NewGuid(), "CNC-01", MachineCommandType.EmergencyStop, "operator", DateTimeOffset.UtcNow));
        Assert.True(eStop.Succeeded);
        Assert.Equal(MachineStatus.EmergencyStop, machine.CurrentStatus);

        // Starting directly from EmergencyStop must fail
        var startBlocked = machine.ApplyCommand(new MachineCommandMqttMessage(
            Guid.NewGuid(), "CNC-01", MachineCommandType.Start, "operator", DateTimeOffset.UtcNow));
        Assert.False(startBlocked.Succeeded);

        // Release E-Stop returns to Idle
        var release = machine.ApplyCommand(new MachineCommandMqttMessage(
            Guid.NewGuid(), "CNC-01", MachineCommandType.ReleaseEmergencyStop, "admin", DateTimeOffset.UtcNow));
        Assert.True(release.Succeeded);
        Assert.Equal(MachineStatus.Idle, machine.CurrentStatus);

        // Inject Overheat fault
        var inject = machine.ApplyCommand(new MachineCommandMqttMessage(
            Guid.NewGuid(), "CNC-01", MachineCommandType.InjectFault, "admin", DateTimeOffset.UtcNow, FaultCode: "OVERHEAT"));
        Assert.True(inject.Succeeded);
        Assert.Equal(MachineStatus.Fault, machine.CurrentStatus);
        Assert.True(machine.GetSnapshot().TemperatureC >= cncProfile.CriticalTemperatureC);

        // Reset fault returns cleanly to Idle
        var reset = machine.ApplyCommand(new MachineCommandMqttMessage(
            Guid.NewGuid(), "CNC-01", MachineCommandType.ResetFault, "admin", DateTimeOffset.UtcNow));
        Assert.True(reset.Succeeded);
        Assert.Equal(MachineStatus.Idle, machine.CurrentStatus);
    }

    [Fact]
    public async Task SimulatedMachine_ConcurrentTicksAndCommands_AreThreadSafe()
    {
        var engine = new FactorySimulatorEngine();
        var tasks = new List<Task>();

        for (var i = 0; i < 6; i++)
        {
            tasks.Add(Task.Run(() =>
            {
                for (var step = 0; step < 50; step++)
                {
                    engine.TickAll(TimeSpan.FromMilliseconds(500));
                }
            }));
        }

        tasks.Add(Task.Run(() =>
        {
            for (var step = 0; step < 30; step++)
            {
                engine.ProcessCommand(new MachineCommandMqttMessage(
                    Guid.NewGuid(), "CNC-01", MachineCommandType.UpdateParameters, "tester", DateTimeOffset.UtcNow,
                    TargetRpm: 10000 + (step * 50), TargetPressureBar: 8.5));
                engine.ProcessCommand(new MachineCommandMqttMessage(
                    Guid.NewGuid(), "PACK-01", step % 2 == 0 ? MachineCommandType.Start : MachineCommandType.Stop,
                    "tester", DateTimeOffset.UtcNow));
            }
        }));

        await Task.WhenAll(tasks);

        foreach (var machine in engine.Machines)
        {
            var snap = machine.GetSnapshot();
            Assert.False(double.IsNaN(snap.TemperatureC));
            Assert.False(double.IsNaN(snap.PowerConsumptionKw));
            Assert.True(snap.ProductionCount >= 0);
        }
    }
}
