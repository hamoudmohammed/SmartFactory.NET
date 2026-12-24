using SmartFactory.Application.DTOs;
using SmartFactory.Domain.Entities;
using SmartFactory.Domain.Enums;

namespace SmartFactory.Application.Services;

/// <summary>
/// Deterministic, rule-based anomaly detector for simulated telemetry sequences.
/// Note: This uses explicit engineering threshold and trend rules rather than machine learning.
/// </summary>
public static class RuleBasedAnomalyDetector
{
    public static IReadOnlyList<RuleAnomalyAlertDto> Analyze(
        Machine machine,
        IReadOnlyList<MachineTelemetry> recentTelemetryAscending)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(recentTelemetryAscending);

        if (recentTelemetryAscending.Count == 0)
        {
            return [];
        }

        var alerts = new List<RuleAnomalyAlertDto>();
        var latest = recentTelemetryAscending[^1];
        var now = latest.Timestamp;

        // Rule 1: Parasitic power draw while stopped/emergency-stopped
        if ((latest.Status is MachineStatus.Idle or MachineStatus.EmergencyStop or MachineStatus.Maintenance) &&
            latest.PowerConsumptionKw > 2.5)
        {
            alerts.Add(new RuleAnomalyAlertDto(
                MachineCode: machine.Code,
                RuleCode: "RULE_IDLE_POWER_DRAW",
                Title: "Unexpected Idle Power Consumption",
                Explanation: $"Machine is {latest.Status} but drawing {latest.PowerConsumptionKw:F2} kW (> 2.5 kW threshold). Inspect auxiliary drives or contactor state.",
                Severity: AlarmSeverity.Warning,
                DetectedAt: now));
        }

        // Rule 2: Elevated vibration at low speed (possible bearing or misalignment issue)
        if (latest.Status is MachineStatus.Running or MachineStatus.Warning &&
            machine.TargetRpm > 0 &&
            latest.MotorSpeedRpm < machine.TargetRpm * 0.45 &&
            latest.VibrationMmS >= machine.WarningVibrationMmS * 0.75)
        {
            alerts.Add(new RuleAnomalyAlertDto(
                MachineCode: machine.Code,
                RuleCode: "RULE_LOW_RPM_HIGH_VIBRATION",
                Title: "Abnormal Vibration-to-RPM Ratio",
                Explanation: $"Vibration is {latest.VibrationMmS:F2} mm/s at only {latest.MotorSpeedRpm:F0} RPM (<45% target RPM). Inspect bearings and shaft alignment.",
                Severity: AlarmSeverity.Warning,
                DetectedAt: now));
        }

        if (recentTelemetryAscending.Count >= 5)
        {
            var window = recentTelemetryAscending.TakeLast(5).ToList();
            var tempDelta = window[^1].TemperatureC - window[0].TemperatureC;

            // Rule 3: Rapid thermal rise across 5 consecutive samples
            if (tempDelta >= 6.0 && window[^1].Status is MachineStatus.Running or MachineStatus.Warning)
            {
                alerts.Add(new RuleAnomalyAlertDto(
                    MachineCode: machine.Code,
                    RuleCode: "RULE_RAPID_THERMAL_RISE",
                    Title: "Rapid Thermal Drift Detected",
                    Explanation: $"Temperature increased by +{tempDelta:F1} °C across the last 5 samples ({window[0].TemperatureC:F1} °C -> {window[^1].TemperatureC:F1} °C). Check cooling circuit.",
                    Severity: AlarmSeverity.Warning,
                    DetectedAt: now));
            }

            // Rule 4: Pressure instability on pressurized machinery
            if (machine.TargetPressureBar >= 20.0 &&
                window.All(t => t.Status is MachineStatus.Running or MachineStatus.Warning))
            {
                var minP = window.Min(t => t.PressureBar);
                var maxP = window.Max(t => t.PressureBar);
                var spreadRatio = (maxP - minP) / machine.TargetPressureBar;
                if (spreadRatio >= 0.18)
                {
                    alerts.Add(new RuleAnomalyAlertDto(
                        MachineCode: machine.Code,
                        RuleCode: "RULE_PRESSURE_INSTABILITY",
                        Title: "Hydraulic/Pneumatic Pressure Instability",
                        Explanation: $"Pressure fluctuated by {maxP - minP:F1} bar ({spreadRatio * 100:F0}% of target) across recent samples. Inspect valves and seals.",
                        Severity: AlarmSeverity.Warning,
                        DetectedAt: now));
                }
            }
        }

        return alerts;
    }
}
