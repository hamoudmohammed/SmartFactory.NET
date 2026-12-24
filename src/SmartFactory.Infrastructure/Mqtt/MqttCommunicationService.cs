using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Protocol;
using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Application.Interfaces;

namespace SmartFactory.Infrastructure.Mqtt;

/// <summary>
/// Thread-safe MQTTnet v5 client with automatic exponential-backoff reconnection,
/// subscription restoration, and structured error handling.
/// </summary>
public sealed class MqttCommunicationService : IMqttCommunicationService, IAsyncDisposable
{
    private readonly MqttOptions _options;
    private readonly ILogger<MqttCommunicationService> _logger;
    private readonly IMqttClient _client;
    private readonly ConcurrentDictionary<string, byte> _subscriptions = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _connectLock = new(1, 1);

    private CancellationTokenSource? _reconnectLoopCts;
    private Task? _reconnectLoopTask;
    private volatile bool _isStopping;

    public MqttCommunicationService(IOptions<MqttOptions> options, ILogger<MqttCommunicationService> logger)
    {
        _options = options.Value;
        _logger = logger;

        var factory = new MqttClientFactory();
        _client = factory.CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += HandleIncomingMessageAsync;
        _client.DisconnectedAsync += HandleDisconnectedAsync;
    }

    public bool IsConnected => _client.IsConnected;

    public event Func<string, string, CancellationToken, Task>? MessageReceived;

    public async Task StartAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("MQTT communication is disabled via configuration.");
            return;
        }

        _isStopping = false;
        _reconnectLoopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        await TryConnectOnceAsync(_reconnectLoopCts.Token);
        _reconnectLoopTask = Task.Run(() => RunReconnectMonitorAsync(_reconnectLoopCts.Token), CancellationToken.None);
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        _isStopping = true;

        if (_reconnectLoopCts is not null)
        {
            await _reconnectLoopCts.CancelAsync();
        }

        if (_reconnectLoopTask is not null)
        {
            try
            {
                await _reconnectLoopTask.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
            }
        }

        if (_client.IsConnected)
        {
            try
            {
                await _client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder()
                    .WithReason(MqttClientDisconnectOptionsReason.NormalDisconnection)
                    .Build(), ct);
                _logger.LogInformation("Disconnected cleanly from MQTT broker {Host}:{Port}.", _options.Host, _options.Port);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error while disconnecting from MQTT broker.");
            }
        }
    }

    public async Task SubscribeAsync(string topicFilter, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topicFilter);
        _subscriptions[topicFilter] = 0;

        if (!_client.IsConnected)
        {
            return;
        }

        try
        {
            await _client.SubscribeAsync(new MqttTopicFilterBuilder()
                .WithTopic(topicFilter)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .Build(), ct);
            _logger.LogInformation("Subscribed to MQTT topic filter '{TopicFilter}'.", topicFilter);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to subscribe to MQTT topic '{TopicFilter}'. Will retry upon reconnect.", topicFilter);
        }
    }

    public async Task PublishAsync<T>(string topic, T payload, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);

        if (!_options.Enabled || !_client.IsConnected)
        {
            return;
        }

        var json = payload is string raw ? raw : MqttMessageSerializer.Serialize(payload);
        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(json)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();

        try
        {
            await _client.PublishAsync(message, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to publish MQTT message to topic '{Topic}'.", topic);
        }
    }

    private async Task TryConnectOnceAsync(CancellationToken ct)
    {
        await _connectLock.WaitAsync(ct);
        try
        {
            if (_client.IsConnected || _isStopping)
            {
                return;
            }

            var clientId = $"{_options.ClientIdPrefix}-{Environment.MachineName}-{Guid.NewGuid().ToString("N")[..8]}";
            var builder = new MqttClientOptionsBuilder()
                .WithClientId(clientId)
                .WithTcpServer(_options.Host, _options.Port)
                .WithCleanSession()
                .WithTimeout(TimeSpan.FromSeconds(5));

            if (!string.IsNullOrWhiteSpace(_options.Username))
            {
                builder.WithCredentials(_options.Username, _options.Password ?? string.Empty);
            }

            if (_options.UseTls)
            {
                builder.WithTlsOptions(new MqttClientTlsOptions { UseTls = true });
            }

            var result = await _client.ConnectAsync(builder.Build(), ct);
            if (result.ResultCode == MqttClientConnectResultCode.Success)
            {
                _logger.LogInformation("Connected to MQTT broker at {Host}:{Port} as {ClientId}.",
                    _options.Host, _options.Port, clientId);
                await RestoreSubscriptionsAsync(ct);
            }
            else
            {
                _logger.LogWarning("MQTT broker refused connection with reason {ReasonCode}: {ReasonString}.",
                    result.ResultCode, result.ReasonString);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning("MQTT connection attempt to {Host}:{Port} failed: {Message}",
                _options.Host, _options.Port, ex.Message);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private async Task RestoreSubscriptionsAsync(CancellationToken ct)
    {
        foreach (var topicFilter in _subscriptions.Keys)
        {
            await SubscribeAsync(topicFilter, ct);
        }
    }

    private async Task RunReconnectMonitorAsync(CancellationToken ct)
    {
        var attempt = 0;
        var baseDelay = Math.Max(1, _options.ReconnectBaseDelaySeconds);
        var maxDelay = Math.Max(baseDelay, _options.ReconnectMaxDelaySeconds);

        while (!ct.IsCancellationRequested && !_isStopping)
        {
            if (_client.IsConnected)
            {
                attempt = 0;
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            var delaySeconds = Math.Min(maxDelay, baseDelay * Math.Pow(2, Math.Min(attempt, 5)));
            attempt++;

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (!_isStopping && !_client.IsConnected)
            {
                await TryConnectOnceAsync(ct);
            }
        }
    }

    private Task HandleDisconnectedAsync(MqttClientDisconnectedEventArgs args)
    {
        if (!_isStopping)
        {
            _logger.LogWarning("MQTT connection lost (Reason: {Reason}). Automatic reconnection monitor active.", args.Reason);
        }
        return Task.CompletedTask;
    }

    private async Task HandleIncomingMessageAsync(MqttApplicationMessageReceivedEventArgs args)
    {
        var handler = MessageReceived;
        if (handler is null)
        {
            return;
        }

        var topic = args.ApplicationMessage.Topic;
        var payload = Encoding.UTF8.GetString(args.ApplicationMessage.Payload);

        try
        {
            await handler.Invoke(topic, payload, _reconnectLoopCts?.Token ?? CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception while processing MQTT message on topic '{Topic}'.", topic);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _reconnectLoopCts?.Dispose();
        _connectLock.Dispose();
        _client.Dispose();
    }
}
