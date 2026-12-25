using Microsoft.AspNetCore.SignalR;
using SmartFactory.Application.DTOs;
using SmartFactory.Application.Interfaces;

namespace SmartFactory.Api.Hubs;

public sealed class FactoryHub : Hub
{
    public Task SubscribeToMachine(string machineCode) =>
        Groups.AddToGroupAsync(Context.ConnectionId, $"machine:{machineCode}");

    public Task UnsubscribeFromMachine(string machineCode) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"machine:{machineCode}");
}

public sealed class SignalRNotificationService(IHubContext<FactoryHub> hubContext) : IRealtimeNotificationService
{
    public Task BroadcastTelemetryAsync(MachineTelemetryDto telemetry, CancellationToken ct = default) =>
        hubContext.Clients.All.SendAsync("TelemetryUpdated", telemetry, ct);

    public Task BroadcastMachineUpdatedAsync(MachineSummaryDto machine, CancellationToken ct = default) =>
        hubContext.Clients.All.SendAsync("MachineUpdated", machine, ct);

    public Task BroadcastAlarmAsync(AlarmDto alarm, CancellationToken ct = default) =>
        hubContext.Clients.All.SendAsync("AlarmTriggered", alarm, ct);

    public Task BroadcastEventAsync(MachineEventDto machineEvent, CancellationToken ct = default) =>
        hubContext.Clients.All.SendAsync("MachineEventLogged", machineEvent, ct);

    public Task BroadcastDashboardAsync(DashboardOverviewDto overview, CancellationToken ct = default) =>
        hubContext.Clients.All.SendAsync("DashboardUpdated", overview, ct);
}
