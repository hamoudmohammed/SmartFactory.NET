using SmartFactory.Application.DTOs;
using SmartFactory.Application.Services;
using SmartFactory.Domain.Enums;
using Xunit;

namespace SmartFactory.UnitTests.Application;

public sealed class CsvExporterTests
{
    [Fact]
    public void EscapeText_HandlesQuotesCommasAndFormulaInjection()
    {
        Assert.Equal(string.Empty, CsvExporter.EscapeText(null));
        Assert.Equal("CNC-01", CsvExporter.EscapeText("CNC-01"));
        Assert.Equal("\"Pump, Line \"\"A\"\"\"", CsvExporter.EscapeText("Pump, Line \"A\""));
        Assert.Equal("'=CMD()|'/C calc'!A0", CsvExporter.EscapeText("=CMD()|'/C calc'!A0"));
        Assert.Equal("'+SUM(A1:A2)", CsvExporter.EscapeText("+SUM(A1:A2)"));
        Assert.Equal("'-1+1", CsvExporter.EscapeText("-1+1"));
        Assert.Equal("'@alert", CsvExporter.EscapeText("@alert"));
    }

    [Fact]
    public void ExportAlarms_FormatsHeaderAndRowsWithInvariantCulture()
    {
        var triggeredAt = new DateTimeOffset(2026, 12, 30, 0, 15, 0, TimeSpan.Zero);
        var alarm = new AlarmDto(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            "CNC-01",
            "CNC Milling, Bay 1",
            "TEMP_CRITICAL",
            "TemperatureC",
            "=High Temp",
            "Exceeded critical threshold",
            AlarmSeverity.Critical,
            AlarmStatus.Active,
            88.5,
            85.0,
            triggeredAt,
            null,
            null,
            null);

        var csv = CsvExporter.ExportAlarms([alarm]);
        var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Id,MachineCode,MachineName,Code,", lines[0]);
        Assert.Contains("\"CNC Milling, Bay 1\"", lines[1]);
        Assert.Contains("'=High Temp", lines[1]);
        Assert.Contains("88.50,85.00", lines[1]);
    }

    [Fact]
    public void ExportTelemetry_FormatsHeaderAndNumericColumns()
    {
        var ts = new DateTimeOffset(2026, 12, 30, 0, 20, 0, TimeSpan.Zero);
        var point = new MachineTelemetryDto(
            42,
            Guid.NewGuid(),
            "LASER-01",
            ts,
            51.25,
            6.5,
            2400.0,
            1.75,
            18.4,
            1250,
            412.5,
            MachineStatus.Running);

        var csv = CsvExporter.ExportTelemetry([point]);
        var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Id,MachineCode,Timestamp,Status,TemperatureC,", lines[0]);
        Assert.Equal("42,LASER-01,2026-12-30T00:20:00.0000000+00:00,Running,51.25,6.50,2400.00,1.75,18.40,1250,412.50", lines[1]);
    }

    [Fact]
    public void ExportAuditLogs_FormatsHeaderAndSanitizesDetails()
    {
        var ts = new DateTimeOffset(2026, 12, 31, 21, 0, 0, TimeSpan.Zero);
        var entry = new AuditLogDto(
            7,
            "admin",
            "MachineCommand",
            "Machine",
            "CNC-01",
            "=Start, \"line 1\"",
            ts);

        var csv = CsvExporter.ExportAuditLogs([entry]);
        var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.Equal("Id,Timestamp,Username,Action,EntityType,EntityId,Details", lines[0]);
        Assert.Contains("7,2026-12-31T21:00:00.0000000+00:00,admin,MachineCommand,Machine,CNC-01,\"'=Start, \"\"line 1\"\"\"", lines[1]);
    }
}
