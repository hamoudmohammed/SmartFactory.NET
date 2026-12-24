namespace SmartFactory.Domain.Services;

public sealed record OeeMetrics(
    double AvailabilityPercent,
    double PerformancePercent,
    double QualityPercent,
    double OeePercent);

/// <summary>
/// Calculates Overall Equipment Effectiveness (OEE) = Availability * Performance * Quality.
/// </summary>
public static class OeeCalculator
{
    public static OeeMetrics Calculate(
        double plannedProductionTimeMinutes,
        double actualRunTimeMinutes,
        double idealCycleTimeSeconds,
        int totalUnitsProduced,
        int rejectedUnits)
    {
        if (plannedProductionTimeMinutes <= 0 || actualRunTimeMinutes <= 0)
        {
            return new OeeMetrics(0, 0, 0, 0);
        }

        var safeRunTime = Math.Max(0.0, actualRunTimeMinutes);
        var availability = Math.Clamp(safeRunTime / plannedProductionTimeMinutes, 0.0, 1.0);

        double performance = 0.0;
        if (totalUnitsProduced > 0 && idealCycleTimeSeconds > 0)
        {
            var runTimeSeconds = safeRunTime * 60.0;
            performance = Math.Clamp((idealCycleTimeSeconds * totalUnitsProduced) / runTimeSeconds, 0.0, 1.0);
        }

        double quality = 0.0;
        if (totalUnitsProduced > 0)
        {
            var goodUnits = Math.Max(0, totalUnitsProduced - Math.Max(0, rejectedUnits));
            quality = Math.Clamp((double)goodUnits / totalUnitsProduced, 0.0, 1.0);
        }

        var oee = availability * performance * quality;

        return new OeeMetrics(
            AvailabilityPercent: Math.Round(availability * 100.0, 2),
            PerformancePercent: Math.Round(performance * 100.0, 2),
            QualityPercent: Math.Round(quality * 100.0, 2),
            OeePercent: Math.Round(oee * 100.0, 2));
    }
}
