using System.Threading.Channels;
using Ltz.Contracts;
using Ltz.Ingest;
using Ltz.Ingest.Core;
using Npgsql;
using OpenTelemetry.Metrics;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddJsonConsole();

builder.Services.AddIngestCore(builder.Configuration);
builder.Services.AddSingleton(sp => Channel.CreateBounded<IngestMessage>(
    new BoundedChannelOptions(sp.GetRequiredService<IngestOptions>().QueueCapacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true }));

// registration order matters: hosted services stop in reverse, so MqttWorker stops (and completes the channel) before WriterService drains it
builder.Services.AddHostedService<WriterService>();
builder.Services.AddHostedService<IdleSessionService>();
builder.Services.AddSingleton<MqttWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MqttWorker>());

var otel = builder.Services.AddOpenTelemetry().WithMetrics(m => m.AddMeter(IngestMetrics.MeterName));
if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
    otel.WithMetrics(m => m.AddOtlpExporter());

var app = builder.Build();
app.Services.GetRequiredService<IngestMetrics>().QueueDepth = () => app.Services.GetRequiredService<Channel<IngestMessage>>().Reader.Count;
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
