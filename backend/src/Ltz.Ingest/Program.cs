using System.Threading.Channels;
using Ltz.Contracts;
using Ltz.Ingest;
using Ltz.Ingest.Core;
using Npgsql;
using OpenTelemetry.Metrics;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddJsonConsole();

var options = builder.Configuration.GetSection(IngestOptions.Section).Get<IngestOptions>() ?? new IngestOptions();
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(NpgsqlDataSource.Create(
    builder.Configuration.GetConnectionString("Telemetry") ?? throw new InvalidOperationException("ConnectionStrings:Telemetry is not set")));
builder.Services.AddSingleton(Channel.CreateBounded<IngestMessage>(
    new BoundedChannelOptions(options.QueueCapacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true }));
builder.Services.AddSingleton(sp =>
{
    var m = new IngestMetrics();
    m.QueueDepth = () => sp.GetRequiredService<Channel<IngestMessage>>().Reader.Count;
    return m;
});
builder.Services.AddSingleton<MessageParser>();
builder.Services.AddSingleton<VehicleProfiles>();
builder.Services.AddSingleton<SessionCloser>();
builder.Services.AddSingleton<BatchWriter>();

// registration order matters: hosted services stop in reverse, so MqttWorker stops (and completes the channel) before WriterService drains it
builder.Services.AddHostedService<WriterService>();
builder.Services.AddHostedService<IdleSessionService>();
builder.Services.AddSingleton<MqttWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MqttWorker>());

var otel = builder.Services.AddOpenTelemetry().WithMetrics(m => m.AddMeter(IngestMetrics.MeterName));
if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
    otel.WithMetrics(m => m.AddOtlpExporter());

var app = builder.Build();
app.MapGet("/health", async (NpgsqlDataSource db, MqttWorker mqtt) =>
{
    if (!mqtt.IsConnected) return Results.Json(new { status = "unhealthy", reason = "mqtt disconnected" }, statusCode: 503);
    try
    {
        await using var cmd = db.CreateCommand("SELECT 1");
        await cmd.ExecuteScalarAsync();
    }
    catch (Exception) { return Results.Json(new { status = "unhealthy", reason = "db unreachable" }, statusCode: 503); }
    return Results.Ok(new { status = "healthy" });
});
app.Run();
