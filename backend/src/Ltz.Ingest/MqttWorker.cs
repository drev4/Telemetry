using System.Buffers;
using System.Threading.Channels;
using Ltz.Contracts;
using Ltz.Ingest.Core;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace Ltz.Ingest;

/// <summary>
/// Subscribes to the broker with a persistent session (QoS 1 messages queued while we are down are redelivered),
/// parses each message and hands it to the writer through a bounded channel.
/// </summary>
public sealed class MqttWorker(
    IConfiguration config, MessageParser parser, Channel<IngestMessage> channel, ILogger<MqttWorker> log) : BackgroundService
{
    private static readonly string[] Topics = ["+/+/telemetry", "+/+/events", "+/+/status", "+/+/rider"];
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();

    public bool IsConnected => _client.IsConnected;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        _client.ApplicationMessageReceivedAsync += async e =>
        {
            var msg = parser.Parse(e.ApplicationMessage.Topic, e.ApplicationMessage.Payload.ToArray());
            // Wait mode: a full queue blocks the handler, so the broker stops getting acks (backpressure)
            // shortcut: messages inside the channel are lost if the process crashes; the SD upload recovers them
            if (msg is not null) await channel.Writer.WriteAsync(msg, ct);
        };

        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(config["Mqtt:Host"], config.GetValue("Mqtt:Port", 1883))
            .WithCredentials(config["Mqtt:Username"], config["Mqtt:Password"])
            .WithClientId(config["Mqtt:ClientId"])
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithCleanSession(false)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
            .Build();
        var subscribe = new MqttClientSubscribeOptionsBuilder();
        foreach (var t in Topics) subscribe.WithTopicFilter(t, MqttQualityOfServiceLevel.AtLeastOnce);

        var delay = TimeSpan.FromSeconds(1);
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
                        log.LogInformation("MQTT connected and subscribed to {Topics}", string.Join(", ", Topics));
                        delay = TimeSpan.FromSeconds(1);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        log.LogWarning("MQTT connect failed ({Error}); retrying in {Delay}", e.Message, delay);
                        await Task.Delay(delay, ct);
                        delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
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
            channel.Writer.TryComplete(); // lets BatchWriter drain and stop
        }
    }
}
