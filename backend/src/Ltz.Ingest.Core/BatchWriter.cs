using System.Threading.Channels;
using Ltz.Contracts;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Ltz.Ingest.Core;

/// <summary>Messages written for the first time vs skipped as already received (by session and seq).</summary>
public readonly record struct FlushResult(int Fresh, int Duplicates);

/// <summary>Batches messages from the channel and writes each batch in one transaction (dedup ledger, COPY, events).</summary>
public sealed class BatchWriter(
    NpgsqlDataSource db, SessionCloser closer, IngestOptions options, IngestMetrics metrics, ILogger<BatchWriter> log)
{
    private static readonly DateTime Epoch = DateTime.UnixEpoch;
    private static DateTime Utc(long ms) => Epoch.AddMilliseconds(ms);

    public static int Rows(IngestMessage m) => m switch
    {
        TelemetryMessage t => t.Samples.Count,
        EventMessage => 1,
        _ => 0,
    };

    /// <summary>Runs until the channel is completed and drained. Flushes every FlushInterval or FlushRows rows.</summary>
    public async Task RunAsync(ChannelReader<IngestMessage> reader, CancellationToken ct = default)
    {
        while (await reader.WaitToReadAsync(ct))
        {
            var batch = new List<IngestMessage>();
            var rows = 0;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(options.FlushInterval);
            try
            {
                while (rows < options.FlushRows && await reader.WaitToReadAsync(deadline.Token))
                    while (rows < options.FlushRows && reader.TryRead(out var m))
                    {
                        batch.Add(m);
                        rows += Rows(m);
                    }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { } // flush interval elapsed
            await FlushWithRetryAsync(batch, ct);
        }
    }

    private async Task FlushWithRetryAsync(List<IngestMessage> batch, CancellationToken ct)
    {
        if (!await TryFlushAsync(batch, ct))
        {
            // A permanent database error: retry message by message so only the offending one is lost (SD upload recovers it)
            foreach (var m in batch)
                if (!await TryFlushAsync([m], ct))
                    log.LogError("Dropping message {Kind} rejected by the database: {Message}", m.GetType().Name, m);
        }
        // status after data: the batch is committed, so the summary sees every sample received before the status
        foreach (var s in batch.OfType<StatusMessage>().Where(s => !s.Online && s.Session is not null))
        {
            try { await closer.CloseAsync(s.Session!.Value, ct); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Closing session {Session} failed; the idle timeout will retry", s.Session);
            }
        }
    }

    /// <summary>Retries transient errors forever; returns false on a permanent database error (the transaction rolled back).</summary>
    private async Task<bool> TryFlushAsync(IReadOnlyList<IngestMessage> batch, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                await FlushAsync(batch, ct: ct);
                return true;
            }
            catch (PostgresException e) when (!e.IsTransient)
            {
                log.LogError(e, "Batch of {Count} messages rejected by the database", batch.Count);
                return false;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Flush failed, retrying in 2 s");
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }

    /// <summary>Writes one batch in a transaction. <paramref name="source"/> is "live" (MQTT) or "upload" (SD file).</summary>
    public async Task<FlushResult> FlushAsync(IReadOnlyList<IngestMessage> batch, string source = "live", CancellationToken ct = default)
    {
        var tel = batch.OfType<TelemetryMessage>().ToList();
        var ev = batch.OfType<EventMessage>().ToList();
        if (tel.Count + ev.Count == 0) return new FlushResult(0, 0);

        // (session, seq, device, vehicle, first time ms) for every message that carries a seq
        var all = tel.Select(t => (t.Session, t.Seq, t.Device, t.Vehicle, Ms: t.T0))
            .Concat(ev.Select(e => (e.Session, e.Seq, e.Device, e.Vehicle, Ms: e.Ts))).ToList();

        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var devices = all.Select(a => (a.Device, a.Vehicle)).Distinct().ToList();
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO devices (id, vehicle_id) SELECT * FROM unnest($1, $2) ON CONFLICT DO NOTHING", conn, tx))
        {
            cmd.Parameters.Add(Arr(devices.Select(d => d.Device).ToArray(), NpgsqlDbType.Text));
            cmd.Parameters.Add(Arr(devices.Select(d => d.Vehicle).ToArray(), NpgsqlDbType.Text));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var sessions = all.GroupBy(a => a.Session).Select(g => (Id: g.Key, g.First().Device, Start: Utc(g.Min(a => a.Ms)))).ToList();
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO sessions (id, device_id, started_at, source)
            SELECT id, device, start, $4 FROM unnest($1, $2, $3) AS u(id, device, start)
            ON CONFLICT (id) DO UPDATE SET started_at = EXCLUDED.started_at
              WHERE EXCLUDED.started_at < sessions.started_at
            """, conn, tx))
        {
            cmd.Parameters.Add(Arr(sessions.Select(s => s.Id).ToArray(), NpgsqlDbType.Uuid));
            cmd.Parameters.Add(Arr(sessions.Select(s => s.Device).ToArray(), NpgsqlDbType.Text));
            cmd.Parameters.Add(Arr(sessions.Select(s => s.Start).ToArray(), NpgsqlDbType.TimestampTz));
            cmd.Parameters.AddWithValue(source);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var fresh = new HashSet<(Guid, long)>();
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO received_messages (session_id, seq) SELECT * FROM unnest($1, $2) ON CONFLICT DO NOTHING RETURNING session_id, seq",
            conn, tx))
        {
            // sorted keys: concurrent writers (MQTT and uploads) take the row locks in the same order
            var keys = all.OrderBy(a => a.Session).ThenBy(a => a.Seq).ToList();
            cmd.Parameters.Add(Arr(keys.Select(a => a.Session).ToArray(), NpgsqlDbType.Uuid));
            cmd.Parameters.Add(Arr(keys.Select(a => a.Seq).ToArray(), NpgsqlDbType.Bigint));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) fresh.Add((r.GetGuid(0), r.GetInt64(1)));
        }

        // Reopen only sessions that got new data (a duplicate-only replay must not), and mark as 'mixed' those whose
        // other source adds new messages. FOR SHARE makes a concurrent SessionCloser wait for this commit.
        var reopen = fresh.Select(f => f.Item1).Distinct().ToArray();
        if (reopen.Length > 0)
        {
            await using var cmd = new NpgsqlCommand("""
                WITH locked AS (SELECT id FROM sessions WHERE id = ANY($1) FOR SHARE)
                UPDATE sessions SET ended_at = NULL, source = CASE WHEN source = $2 THEN source ELSE 'mixed' END
                WHERE id IN (SELECT id FROM locked) AND (ended_at IS NOT NULL OR source NOT IN ($2, 'mixed'))
                """, conn, tx);
            cmd.Parameters.Add(Arr(reopen, NpgsqlDbType.Uuid));
            cmd.Parameters.AddWithValue(source);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Remove on first hit: the same (session, seq) twice in one batch is written once
        var newTel = tel.Where(t => fresh.Remove((t.Session, t.Seq))).ToList();
        var newEv = ev.Where(e => fresh.Remove((e.Session, e.Seq))).ToList();

        long rows = 0;
        if (newTel.Count > 0)
        {
            await using var w = await conn.BeginBinaryImportAsync(
                "COPY telemetry (time, session_id, signal, value) FROM STDIN (FORMAT BINARY)", ct);
            foreach (var t in newTel)
                foreach (var s in t.Samples)
                {
                    await w.StartRowAsync(ct);
                    await w.WriteAsync(Utc(t.T0 + s.OffsetMs), NpgsqlDbType.TimestampTz, ct);
                    await w.WriteAsync(t.Session, NpgsqlDbType.Uuid, ct);
                    await w.WriteAsync(s.Signal, NpgsqlDbType.Text, ct);
                    await w.WriteAsync(s.Value, NpgsqlDbType.Double, ct);
                    rows++;
                }
            await w.CompleteAsync(ct);
        }

        if (newEv.Count > 0)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO events (time, session_id, device_id, type, severity, value, detail)
                SELECT time, session, device, type, severity, value, detail::jsonb
                FROM unnest($1, $2, $3, $4, $5, $6, $7) AS u(time, session, device, type, severity, value, detail)
                """, conn, tx);
            cmd.Parameters.Add(Arr(newEv.Select(e => Utc(e.Ts)).ToArray(), NpgsqlDbType.TimestampTz));
            cmd.Parameters.Add(Arr(newEv.Select(e => e.Session).ToArray(), NpgsqlDbType.Uuid));
            cmd.Parameters.Add(Arr(newEv.Select(e => e.Device).ToArray(), NpgsqlDbType.Text));
            cmd.Parameters.Add(Arr(newEv.Select(e => e.Type).ToArray(), NpgsqlDbType.Text));
            cmd.Parameters.Add(Arr(newEv.Select(e => e.Severity).ToArray(), NpgsqlDbType.Text));
            cmd.Parameters.Add(Arr(newEv.Select(e => e.Value).ToArray(), NpgsqlDbType.Double));
            cmd.Parameters.Add(Arr(newEv.Select(e => e.DetailJson).ToArray(), NpgsqlDbType.Text));
            rows += await cmd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        metrics.RowsWritten(rows);
        var duplicates = tel.Count + ev.Count - newTel.Count - newEv.Count;
        metrics.Duplicate(duplicates);
        return new FlushResult(newTel.Count + newEv.Count, duplicates);
    }

    private static NpgsqlParameter Arr<T>(T[] values, NpgsqlDbType type) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | type, Value = values };
}
