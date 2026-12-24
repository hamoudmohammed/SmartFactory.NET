using SmartFactory.Domain.Entities;
using SmartFactory.Domain.Enums;

namespace SmartFactory.Domain.Services;

public sealed record ThresholdViolation(
    string Code,
    string ParameterName,
    string Title,
    string Description,
    AlarmSeverity Severity,
    double MeasuredValue,
    double ThresholdValue);

/// <summary>
/// Evaluates simulated telemetry against machine warning and critical thresholds.
/// </summary>
public static class ThresholdEvaluator
{
    public static IReadOnlyList<ThresholdViolation> Evaluate(Machine machine, MachineTelemetry telemetry)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(telemetry);

        var violations = new List<ThresholdViolation>();

        EvaluateParameter(
            violations,
            parameterName: "TemperatureC",
            unit: "°C",
            codePrefix: "TEMP",
            measured: telemetry.TemperatureC,
            warningLimit: machine.WarningTemperatureC,
            criticalLimit: machine.CriticalTemperatureC);

        EvaluateParameter(
            violations,
            parameterName: "PressureBar",
            unit: "bar",
            codePrefix: "PRESS",
            measured: telemetry.PressureBar,
            warningLimit: machine.WarningPressureBar,
            criticalLimit: machine.CriticalPressureBar);

        EvaluateParameter(
            violations,
            parameterName: "VibrationMmS",
            unit: "mm/s",
            codePrefix: "VIB",
            measured: telemetry.VibrationMmS,
            warningLimit: machine.WarningVibrationMmS,
            criticalLimit: machine.CriticalVibrationMmS);

        EvaluateParameter(
            violations,
            parameterName: "PowerConsumptionKw",
            unit: "kW",
            codePrefix: "POWER",
            measured: telemetry.PowerConsumptionKw,
            warningLimit: machine.WarningPowerKw,
            criticalLimit: machine.CriticalPowerKw);

        return violations;
    }

    private static void EvaluateParameter(
        List<ThresholdViolation> violations,
        string parameterName,
        string unit,
        string codePrefix,
        double measured,
        double warningLimit,
        double criticalLimit)
    {
        if (criticalLimit > 0 && measured >= criticalLimit)
        {
            violations.Add(new ThresholdViolation(
                Code: $"{codePrefix}_CRITICAL",
                ParameterName: parameterName,
                Title: $"Critical {parameterName}",
                Description: $"{parameterName} reached {measured:F2} {unit}, exceeding critical limit {criticalLimit:F2} {unit}.",
                Severity: AlarmSeverity.Critical,
                MeasuredValue: Math.Round(measured, 2),
                ThresholdValue: criticalLimit));
        }
        else if (warningLimit > 0 && measured >= warningLimit)
        {
            violations.Add(new ThresholdViolation(
                Code: $"{codePrefix}_WARNING",
                ParameterName: parameterName,
                Title: $"High {parameterName}",
                Description: $"{parameterName} reached {measured:F2} {unit}, exceeding warning limit {warningLimit:F2} {unit}.",
                Severity: AlarmSeverity.Warning,
                MeasuredValue: Math.Round(measured, 2),
                ThresholdValue: warningLimit));
        }
    }
}
