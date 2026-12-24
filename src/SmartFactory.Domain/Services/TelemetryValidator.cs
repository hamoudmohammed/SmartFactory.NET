using SmartFactory.Domain.Entities;

namespace SmartFactory.Domain.Services;

public sealed record TelemetryValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    public static TelemetryValidationResult Success() => new(true, []);
    public static TelemetryValidationResult Failure(IReadOnlyList<string> errors) => new(false, errors);
}

/// <summary>
/// Validates incoming simulated telemetry payloads for physical plausibility and data integrity.
/// </summary>
public static class TelemetryValidator
{
    private static readonly TimeSpan MaxFutureClockSkew = TimeSpan.FromMinutes(5);

    public static TelemetryValidationResult Validate(MachineTelemetry telemetry, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(telemetry);

        var errors = new List<string>();
        var referenceNow = nowUtc ?? DateTimeOffset.UtcNow;

        ValidateFiniteRange(telemetry.TemperatureC, -50.0, 1500.0, "TemperatureC", errors);
        ValidateFiniteRange(telemetry.PressureBar, 0.0, 1000.0, "PressureBar", errors);
        ValidateFiniteRange(telemetry.MotorSpeedRpm, 0.0, 50000.0, "MotorSpeedRpm", errors);
        ValidateFiniteRange(telemetry.VibrationMmS, 0.0, 500.0, "VibrationMmS", errors);
        ValidateFiniteRange(telemetry.PowerConsumptionKw, 0.0, 2000.0, "PowerConsumptionKw", errors);
        ValidateFiniteRange(telemetry.OperatingTimeHours, 0.0, 1_000_000.0, "OperatingTimeHours", errors);

        if (telemetry.ProductionCount < 0)
        {
            errors.Add("ProductionCount cannot be negative.");
        }

        if (telemetry.Timestamp > referenceNow + MaxFutureClockSkew)
        {
            errors.Add("Timestamp cannot be more than 5 minutes in the future.");
        }

        return errors.Count == 0
            ? TelemetryValidationResult.Success()
            : TelemetryValidationResult.Failure(errors);
    }

    private static void ValidateFiniteRange(double value, double min, double max, string fieldName, List<string> errors)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            errors.Add($"{fieldName} must be a finite number.");
            return;
        }

        if (value < min || value > max)
        {
            errors.Add($"{fieldName} ({value:F2}) must be between {min} and {max}.");
        }
    }
}
