using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Ltz.Contracts;
using Ltz.Ingest.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Ltz.Ingest.Tests;

[CollectionDefinition("db")]
public class DbCollection : ICollectionFixture<DbFixture>;

/// <summary>Real TimescaleDB (same image as docker-compose.yml) with infra/db/migrations applied in order.</summary>
public sealed class DbFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("timescale/timescaledb:2.17.2-pg17").Build();
    public NpgsqlDataSource Db { get; private set; } = null!;
    public string ConnectionString => _pg.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Db = NpgsqlDataSource.Create(_pg.GetConnectionString());
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "infra", "db", "migrations"))) dir = dir.Parent;
        foreach (var f in Directory.GetFiles(Path.Combine(dir!.FullName, "infra", "db", "migrations"), "*.sql").Order())
        {
            await using var cmd = Db.CreateCommand(await File.ReadAllTextAsync(f));
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        await Db.DisposeAsync();
        await _pg.DisposeAsync();
    }
}

public sealed class Probe : IDisposable
{
    private readonly MeterListener _l = new();
    private readonly Dictionary<string, long> _totals = new();

    public Probe()
    {
        _l.InstrumentPublished = (i, l) => { if (i.Meter.Name == IngestMetrics.MeterName) l.EnableMeasurementEvents(i); };
        _l.SetMeasurementEventCallback<long>((i, v, tags, _) =>
        {
            var key = i.Name + (tags.Length > 0 ? "|" + tags[0].Value : "");
            lock (_totals) _totals[key] = _totals.GetValueOrDefault(key) + v;
        });
        _l.Start();
    }

    /// <summary>Total of a counter, e.g. "ingest_samples_filtered_total|rpm".</summary>
    public long this[string key] { get { lock (_totals) return _totals.GetValueOrDefault(key); } }
    public void Dispose() => _l.Dispose();
}

public sealed class Env : IDisposable
{
    public static readonly Dictionary<string, SignalRange> Ranges = new()
    {
        ["rpm"] = new() { Min = 0, Max = 20000 }, ["speed_kmh"] = new() { Min = 0, Max = 300 },
        ["temp_engine_c"] = new() { Min = -50, Max = 400 }, ["temp_egt_c"] = new() { Min = -50, Max = 1400 },
        ["accel_x_g"] = new() { Min = -32, Max = 32 }, ["accel_y_g"] = new() { Min = -32, Max = 32 },
        ["accel_z_g"] = new() { Min = -32, Max = 32 },
    };

    public const string Vehicle = "testveh", Device = "dev-1";
    public const long T0 = 1_767_225_600_000;

    public readonly string VehiclesDir = Directory.CreateTempSubdirectory("vehicles").FullName;
    public readonly IngestOptions Options;
    public readonly IngestMetrics Metrics = new();
    public readonly Probe Probe = new();
    public readonly MessageParser Parser;
    public readonly SessionCloser Closer;
    public readonly BatchWriter Writer;

    public Env(NpgsqlDataSource db, string? profileYaml = null, int flushRows = 5000)
    {
        Options = new IngestOptions { VehiclesPath = VehiclesDir, SignalRanges = Ranges, FlushRows = flushRows };
        if (profileYaml is not null) File.WriteAllText(Path.Combine(VehiclesDir, Vehicle + ".yaml"), profileYaml);
        Parser = new MessageParser(Options, Metrics);
        Closer = new SessionCloser(db, new VehicleProfiles(Options, NullLogger<VehicleProfiles>.Instance), NullLogger<SessionCloser>.Instance);
        Writer = new BatchWriter(db, Closer, Options, Metrics, NullLogger<BatchWriter>.Instance);
    }

    public static string TelemetryJson(Guid session, long seq, string samples, long t0 = T0, string device = Device) =>
        $$"""{"v":1,"device":"{{device}}","session":"{{session}}","seq":{{seq}},"t0":{{t0}},"samples":{{samples}}}""";

    public IngestMessage? Parse(string kind, string json, string vehicle = Vehicle, string device = Device) =>
        Parser.Parse($"{vehicle}/{device}/{kind}", System.Text.Encoding.UTF8.GetBytes(json));

    public void Dispose()
    {
        Probe.Dispose();
        Metrics.Dispose();
        Directory.Delete(VehiclesDir, true);
    }
}

public static class Q
{
    public static async Task<T> Scalar<T>(NpgsqlDataSource db, string sql, params object[] args)
    {
        await using var cmd = db.CreateCommand(sql);
        foreach (var a in args) cmd.Parameters.AddWithValue(a);
        var r = await cmd.ExecuteScalarAsync();
        return r is null or DBNull ? default! : (T)r;
    }
}
