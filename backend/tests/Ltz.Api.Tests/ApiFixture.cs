using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Ltz.Api;
using Ltz.Contracts;
using Ltz.Ingest.Core;
using Ltz.Ingest.Tests;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MQTTnet;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Ltz.Api.Tests;

[CollectionDefinition("api")]
public class ApiCollection : ICollectionFixture<ApiFixture>;

/// <summary>TimescaleDB with the real migrations, Mosquitto, and the API running in memory against both.</summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Key = "test-key";
    public const string Vehicle = "testveh";

    private readonly DbFixture _db = new();
    private readonly IContainer _mqtt = new ContainerBuilder("eclipse-mosquitto:2.0.20")
        .WithPortBinding(1883, true)
        .WithCommand("mosquitto", "-c", "/mosquitto-no-auth.conf") // shipped in the image: anonymous, listener 1883
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("running"))
        .Build();

    public NpgsqlDataSource Db => _db.Db;
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public string MqttHost => _mqtt.Hostname;
    public int MqttPort => _mqtt.GetMappedPublicPort(1883);

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_db.InitializeAsync(), _mqtt.StartAsync());
        Factory = Host(Key);
    }

    /// <summary>A new API instance (own MQTT subscription) on the same database and broker.</summary>
    public WebApplicationFactory<Program> Host(string uploadKey, params (string Key, string Value)[] extra) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("ConnectionStrings:Telemetry", _db.ConnectionString);
        b.UseSetting("Mqtt:Host", MqttHost);
        b.UseSetting("Mqtt:Port", MqttPort.ToString());
        b.UseSetting("Api:UploadKey", uploadKey);
        b.UseSetting("Ingest:VehiclesPath", RepoPath("vehicles"));
        foreach (var (k, v) in extra) b.UseSetting(k, v);
    });

    public static string RepoPath(string dir)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, dir))) d = d.Parent;
        return Path.Combine(d!.FullName, dir);
    }

    /// <summary>Parses with the API's own parser and writes like the MQTT worker would (source "live").</summary>
    public async Task IngestAsync(string kind, string[] json, string device = Env.Device, string vehicle = Vehicle)
    {
        var parser = Factory.Services.GetRequiredService<MessageParser>();
        var batch = json.Select(j => parser.Parse($"{vehicle}/{device}/{kind}", System.Text.Encoding.UTF8.GetBytes(j))!).ToList();
        await Factory.Services.GetRequiredService<BatchWriter>().FlushAsync(batch);
    }

    public async Task<IMqttClient> MqttClient()
    {
        var c = new MqttClientFactory().CreateMqttClient();
        await c.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer(MqttHost, MqttPort).Build());
        return c;
    }

    public static Task Publish(IMqttClient c, string topic, string payload, bool retain = false) => c.PublishAsync(
        new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).WithRetainFlag(retain)
            .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce).Build());

    public async Task RefreshAggregates()
    {
        foreach (var cagg in new[] { "telemetry_1s", "telemetry_1m" })
        {
            await using var cmd = Db.CreateCommand($"CALL refresh_continuous_aggregate('{cagg}', NULL, NULL)");
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _mqtt.DisposeAsync();
        await _db.DisposeAsync();
    }
}
