using System.Globalization;
using System.Text;
using SmartFactory.Application.DTOs;

namespace SmartFactory.Application.Services;

/// <summary>
/// RFC 4180 CSV serializer with formula-injection neutralization for operational exports.
/// </summary>
public static class CsvExporter
{
    public static string ExportAlarms(IEnumerable<AlarmDto> alarms)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,MachineCode,MachineName,Code,ParameterName,Title,Severity,Status,MeasuredValue,ThresholdValue,TriggeredAt,AcknowledgedAt,AcknowledgedBy,ResolvedAt");

        foreach (var alarm in alarms)
        {
            sb.Append(EscapeText(alarm.Id.ToString())).Append(',');
            sb.Append(EscapeText(alarm.MachineCode)).Append(',');
            sb.Append(EscapeText(alarm.MachineName)).Append(',');
            sb.Append(EscapeText(alarm.Code)).Append(',');
            sb.Append(EscapeText(alarm.ParameterName)).Append(',');
            sb.Append(EscapeText(alarm.Title)).Append(',');
            sb.Append(EscapeText(alarm.Severity.ToString())).Append(',');
            sb.Append(EscapeText(alarm.Status.ToString())).Append(',');
            sb.Append(FormatDouble(alarm.MeasuredValue)).Append(',');
            sb.Append(FormatDouble(alarm.ThresholdValue)).Append(',');
            sb.Append(EscapeText(alarm.TriggeredAt.ToString("O", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeText(alarm.AcknowledgedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty)).Append(',');
            sb.Append(EscapeText(alarm.AcknowledgedBy ?? string.Empty)).Append(',');
            sb.AppendLine(EscapeText(alarm.ResolvedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty));
        }

        return sb.ToString();
    }

    public static string ExportTelemetry(IEnumerable<MachineTelemetryDto> telemetry)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,MachineCode,Timestamp,Status,TemperatureC,PressureBar,MotorSpeedRpm,VibrationMmS,PowerConsumptionKw,ProductionCount,OperatingTimeHours");

        foreach (var point in telemetry)
        {
            sb.Append(point.Id.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(EscapeText(point.MachineCode)).Append(',');
            sb.Append(EscapeText(point.Timestamp.ToString("O", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeText(point.Status.ToString())).Append(',');
            sb.Append(FormatDouble(point.TemperatureC)).Append(',');
            sb.Append(FormatDouble(point.PressureBar)).Append(',');
            sb.Append(FormatDouble(point.MotorSpeedRpm)).Append(',');
            sb.Append(FormatDouble(point.VibrationMmS)).Append(',');
            sb.Append(FormatDouble(point.PowerConsumptionKw)).Append(',');
            sb.Append(point.ProductionCount.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.AppendLine(FormatDouble(point.OperatingTimeHours));
        }

        return sb.ToString();
    }

    public static string ExportAuditLogs(IEnumerable<AuditLogDto> logs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,Timestamp,Username,Action,EntityType,EntityId,Details");

        foreach (var log in logs)
        {
            sb.Append(log.Id.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(EscapeText(log.Timestamp.ToString("O", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeText(log.Username)).Append(',');
            sb.Append(EscapeText(log.Action)).Append(',');
            sb.Append(EscapeText(log.EntityType)).Append(',');
            sb.Append(EscapeText(log.EntityId)).Append(',');
            sb.AppendLine(EscapeText(log.Details ?? string.Empty));
        }

        return sb.ToString();
    }

    public static string EscapeText(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        // Neutralize spreadsheet formula prefixes (CWE-1236)
        var sanitized = value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            ? $"'{value}"
            : value;

        var needsQuotes = sanitized.IndexOfAny([',', '"', '\r', '\n']) >= 0;
        if (!needsQuotes)
        {
            return sanitized;
        }

        return $"\"{sanitized.Replace("\"", "\"\"")}\"";
    }

    private static string FormatDouble(double value) =>
        value.ToString("F2", CultureInfo.InvariantCulture);
}
