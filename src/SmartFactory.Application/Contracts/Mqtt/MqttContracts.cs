using System.Text.Json;
using System.Text.Json.Serialization;
using SmartFactory.Domain.Enums;

namespace SmartFactory.Application.Contracts.Mqtt;

public static class MqttTopics
{
    public const string RootPrefix = "smartfactory/machines";
    public const string AllTelemetryWildcard = "smartfactory/machines/+/telemetry";
    public const string AllStatusWildcard = "smartfactory/machines/+/status";
    public const string AllCommandsWildcard = "smartfactory/machines/+/commands";

    public static string Telemetry(string machineCode) => $"{RootPrefix}/{machineCode}/telemetry";
    public static string Status(string machineCode) => $"{RootPrefix}/{machineCode}/status";
    public static string Commands(string machineCode) => $"{RootPrefix}/{machineCode}/commands";

    public static string? ExtractMachineCode(string topic)
    {
        if (string.IsNullOrWhiteSpace(topic))
        {
            return null;
        }

        var segments = topic.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Expected: smartfactory / machines / {machineCode} / {channel}
        if (segments.Length == 4 &&
            segments[0].Equals("smartfactory", StringComparison.OrdinalIgnoreCase) &&
            segments[1].Equals("machines", StringComparison.OrdinalIgnoreCase))
        {
            return segments[2];
        }

        return null;
    }
}

public sealed record TelemetryMqttMessage(
    string MachineCode,
    DateTimeOffset Timestamp,
    double TemperatureC,
    double PressureBar,
    double MotorSpeedRpm,
    double VibrationMmS,
    double PowerConsumptionKw,
    long ProductionCount,
    double OperatingTimeHours,
    MachineStatus Status,
    bool SafetyDoorClosed,
    bool EmergencyStopEngaged,
    bool MaintenanceLockoutActive);

public sealed record StatusMqttMessage(
    string MachineCode,
    MachineStatus PreviousStatus,
    MachineStatus NewStatus,
    string Reason,
    string? TriggeredBy,
    DateTimeOffset Timestamp);

public sealed record MachineCommandMqttMessage(
    Guid CommandId,
    string MachineCode,
    MachineCommandType CommandType,
    string RequestedBy,
    DateTimeOffset Timestamp,
    double? TargetRpm = null,
    double? TargetPressureBar = null,
    string? FaultCode = null,
    bool? SafetyDoorClosed = null,
    string? Notes = null);

public sealed record MqttParseResult<T>(bool IsValid, T? Payload, string? ErrorMessage)
{
    public static MqttParseResult<T> Ok(T payload) => new(true, payload, null);
    public static MqttParseResult<T> Fail(string error) => new(false, default, error);
}

public static class MqttMessageSerializer
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Serialize<T>(T message) => JsonSerializer.Serialize(message, JsonOptions);

    public static MqttParseResult<TelemetryMqttMessage> TryDeserializeTelemetry(string payload, string? topicMachineCode = null)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return MqttParseResult<TelemetryMqttMessage>.Fail("Telemetry payload is empty.");
        }

        try
        {
            var message = JsonSerializer.Deserialize<TelemetryMqttMessage>(payload, JsonOptions);
            if (message is null)
            {
                return MqttParseResult<TelemetryMqttMessage>.Fail("Telemetry payload deserialized to null.");
            }

            if (string.IsNullOrWhiteSpace(message.MachineCode))
            {
                return MqttParseResult<TelemetryMqttMessage>.Fail("MachineCode is required in telemetry payload.");
            }

            if (!string.IsNullOrWhiteSpace(topicMachineCode) &&
                !topicMachineCode.Equals(message.MachineCode, StringComparison.OrdinalIgnoreCase))
            {
                return MqttParseResult<TelemetryMqttMessage>.Fail(
                    $"MachineCode mismatch: topic '{topicMachineCode}' vs payload '{message.MachineCode}'.");
            }

            return MqttParseResult<TelemetryMqttMessage>.Ok(message);
        }
        catch (JsonException ex)
        {
            return MqttParseResult<TelemetryMqttMessage>.Fail($"Malformed JSON telemetry payload: {ex.Message}");
        }
    }

    public static MqttParseResult<StatusMqttMessage> TryDeserializeStatus(string payload, string? topicMachineCode = null)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return MqttParseResult<StatusMqttMessage>.Fail("Status payload is empty.");
        }

        try
        {
            var message = JsonSerializer.Deserialize<StatusMqttMessage>(payload, JsonOptions);
            if (message is null || string.IsNullOrWhiteSpace(message.MachineCode))
            {
                return MqttParseResult<StatusMqttMessage>.Fail("Status payload is missing MachineCode.");
            }

            if (!string.IsNullOrWhiteSpace(topicMachineCode) &&
                !topicMachineCode.Equals(message.MachineCode, StringComparison.OrdinalIgnoreCase))
            {
                return MqttParseResult<StatusMqttMessage>.Fail(
                    $"MachineCode mismatch: topic '{topicMachineCode}' vs payload '{message.MachineCode}'.");
            }

            return MqttParseResult<StatusMqttMessage>.Ok(message);
        }
        catch (JsonException ex)
        {
            return MqttParseResult<StatusMqttMessage>.Fail($"Malformed JSON status payload: {ex.Message}");
        }
    }

    public static MqttParseResult<MachineCommandMqttMessage> TryDeserializeCommand(string payload, string? topicMachineCode = null)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return MqttParseResult<MachineCommandMqttMessage>.Fail("Command payload is empty.");
        }

        try
        {
            var message = JsonSerializer.Deserialize<MachineCommandMqttMessage>(payload, JsonOptions);
            if (message is null || string.IsNullOrWhiteSpace(message.MachineCode))
            {
                return MqttParseResult<MachineCommandMqttMessage>.Fail("Command payload is missing MachineCode.");
            }

            if (!Enum.IsDefined(message.CommandType))
            {
                return MqttParseResult<MachineCommandMqttMessage>.Fail($"Unsupported command type: {message.CommandType}.");
            }

            if (!string.IsNullOrWhiteSpace(topicMachineCode) &&
                !topicMachineCode.Equals(message.MachineCode, StringComparison.OrdinalIgnoreCase))
            {
                return MqttParseResult<MachineCommandMqttMessage>.Fail(
                    $"MachineCode mismatch: topic '{topicMachineCode}' vs payload '{message.MachineCode}'.");
            }

            return MqttParseResult<MachineCommandMqttMessage>.Ok(message);
        }
        catch (JsonException ex)
        {
            return MqttParseResult<MachineCommandMqttMessage>.Fail($"Malformed JSON command payload: {ex.Message}");
        }
    }
}
