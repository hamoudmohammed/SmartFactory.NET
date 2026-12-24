using SmartFactory.Application.Services;
using SmartFactory.Domain.Entities;
using SmartFactory.Domain.Enums;
using SmartFactory.Domain.Services;
using Xunit;

namespace SmartFactory.UnitTests.Domain;

public class DomainServicesTests
{
    [Fact]
    public void OeeCalculator_ValidProductionNumbers_ComputesExpectedMetrics()
    {
        // Availability = 420 / 480 = 87.5%
        // Performance = (15 * 1500) / (420 * 60) = 22500 / 25200 = 89.29%
        // Quality = (1500 - 30) / 1500 = 98.0%
        // OEE = 0.875 * 0.892857 * 0.98 = 76.56%
        var metrics = OeeCalculator.Calculate(
            plannedProductionTimeMinutes: 480,
            actualRunTimeMinutes: 420,
            idealCycleTimeSeconds: 15,
            totalUnitsProduced: 1500,
            rejectedUnits: 30);

        Assert.Equal(87.5, metrics.AvailabilityPercent);
        Assert.Equal(89.29, metrics.PerformancePercent);
        Assert.Equal(98.0, metrics.QualityPercent);
        Assert.Equal(76.56, metrics.OeePercent);
    }

    [Fact]
    public void OeeCalculator_ZeroPlannedTime_ReturnsZerosWithoutException()
    {
        var metrics = OeeCalculator.Calculate(0, 100, 10, 50, 1);

        Assert.Equal(0, metrics.OeePercent);
        Assert.Equal(0, metrics.AvailabilityPercent);
    }

    [Fact]
    public void ThresholdEvaluator_ExceedingWarningAndCriticalLimits_ReturnsAccurateViolations()
    {
        var machine = new Machine
        {
            Code = "CNC-01",
            WarningTemperatureC = 70,
            CriticalTemperatureC = 85,
            WarningVibrationMmS = 5.0,
            CriticalVibrationMmS = 8.0,
            WarningPressureBar = 12,
            CriticalPressureBar = 15,
            WarningPowerKw = 35,
            CriticalPowerKw = 45
        };

        var telemetry = new MachineTelemetry
        {
            TemperatureC = 88.5, // Critical
            VibrationMmS = 6.2,  // Warning
            PressureBar = 8.0,   // OK
            PowerConsumptionKw = 25.0 // OK
        };

        var violations = ThresholdEvaluator.Evaluate(machine, telemetry);

        Assert.Equal(2, violations.Count);
        Assert.Contains(violations, v => v.Code == "TEMP_CRITICAL" && v.Severity == AlarmSeverity.Critical);
        Assert.Contains(violations, v => v.Code == "VIB_WARNING" && v.Severity == AlarmSeverity.Warning);
    }

    [Fact]
    public void TelemetryValidator_ValidTelemetry_Passes()
    {
        var telemetry = new MachineTelemetry
        {
            Timestamp = DateTimeOffset.UtcNow,
            TemperatureC = 55.2,
            PressureBar = 10.5,
            MotorSpeedRpm = 3200,
            VibrationMmS = 2.1,
            PowerConsumptionKw = 18.4,
            ProductionCount = 120,
            OperatingTimeHours = 45.2,
            Status = MachineStatus.Running
        };

        var result = TelemetryValidator.Validate(telemetry);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void TelemetryValidator_InvalidValues_FailsWithDetailedErrors()
    {
        var telemetry = new MachineTelemetry
        {
            Timestamp = DateTimeOffset.UtcNow.AddMinutes(20),
            TemperatureC = double.NaN,
            PressureBar = -5,
            MotorSpeedRpm = -100,
            VibrationMmS = 999,
            PowerConsumptionKw = double.PositiveInfinity,
            ProductionCount = -1,
            OperatingTimeHours = -2
        };

        var result = TelemetryValidator.Validate(telemetry);

        Assert.False(result.IsValid);
        Assert.True(result.Errors.Count >= 6);
    }

    [Fact]
    public void RuleBasedAnomalyDetector_RapidThermalRiseAndIdlePower_DetectsDeterministicAnomalies()
    {
        var machine = new Machine
        {
            Code = "PRESS-01",
            TargetRpm = 1800,
            TargetPressureBar = 200,
            WarningVibrationMmS = 8.0
        };

        var baseTime = DateTimeOffset.UtcNow.AddMinutes(-5);
        var risingSamples = Enumerable.Range(0, 5)
            .Select(i => new MachineTelemetry
            {
                Timestamp = baseTime.AddSeconds(i * 10),
                Status = MachineStatus.Running,
                TemperatureC = 50.0 + (i * 2.0), // +8.0 C drift
                PressureBar = 200.0,
                MotorSpeedRpm = 1750,
                VibrationMmS = 3.0,
                PowerConsumptionKw = 35.0
            })
            .ToList();

        var thermalAlerts = RuleBasedAnomalyDetector.Analyze(machine, risingSamples);
        Assert.Contains(thermalAlerts, a => a.RuleCode == "RULE_RAPID_THERMAL_RISE");

        var idleSample = new List<MachineTelemetry>
        {
            new()
            {
                Timestamp = DateTimeOffset.UtcNow,
                Status = MachineStatus.Idle,
                PowerConsumptionKw = 4.2,
                TemperatureC = 25.0
            }
        };

        var idleAlerts = RuleBasedAnomalyDetector.Analyze(machine, idleSample);
        Assert.Contains(idleAlerts, a => a.RuleCode == "RULE_IDLE_POWER_DRAW");
    }
}
