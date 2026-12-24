using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Application.Interfaces;
using SmartFactory.Simulator.Simulation;

namespace SmartFactory.Simulator.Workers;

public sealed class SimulatorOptions
{
    public const string SectionName = "Simulator";
    public int PublishIntervalMs { get; set; } = 1500;
}

public sealed class SimulatorWorker(
    FactorySimulatorEngine engine,
    IMqttCommunicationService mqtt,
    IOptions<SimulatorOptions> options,
    ILogger<SimulatorWorker> logger) : BackgroundService
{
    private readonly SimulatorOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("SmartFactory.NET Machine Simulator starting with {MachineCount} simulated machines.",
            engine.Machines.Count);

        mqtt.MessageReceived += HandleMqttCommandAsync;
        await mqtt.SubscribeAsync(MqttTopics.AllCommandsWildcard, stoppingToken);
        await mqtt.StartAsync(stoppingToken);

        var interval = TimeSpan.FromMilliseconds(Math.Clamp(_options.PublishIntervalMs, 250, 10000));
        using var timer = new PeriodicTimer(interval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var tickOutputs = engine.TickAll(interval);
                foreach (var output in tickOutputs)
                {
                    await mqtt.PublishAsync(MqttTopics.Telemetry(output.Telemetry.MachineCode), output.Telemetry, stoppingToken);

                    if (output.StatusChanged is not null)
                    {
                        logger.LogInformation("Machine {Code} transitioned {From} -> {To}: {Reason}",
                            output.StatusChanged.MachineCode,
                            output.StatusChanged.PreviousStatus,
                            output.StatusChanged.NewStatus,
                            output.StatusChanged.Reason);

                        await mqtt.PublishAsync(MqttTopics.Status(output.StatusChanged.MachineCode), output.StatusChanged, stoppingToken);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("SmartFactory.NET Machine Simulator shutting down gracefully.");
        }
        finally
        {
            mqtt.MessageReceived -= HandleMqttCommandAsync;
            await mqtt.StopAsync(CancellationToken.None);
        }
    }

    private async Task HandleMqttCommandAsync(string topic, string payload, CancellationToken ct)
    {
        var topicCode = MqttTopics.ExtractMachineCode(topic);
        var parseResult = MqttMessageSerializer.TryDeserializeCommand(payload, topicCode);

        if (!parseResult.IsValid || parseResult.Payload is null)
        {
            logger.LogWarning("Rejected invalid MQTT command on topic '{Topic}': {Error}", topic, parseResult.ErrorMessage);
            return;
        }

        var command = parseResult.Payload;
        var outcome = engine.ProcessCommand(command);

        if (outcome.Succeeded)
        {
            logger.LogInformation("Executed command {Command} on {MachineCode} (RequestedBy={User}): {Reason}",
                command.CommandType, command.MachineCode, command.RequestedBy, outcome.Reason);
        }
        else
        {
            logger.LogWarning("Rejected command {Command} on {MachineCode}: {Reason} Interlocks=[{Interlocks}]",
                command.CommandType, command.MachineCode, outcome.Reason, string.Join("; ", outcome.ViolatedInterlocks));
        }

        if (outcome.StatusChanged is not null)
        {
            await mqtt.PublishAsync(MqttTopics.Status(command.MachineCode), outcome.StatusChanged, ct);
        }

        var machine = engine.GetMachine(command.MachineCode);
        if (machine is not null)
        {
            await mqtt.PublishAsync(MqttTopics.Telemetry(command.MachineCode), machine.GetSnapshot(), ct);
        }
    }
}
