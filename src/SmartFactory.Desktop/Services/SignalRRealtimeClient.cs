using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using SmartFactory.Application.DTOs;

namespace SmartFactory.Desktop.Services;

public sealed class SignalRRealtimeClient : IAsyncDisposable
{
    private HubConnection? _connection;

    public bool IsConnected => _connection?.State == HubConnectionState.Connected;

    public event Action<MachineTelemetryDto>? TelemetryReceived;
    public event Action<MachineSummaryDto>? MachineUpdated;
    public event Action<AlarmDto>? AlarmTriggered;
    public event Action<MachineEventDto>? MachineEventLogged;
    public event Action<DashboardOverviewDto>? DashboardUpdated;
    public event Action<bool>? ConnectionStateChanged;

    public async Task ConnectAsync(string baseUrl, string accessToken, CancellationToken ct = default)
    {
        await DisconnectAsync();

        var hubUrl = $"{baseUrl.TrimEnd('/')}/hubs/factory";
        _connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, opts =>
            {
                opts.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
            })
            .AddJsonProtocol(opts =>
            {
                opts.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            })
            .WithAutomaticReconnect()
            .Build();

        _connection.On<MachineTelemetryDto>("TelemetryUpdated", t => TelemetryReceived?.Invoke(t));
        _connection.On<MachineSummaryDto>("MachineUpdated", m => MachineUpdated?.Invoke(m));
        _connection.On<AlarmDto>("AlarmTriggered", a => AlarmTriggered?.Invoke(a));
        _connection.On<MachineEventDto>("MachineEventLogged", e => MachineEventLogged?.Invoke(e));
        _connection.On<DashboardOverviewDto>("DashboardUpdated", d => DashboardUpdated?.Invoke(d));

        _connection.Reconnecting += _ =>
        {
            ConnectionStateChanged?.Invoke(false);
            return Task.CompletedTask;
        };
        _connection.Reconnected += _ =>
        {
            ConnectionStateChanged?.Invoke(true);
            return Task.CompletedTask;
        };
        _connection.Closed += _ =>
        {
            ConnectionStateChanged?.Invoke(false);
            return Task.CompletedTask;
        };

        await _connection.StartAsync(ct);
        ConnectionStateChanged?.Invoke(true);
    }

    public async Task DisconnectAsync()
    {
        if (_connection is not null)
        {
            try
            {
                await _connection.StopAsync();
            }
            catch
            {
            }
            await _connection.DisposeAsync();
            _connection = null;
            ConnectionStateChanged?.Invoke(false);
        }
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
