using Microsoft.Extensions.Logging;
using Npgsql;

namespace Ltz.Ingest.Core;

/// <summary>
/// Closes sessions and stores their summary, computed in SQL over raw telemetry. Stateless and idempotent:
/// only sessions with ended_at IS NULL are touched, and late data reopens a session (see BatchWriter).
/// </summary>
public sealed class SessionCloser(NpgsqlDataSource db, VehicleProfiles profiles, ILogger<SessionCloser> log)
{
    // Rows with dt > 2 s to the next sample (signal dropout) count as 0, so gaps do not inflate distance or hours.
    private const string SummarySql = """
        WITH spd AS (
          SELECT value, extract(epoch FROM lead(time) OVER w - time) AS dt
          FROM telemetry WHERE session_id = @id AND signal = 'speed_kmh' WINDOW w AS (ORDER BY time)),
        rpm AS (
          SELECT value, extract(epoch FROM lead(time) OVER w - time) AS dt
          FROM telemetry WHERE session_id = @id AND signal = 'rpm' WINDOW w AS (ORDER BY time)),
        mag AS (
          SELECT time, sqrt(sum(value * value)) AS m FROM telemetry
          WHERE session_id = @id AND signal IN ('accel_x_g', 'accel_y_g', 'accel_z_g')
          GROUP BY time HAVING count(*) = 3),
        edges AS (SELECT m, lag(m) OVER (ORDER BY time) AS prev FROM mag),
        mx AS (
          SELECT max(value) FILTER (WHERE signal = 'temp_engine_c') AS eng, max(value) FILTER (WHERE signal = 'temp_egt_c') AS egt
          FROM telemetry WHERE session_id = @id AND signal IN ('temp_engine_c', 'temp_egt_c')),
        span AS (
          SELECT coalesce((SELECT max(time) FROM telemetry WHERE session_id = @id),
                          (SELECT max(time) FROM events WHERE session_id = @id)) AS last_time)
        UPDATE sessions SET
          ended_at = coalesce((SELECT last_time FROM span), started_at),
          distance_km = (SELECT coalesce(sum(value * dt / 3600) FILTER (WHERE dt <= 2), 0) FROM spd),
          engine_hours = CASE WHEN @min_rpm::float8 IS NULL THEN NULL
                         ELSE (SELECT coalesce(sum(dt / 3600) FILTER (WHERE dt <= 2 AND value > @min_rpm), 0) FROM rpm) END,
          max_temp_engine_c = (SELECT eng FROM mx),
          max_temp_egt_c = (SELECT egt FROM mx),
          impacts = CASE WHEN @impact_g::float8 IS NULL THEN NULL
                    ELSE (SELECT count(*) FROM edges WHERE m > @impact_g AND (prev IS NULL OR prev <= @impact_g))::int END
        WHERE id = @id AND ended_at IS NULL
        RETURNING (SELECT count(*) FROM received_messages WHERE session_id = @id) AS received,
                  (SELECT coalesce(max(seq) + 1, 0) FROM received_messages WHERE session_id = @id) AS expected
        """;

    public async Task<bool> CloseAsync(Guid session, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT vehicle_id FROM sessions s JOIN devices d ON d.id = s.device_id WHERE s.id = $1");
        cmd.Parameters.AddWithValue(session);
        if (await cmd.ExecuteScalarAsync(ct) is not string vehicle) return false; // unknown session

        var t = profiles.Get(vehicle);
        if (t.EngineHoursMinRpm is null)
            log.LogWarning("Vehicle {Vehicle} has no engine.engine_hours_min_rpm (TODO): engine_hours stored as NULL", vehicle);
        if (t.ImpactG is null)
            log.LogWarning("Vehicle {Vehicle} has no alerts.impact_g (TODO): impacts stored as NULL", vehicle);

        // Lock the row first so the summary statement (own snapshot) sees every batch committed before the lock;
        // BatchWriter takes FOR SHARE on sessions it writes to, so the two cannot interleave.
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var lk = new NpgsqlCommand("SELECT 1 FROM sessions WHERE id = $1 AND ended_at IS NULL FOR UPDATE", conn, tx))
        {
            lk.Parameters.AddWithValue(session);
            if (await lk.ExecuteScalarAsync(ct) is null) return false; // already closed
        }
        await using var up = new NpgsqlCommand(SummarySql, conn, tx);
        up.Parameters.AddWithValue("id", session);
        up.Parameters.AddWithValue("min_rpm", NpgsqlTypes.NpgsqlDbType.Double, (object?)t.EngineHoursMinRpm ?? DBNull.Value);
        up.Parameters.AddWithValue("impact_g", NpgsqlTypes.NpgsqlDbType.Double, (object?)t.ImpactG ?? DBNull.Value);
        long received, expected;
        await using (var r = await up.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return false;
            (received, expected) = (r.GetInt64(0), r.GetInt64(1));
        }
        await tx.CommitAsync(ct);
        if (expected > received)
            log.LogWarning("Session {Session} closed with {Missing} missing seq (received {Received} of {Expected})",
                session, expected - received, received, expected);
        log.LogInformation("Session {Session} closed", session);
        return true;
    }

    /// <summary>Closes sessions whose last message arrived more than <paramref name="timeout"/> ago (server clock).</summary>
    public async Task<int> CloseIdleAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        // max(received_at) scans one session's ledger rows (1 per second); fine for the few open sessions at a time
        await using var cmd = db.CreateCommand("""
            SELECT s.id FROM sessions s
            WHERE s.ended_at IS NULL
              AND coalesce((SELECT max(received_at) FROM received_messages WHERE session_id = s.id), s.started_at) < now() - $1
            """);
        cmd.Parameters.AddWithValue(timeout);
        var ids = new List<Guid>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) ids.Add(r.GetGuid(0));
        var closed = 0;
        foreach (var id in ids)
        {
            try { if (await CloseAsync(id, ct)) closed++; }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Closing idle session {Session} failed; skipping it", id); // one bad session must not stop the sweep
            }
        }
        return closed;
    }
}
