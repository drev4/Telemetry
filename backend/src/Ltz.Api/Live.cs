using System.Buffers;
using System.Collections.Concurrent;
using System.Text.Json;
using Ltz.Contracts;
using Ltz.Ingest.Core;
using Microsoft.AspNetCore.SignalR;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace Ltz.Api;

/// <summary>One group per device; clients call Subscribe(deviceId).</summary>
public sealed class LiveHub : Hub
{
    public Task Subscribe(string deviceId) => Groups.AddToGroupAsync(Context.ConnectionId, Id(deviceId));
    public Task Unsubscribe(string deviceId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Id(deviceId));
    private static string Id(string s) => MessageParser.IsId(s) ? s : throw new HubException("invalid device id");
}

/// <summary>Last status per device (the broker resends the retained one on every subscribe).</summary>
public sealed class StatusCache
{
    private readonly ConcurrentDictionary<string, StatusMessage> _last = new();
    public void Set(StatusMessage s) => _last[s.Device] = s;
    public StatusMessage? Get(string device) => _last.GetValueOrDefault(device);
}

/// <summary>
/// Own MQTT subscription (ADR 005): clean session, random client id suffix. Valid messages are pushed to the
/// SignalR group of their device; nothing is deduplicated or stored here.
/// </summary>
public sealed class LiveMqttService(
    IConfiguration config, MessageParser parser, IHubContext<LiveHub> hub, StatusCache statuses, ILogger<LiveMqttService> log)
    : BackgroundService
{
    private static readonly string[] Topics = ["+/+/telemetry", "+/+/events", "+/+/status"];
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();

    public bool IsConnected => _client.IsConnected;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        _client.ApplicationMessageReceivedAsync += async e =>
        {
            try
            {
                var msg = parser.Parse(e.ApplicationMessage.Topic, e.ApplicationMessage.Payload.ToArray());
                if (msg is not null) await Push(msg, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Pushing a live message failed");
            }
        };

        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(config["Mqtt:Host"], config.GetValue("Mqtt:Port", 1883))
            .WithCredentials(config["Mqtt:Username"], config["Mqtt:Password"])
            .WithClientId($"{config["Mqtt:ClientId"]}-{Guid.NewGuid().ToString("N")[..8]}")
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithCleanSession()
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
            .Build();
        var subscribe = new MqttClientSubscribeOptionsBuilder();
        foreach (var t in Topics) subscribe.WithTopicFilter(t, MqttQualityOfServiceLevel.AtLeastOnce);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!_client.IsConnected)
                {
                    try
                    {
                        await _client.ConnectAsync(options, ct);
                        await _client.SubscribeAsync(subscribe.Build(), ct);
                        log.LogInformation("Live MQTT connected and subscribed to {Topics}", string.Join(", ", Topics));
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        log.LogWarning("Live MQTT connect failed ({Error}); retrying in 5 s", e.Message);
                        await Task.Delay(TimeSpan.FromSeconds(5), ct);
                        continue;
                    }
                }
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_client.IsConnected) await _client.DisconnectAsync();
        }
    }

    private Task Push(IngestMessage msg, CancellationToken ct)
    {
        switch (msg)
        {
            case TelemetryMessage t:
                // value with the latest offset per signal
                var values = t.Samples.GroupBy(s => s.Signal).ToDictionary(g => g.Key, g => g.MaxBy(s => s.OffsetMs)!.Value);
                return hub.Clients.Group(t.Device).SendAsync("telemetry", new { device = t.Device, session = t.Session, ts = t.T0, values }, ct);
            case EventMessage e:
                var detail = e.DetailJson is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(e.DetailJson);
                return hub.Clients.Group(e.Device).SendAsync("event",
                    new { v = 1, device = e.Device, session = e.Session, seq = e.Seq, ts = e.Ts, type = e.Type, severity = e.Severity, value = e.Value, detail }, ct);
            case StatusMessage s:
                statuses.Set(s);
                return hub.Clients.Group(s.Device).SendAsync("status",
                    new { v = 1, device = s.Device, online = s.Online, fw = s.Fw, session = s.Session, ts = s.Ts }, ct);
            default:
                return Task.CompletedTask;
        }
    }
}
