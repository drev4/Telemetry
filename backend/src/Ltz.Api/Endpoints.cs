using System.IO.Compression;
using System.Text.Json;
using Ltz.Contracts;
using Ltz.Ingest.Core;
using Microsoft.AspNetCore.Http.Features;
using Npgsql;

namespace Ltz.Api;

public static class Endpoints
{
    private sealed class UploadConflictException : Exception;

    private static IResult Bad(string detail) => Results.Problem(statusCode: StatusCodes.Status400BadRequest, detail: detail);

    private static long? Ms(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : Resolution.Ms(r.GetDateTime(i));
    private static T? Val<T>(NpgsqlDataReader r, int i) where T : struct => r.IsDBNull(i) ? null : r.GetFieldValue<T>(i);

    private static async Task<bool> SessionExists(NpgsqlDataSource db, Guid id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT 1 FROM sessions WHERE id = $1");
        cmd.Parameters.AddWithValue(id);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    private static async Task<bool> DeviceExists(NpgsqlDataSource db, string id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT 1 FROM devices WHERE id = $1");
        cmd.Parameters.AddWithValue(id);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    // columns: id, time, type, severity, value, detail, acknowledged_at[, session_id]
    private static Dictionary<string, object?> EventRow(NpgsqlDataReader r, bool withSession)
    {
        var row = new Dictionary<string, object?>
        {
            ["id"] = r.GetInt64(0), ["ts"] = Ms(r, 1), ["type"] = r.GetString(2), ["severity"] = r.GetString(3), ["value"] = Val<double>(r, 4),
            ["detail"] = r.IsDBNull(5) ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(r.GetString(5)),
            ["acknowledgedAt"] = Ms(r, 6),
        };
        if (withSession) row["session"] = Val<Guid>(r, 7);
        return row;
    }

    private const string SessionSql = """
        SELECT s.id, s.device_id, d.vehicle_id, s.started_at, s.ended_at, s.distance_km, s.engine_hours,
               s.max_temp_engine_c, s.max_temp_egt_c, s.impacts, s.source
        FROM sessions s JOIN devices d ON d.id = s.device_id
        """;

    private static object SessionRow(NpgsqlDataReader r) => new
    {
        id = r.GetGuid(0), device = r.GetString(1), vehicle = r.GetString(2),
        startedAt = Ms(r, 3), endedAt = Ms(r, 4), distanceKm = Val<double>(r, 5), engineHours = Val<double>(r, 6),
        maxTempEngineC = Val<double>(r, 7), maxTempEgtC = Val<double>(r, 8), impacts = Val<int>(r, 9), source = r.GetString(10),
    };

    public static void MapEndpoints(this WebApplication app)
    {
        app.MapGet("/health", async (NpgsqlDataSource db, LiveMqttService mqtt) =>
        {
            try
            {
                await using var cmd = db.CreateCommand("SELECT 1");
                await cmd.ExecuteScalarAsync();
            }
            catch (Exception) { return Results.Json(new { status = "unhealthy", reason = "db unreachable" }, statusCode: 503); }
            return Results.Ok(new { status = "healthy", mqtt = mqtt.IsConnected }); // live push is optional: MQTT down does not fail health
        });

        app.MapGet("/api/devices/{id}/status", async (string id, NpgsqlDataSource db, StatusCache statuses, CancellationToken ct) =>
        {
            await using var cmd = db.CreateCommand("""
                SELECT d.vehicle_id,
                  (SELECT s.id FROM sessions s WHERE s.device_id = d.id AND s.ended_at IS NULL ORDER BY s.started_at DESC LIMIT 1),
                  (SELECT max(received_at) FROM received_messages
                   WHERE session_id = (SELECT s.id FROM sessions s WHERE s.device_id = d.id ORDER BY s.started_at DESC LIMIT 1))
                FROM devices d WHERE d.id = $1
                """);
            cmd.Parameters.AddWithValue(id);
            string? vehicle = null;
            Guid? open = null;
            long? lastSeen = null;
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                if (await r.ReadAsync(ct)) (vehicle, open, lastSeen) = (r.GetString(0), Val<Guid>(r, 1), Ms(r, 2));
            var st = statuses.Get(id);
            if (vehicle is null && st is null) return Results.NotFound();
            return Results.Ok(new { device = id, vehicle = vehicle ?? st!.Vehicle, online = st?.Online, fw = st?.Fw, ts = st?.Ts, session = open, lastSeenAt = lastSeen });
        });

        app.MapGet("/api/devices", async (NpgsqlDataSource db, CancellationToken ct) =>
        {
            await using var cmd = db.CreateCommand("SELECT id, vehicle_id, model, year FROM devices ORDER BY id");
            List<object> items = [];
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                items.Add(new { id = r.GetString(0), vehicle = r.GetString(1), model = r.IsDBNull(2) ? null : r.GetString(2), year = Val<int>(r, 3) });
            return Results.Ok(items);
        });

        app.MapGet("/api/devices/{id}/alerts", async (string id, NpgsqlDataSource db, CancellationToken ct) =>
        {
            if (!await DeviceExists(db, id, ct)) return Results.NotFound();
            await using var cmd = db.CreateCommand("""
                SELECT id, time, type, severity, value, detail::text, acknowledged_at, session_id
                FROM events WHERE device_id = $1 AND acknowledged_at IS NULL ORDER BY time DESC, id DESC LIMIT 50
                """);
            cmd.Parameters.AddWithValue(id);
            List<object> items = [];
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) items.Add(EventRow(r, true));
            return Results.Ok(items);
        });

        app.MapGet("/api/devices/{id}/maintenance", async (string id, NpgsqlDataSource db, CancellationToken ct) =>
        {
            if (!await DeviceExists(db, id, ct)) return Results.NotFound();
            await using var cmd = db.CreateCommand("""
                SELECT name, interval_hours, last_done_at, last_done_engine_hours FROM maintenance_items WHERE device_id = $1 ORDER BY name
                """);
            cmd.Parameters.AddWithValue(id);
            List<object> items = [];
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                items.Add(new { name = r.GetString(0), intervalHours = Val<double>(r, 1), lastDoneAt = Ms(r, 2), lastDoneEngineHours = Val<double>(r, 3) });
            return Results.Ok(items);
        });

        app.MapGet("/api/sessions", async (NpgsqlDataSource db, CancellationToken ct, string? device = null, int limit = 50, int offset = 0) =>
        {
            if (limit is < 1 or > 200 || offset < 0) return Bad("limit must be 1-200 and offset >= 0");
            await using var count = db.CreateCommand("SELECT count(*) FROM sessions WHERE $1::text IS NULL OR device_id = $1");
            count.Parameters.AddWithValue(device is null ? DBNull.Value : device);
            var total = (long)(await count.ExecuteScalarAsync(ct))!;
            await using var cmd = db.CreateCommand(SessionSql + " WHERE $3::text IS NULL OR s.device_id = $3 ORDER BY s.started_at DESC, s.id LIMIT $1 OFFSET $2");
            cmd.Parameters.AddWithValue(limit);
            cmd.Parameters.AddWithValue(offset);
            cmd.Parameters.AddWithValue(device is null ? DBNull.Value : device);
            List<object> items = [];
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) items.Add(SessionRow(r));
            return Results.Ok(new { total, items });
        });

        app.MapGet("/api/sessions/{id:guid}", async (Guid id, NpgsqlDataSource db, CancellationToken ct) =>
        {
            await using var cmd = db.CreateCommand(SessionSql + " WHERE s.id = $1");
            cmd.Parameters.AddWithValue(id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? Results.Ok(SessionRow(r)) : Results.NotFound();
        });

        app.MapGet("/api/sessions/{id:guid}/telemetry", async (Guid id, string? signals, long? from, long? to, NpgsqlDataSource db,
            IngestOptions options, CancellationToken ct, int maxPoints = 2000) =>
        {
            var names = (signals ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();
            if (names.Length == 0) return Bad("signals is required, e.g. signals=rpm,speed_kmh");
            if (names.FirstOrDefault(n => !options.SignalRanges.ContainsKey(n)) is { } unknown) return Bad($"unknown signal '{unknown}'");
            if (maxPoints is < 10 or > 10000) return Bad("maxPoints must be 10-10000");
            if (from is < 0 or > Resolution.MaxMs || to is < 0 or > Resolution.MaxMs) return Bad("from/to must be epoch milliseconds");
            if (!await SessionExists(db, id, ct)) return Results.NotFound();
            var series = await Resolution.ResolveAsync(db, id, names, from is { } f ? Resolution.Utc(f) : null,
                to is { } t ? Resolution.Utc(t) : null, maxPoints, joint: false, ct);
            return Results.Ok(series.Select(s => new { signal = s.Signal, resolution = s.Resolution, t = s.T, avg = s.Avg, min = s.Min, max = s.Max }));
        });

        app.MapGet("/api/sessions/{id:guid}/track", async (Guid id, NpgsqlDataSource db, CancellationToken ct, int maxPoints = 2000) =>
        {
            if (maxPoints is < 10 or > 10000) return Bad("maxPoints must be 10-10000");
            if (!await SessionExists(db, id, ct)) return Results.NotFound();
            var s = await Resolution.ResolveAsync(db, id, ["lat", "lon", "speed_kmh"], null, null, maxPoints, joint: true, ct);
            var t = s.SelectMany(x => x.T).Distinct().Order().ToArray();
            // signals with different sample times can union above maxPoints: thin evenly
            if (t.Length > maxPoints) t = Enumerable.Range(0, maxPoints).Select(i => t[(long)i * t.Length / maxPoints]).ToArray();
            double?[] Col(Series x)
            {
                var d = new Dictionary<long, double>();
                for (var i = 0; i < x.T.Length; i++) d[x.T[i]] = x.Avg[i];
                return t.Select(k => d.TryGetValue(k, out var v) ? (double?)v : null).ToArray();
            }
            return Results.Ok(new { t, lat = Col(s[0]), lon = Col(s[1]), speed_kmh = Col(s[2]) });
        });

        app.MapGet("/api/sessions/{id:guid}/events", async (Guid id, NpgsqlDataSource db, CancellationToken ct) =>
        {
            if (!await SessionExists(db, id, ct)) return Results.NotFound();
            await using var cmd = db.CreateCommand("""
                SELECT id, time, type, severity, value, detail::text, acknowledged_at FROM events WHERE session_id = $1 ORDER BY time, id
                """);
            cmd.Parameters.AddWithValue(id);
            List<object> items = [];
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) items.Add(EventRow(r, false));
            return Results.Ok(items);
        });

        app.MapPost("/api/events/{id:long}/ack", async (long id, NpgsqlDataSource db, CancellationToken ct) =>
        {
            // the UPDATE only touches unacknowledged rows (idempotent); EXISTS tells 204 from 404 in one round trip
            await using var cmd = db.CreateCommand("""
                WITH u AS (UPDATE events SET acknowledged_at = now() WHERE id = $1 AND acknowledged_at IS NULL RETURNING 1)
                SELECT EXISTS (SELECT 1 FROM events WHERE id = $1)
                """);
            cmd.Parameters.AddWithValue(id);
            return (bool)(await cmd.ExecuteScalarAsync(ct))! ? Results.NoContent() : Results.NotFound();
        }).RequireApiKey();

        app.MapPost("/api/sessions/{id:guid}/upload", async (Guid id, HttpRequest req, SessionFileReader reader, BatchWriter writer,
            SessionCloser closer, IngestOptions options, IConfiguration config, NpgsqlDataSource db, CancellationToken ct) =>
        {
            var limit = req.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = config.GetValue("Api:MaxUploadBytes", 512L * 1024 * 1024);

            long received = 0, rejected = 0, fresh = 0, duplicates = 0;
            var rows = 0;
            var batch = new List<IngestMessage>();
            async Task Flush()
            {
                var r = await writer.FlushAsync(batch, "upload", ct);
                (fresh, duplicates) = (fresh + r.Fresh, duplicates + r.Duplicates);
                (batch, rows) = ([], 0);
            }
            async Task CheckOwner(string vehicle, string device)
            {
                // the URL session or the header device already exists under another device/vehicle: nothing is written
                await using var cmd = db.CreateCommand("SELECT (SELECT device_id FROM sessions WHERE id = $1), (SELECT vehicle_id FROM devices WHERE id = $2)");
                cmd.Parameters.AddWithValue(id);
                cmd.Parameters.AddWithValue(device);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                await r.ReadAsync(ct);
                if ((!r.IsDBNull(0) && r.GetString(0) != device) || (!r.IsDBNull(1) && r.GetString(1) != vehicle))
                    throw new UploadConflictException();
            }
            try
            {
                await foreach (var m in reader.ReadAsync(req.Body, id, config.GetValue("Api:MaxUploadDecompressedBytes", 2L << 30), CheckOwner, ct))
                {
                    received++;
                    if (m is null) { rejected++; continue; }
                    batch.Add(m);
                    rows += Math.Max(1, BatchWriter.Rows(m)); // empty messages count too, or the batch would never flush
                    if (rows >= options.FlushRows) await Flush();
                }
                await Flush();
            }
            catch (InvalidSessionFileException e) { return Bad(e.Message); }
            catch (UploadConflictException) { return Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: "session or device already exists with another device/vehicle"); }
            catch (FileTooLargeException) { return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, detail: "decompressed file too large"); }
            // batches flushed before a corrupt gzip stay stored; uploading again is idempotent
            catch (InvalidDataException) { return Bad("corrupt gzip stream"); }
            finally
            {
                // also after a failure or an aborted client: whatever was written must get its summary (CancellationToken.None on purpose)
                if (fresh > 0) await closer.CloseAsync(id, CancellationToken.None);
            }
            return Results.Ok(new { received, fresh, duplicates, rejected });
        }).RequireApiKey();
    }
}
