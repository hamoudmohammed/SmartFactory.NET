namespace SmartFactory.Infrastructure.Mqtt;

public sealed class MqttOptions
{
    public const string SectionName = "Mqtt";

    public bool Enabled { get; set; } = true;
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1883;
    public string ClientIdPrefix { get; set; } = "smartfactory";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool UseTls { get; set; }
    public int ReconnectBaseDelaySeconds { get; set; } = 2;
    public int ReconnectMaxDelaySeconds { get; set; } = 30;
}
