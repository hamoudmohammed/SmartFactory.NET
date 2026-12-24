using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Domain.Enums;
using Xunit;

namespace SmartFactory.UnitTests.Mqtt;

public class MqttMessageSerializerTests
{
    [Theory]
    [InlineData("smartfactory/machines/CNC-01/telemetry", "CNC-01")]
    [InlineData("smartfactory/machines/PRESS-01/commands", "PRESS-01")]
    [InlineData("smartfactory/machines/PACK-01/status", "PACK-01")]
    [InlineData("invalid/topic", null)]
    [InlineData("", null)]
    public void ExtractMachineCode_ParsesStandardIndustrialTopics(string topic, string? expected)
    {
        var actual = MqttTopics.ExtractMachineCode(topic);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TryDeserializeTelemetry_ValidPayload_Succeeds()
    {
        var original = new TelemetryMqttMessage(
            MachineCode: "CNC-01",
            Timestamp: DateTimeOffset.UtcNow,
            TemperatureC: 58.5,
            PressureBar: 8.4,
            MotorSpeedRpm: 11850,
            VibrationMmS: 2.9,
            PowerConsumptionKw: 24.1,
            ProductionCount: 4821,
            OperatingTimeHours: 1245.52,
            Status: MachineStatus.Running,
            SafetyDoorClosed: true,
            EmergencyStopEngaged: false,
            MaintenanceLockoutActive: false);

        var json = MqttMessageSerializer.Serialize(original);
        var parsed = MqttMessageSerializer.TryDeserializeTelemetry(json, "CNC-01");

        Assert.True(parsed.IsValid);
        Assert.NotNull(parsed.Payload);
        Assert.Equal("CNC-01", parsed.Payload.MachineCode);
        Assert.Equal(MachineStatus.Running, parsed.Payload.Status);
        Assert.Equal(58.5, parsed.Payload.TemperatureC);
    }

    [Fact]
    public void TryDeserializeTelemetry_MachineCodeMismatch_FailsValidation()
    {
        var message = new TelemetryMqttMessage(
            "CNC-01", DateTimeOffset.UtcNow, 50, 8, 1000, 1.5, 10, 10, 1,
            MachineStatus.Running, true, false, false);

        var json = MqttMessageSerializer.Serialize(message);
        var parsed = MqttMessageSerializer.TryDeserializeTelemetry(json, "LASER-01");

        Assert.False(parsed.IsValid);
        Assert.Contains("mismatch", parsed.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryDeserializeCommand_MalformedJson_FailsGracefully()
    {
        var parsed = MqttMessageSerializer.TryDeserializeCommand("{ not valid json", "CNC-01");

        Assert.False(parsed.IsValid);
        Assert.Contains("Malformed JSON", parsed.ErrorMessage);
    }

    [Fact]
    public void TryDeserializeCommand_ValidCommand_RoundTripsCorrectly()
    {
        var cmd = new MachineCommandMqttMessage(
            Guid.NewGuid(),
            "PRESS-01",
            MachineCommandType.UpdateParameters,
            "operator",
            DateTimeOffset.UtcNow,
            TargetRpm: 1900,
            TargetPressureBar: 205);

        var json = MqttMessageSerializer.Serialize(cmd);
        var parsed = MqttMessageSerializer.TryDeserializeCommand(json, "PRESS-01");

        Assert.True(parsed.IsValid);
        Assert.Equal(MachineCommandType.UpdateParameters, parsed.Payload!.CommandType);
        Assert.Equal(1900, parsed.Payload.TargetRpm);
        Assert.Equal(205, parsed.Payload.TargetPressureBar);
    }
}
