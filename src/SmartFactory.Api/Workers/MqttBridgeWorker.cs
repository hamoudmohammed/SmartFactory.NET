using Microsoft.EntityFrameworkCore;
using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Application.Interfaces;
using SmartFactory.Domain.Enums;
using SmartFactory.Infrastructure.Persistence;

namespace SmartFactory.Api.Workers;

/// <summary>
/// Bridges MQTT industrial telemetry/status streams into application services and SignalR broadcasts.
/// Also provides an optional local fallback tick loop when MQTT broker is unavailable in standalone dev mode.
/// </summary>
public sealed class MqttBridgeWorker(
    IMqttCommunicationService mqtt,
    IServiceScopeFactory scopeFactory,
    IRealtimeNotificationService realtime,
    IConfiguration configuration,
    ILogger<MqttBridgeWorker> logger) : BackgroundService
{
    private readonly Random _fallbackRng = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        mqtt.MessageReceived += HandleMqttMessageAsync;
        await mqtt.SubscribeAsync(MqttTopics.AllTelemetryWildcard, stoppingToken);
        await mqtt.SubscribeAsync(MqttTopics.AllStatusWildcard, stoppingToken);
        await mqtt.StartAsync(stoppingToken);

        var runFallback = configuration.GetValue("Simulation:RunEmbeddedFallback", false);
        var intervalMs = Math.Clamp(configuration.GetValue("Simulation:BroadcastIntervalMs", 2500), 1000, 15000);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(intervalMs));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (runFallback && !mqtt.IsConnected)
                {
                    await RunEmbeddedSimulationStepAsync(TimeSpan.FromMilliseconds(intervalMs), stoppingToken);
                }

                await BroadcastDashboardOverviewAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("MQTT bridge worker stopping gracefully.");
        }
        finally
        {
            mqtt.MessageReceived -= HandleMqttMessageAsync;
            await mqtt.StopAsync(CancellationToken.None);
        }
    }

    private async Task HandleMqttMessageAsync(string topic, string payload, CancellationToken ct)
    {
        var machineCode = MqttTopics.ExtractMachineCode(topic);
        if (string.IsNullOrWhiteSpace(machineCode))
        {
            logger.LogWarning("Ignoring MQTT message on unrecognized topic '{Topic}'.", topic);
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var machineService = scope.ServiceProvider.GetRequiredService<IMachineService>();

        if (topic.EndsWith("/telemetry", StringComparison.OrdinalIgnoreCase))
        {
            var parsed = MqttMessageSerializer.TryDeserializeTelemetry(payload, machineCode);
            if (!parsed.IsValid || parsed.Payload is null)
            {
                logger.LogWarning("Dropped invalid telemetry payload on '{Topic}': {Error}", topic, parsed.ErrorMessage);
                return;
            }

            await machineService.IngestTelemetryAsync(parsed.Payload, ct);
        }
        else if (topic.EndsWith("/status", StringComparison.OrdinalIgnoreCase))
        {
            var parsed = MqttMessageSerializer.TryDeserializeStatus(payload, machineCode);
            if (!parsed.IsValid || parsed.Payload is null)
            {
                logger.LogWarning("Dropped invalid status payload on '{Topic}': {Error}", topic, parsed.ErrorMessage);
                return;
            }

            await machineService.IngestStatusUpdateAsync(parsed.Payload, ct);
        }
    }

    private async Task RunEmbeddedSimulationStepAsync(TimeSpan delta, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SmartFactoryDbContext>();
            var machineService = scope.ServiceProvider.GetRequiredService<IMachineService>();

            var machines = await db.Machines.AsNoTracking().ToListAsync(ct);
            var now = DateTimeOffset.UtcNow;

            foreach (var machine in machines)
            {
                var isRunning = machine.Status is MachineStatus.Running or MachineStatus.Warning;
                var noise = (_fallbackRng.NextDouble() - 0.5) * 2.0;

                var temp = isRunning
                    ? Math.Clamp(machine.LastTemperatureC + noise * 0.65, 32.0, machine.CriticalTemperatureC - 2.0)
                    : Math.Max(22.0, machine.LastTemperatureC - 0.35);
                var pressure = isRunning
                    ? Math.Max(0.5, machine.TargetPressureBar + noise * Math.Max(0.4, machine.TargetPressureBar * 0.015))
                    : 0.0;
                var rpm = isRunning
                    ? Math.Max(0, machine.TargetRpm + noise * (machine.TargetRpm * 0.01))
                    : 0.0;
                var vibration = isRunning
                    ? Math.Max(0.3, machine.LastVibrationMmS + noise * 0.18)
                    : 0.15;
                var power = isRunning
                    ? Math.Max(2.0, machine.LastPowerConsumptionKw + noise * 0.6)
                    : 0.9;
                var produced = isRunning && _fallbackRng.NextDouble() < (delta.TotalSeconds / Math.Max(3.0, machine.IdealCycleTimeSeconds))
                    ? machine.TotalProductionCount + 1
                    : machine.TotalProductionCount;

                var msg = new TelemetryMqttMessage(
                    machine.Code,
                    now,
                    Math.Round(temp, 2),
                    Math.Round(pressure, 2),
                    Math.Round(rpm, 1),
                    Math.Round(vibration, 2),
                    Math.Round(power, 2),
                    produced,
                    Math.Round(machine.TotalOperatingHours + (isRunning ? delta.TotalHours : 0), 4),
                    machine.Status,
                    machine.SafetyDoorClosed,
                    machine.EmergencyStopEngaged,
                    machine.MaintenanceLockoutActive);

                await machineService.IngestTelemetryAsync(msg, ct);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Embedded fallback simulation step encountered a transient error.");
        }
    }

    private async Task BroadcastDashboardOverviewAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var dashboardService = scope.ServiceProvider.GetRequiredService<IDashboardService>();
            var overview = await dashboardService.GetOverviewAsync(ct);
            await realtime.BroadcastDashboardAsync(overview, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Dashboard broadcast skipped due to transient error.");
        }
    }
}
