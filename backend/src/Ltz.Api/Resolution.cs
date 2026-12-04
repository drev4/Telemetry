using Npgsql;
using NpgsqlTypes;

namespace Ltz.Api;

/// <summary>One signal at the chosen resolution; in raw mode Min and Max are the same array as Avg.</summary>
public sealed record Series(string Signal, string Resolution, long[] T, double[] Avg, double[] Min, double[] Max);

/// <summary>Picks raw / 1 s / 1 min per signal so a response never exceeds maxPoints (docs/data-contract.md, HTTP API).</summary>
public static class Resolution
{
    public const long MaxMs = 253402300799999; // same bound as MessageParser, keeps DateTime safe

    public static DateTime Utc(long ms) => DateTime.UnixEpoch.AddMilliseconds(ms);
    public static long Ms(DateTime t) => new DateTimeOffset(t, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static NpgsqlParameter Ts(DateTime? v) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)v ?? DBNull.Value };

    /// <summary>
    /// <paramref name="joint"/> (track): all signals share one count and extent, so their buckets line up.
    /// </summary>
    public static async Task<List<Series>> ResolveAsync(NpgsqlDataSource db, Guid session, string[] signals,
        DateTime? from, DateTime? to, int maxPoints, bool joint, CancellationToken ct)
    {
        // Raw count and extent come from telemetry_1s (real-time aggregate); whole-second buckets cover a superset of [from, to]
        var ext = new List<(long N, DateTime? Lo, DateTime? Hi)>();
        foreach (var sig in signals)
        {
            await using var cmd = db.CreateCommand("""
                SELECT coalesce(sum(n), 0)::bigint, min(bucket), max(bucket) FROM telemetry_1s
                WHERE session_id = $1 AND signal = $2
                  AND ($3 IS NULL OR bucket >= time_bucket(INTERVAL '1 second', $3)) AND ($4 IS NULL OR bucket <= $4)
                """);
            cmd.Parameters.AddWithValue(session);
            cmd.Parameters.AddWithValue(sig);
            cmd.Parameters.Add(Ts(from));
            cmd.Parameters.Add(Ts(to));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            ext.Add((r.GetInt64(0), r.IsDBNull(1) ? null : r.GetDateTime(1), r.IsDBNull(2) ? null : r.GetDateTime(2)));
        }
        if (joint)
        {
            var all = (ext.Max(e => e.N), ext.Min(e => e.Lo), ext.Max(e => e.Hi));
            ext = ext.Select(_ => all).ToList();
        }

        var result = new List<Series>();
        for (var i = 0; i < signals.Length; i++)
        {
            var (n, lo, hi) = ext[i];
            result.Add(n == 0 || lo is null || hi is null
                ? new Series(signals[i], "raw", [], [], [], [])
                : n <= maxPoints
                    ? await RawAsync(db, session, signals[i], from, to, maxPoints, ct)
                    : await BucketsAsync(db, session, signals[i], lo.Value, hi.Value.AddSeconds(1), maxPoints, ct));
        }
        return result;
    }

    private static async Task<Series> RawAsync(NpgsqlDataSource db, Guid session, string signal,
        DateTime? from, DateTime? to, int maxPoints, CancellationToken ct)
    {
        // LIMIT is a safety net: a stale aggregate (late upload not yet refreshed) can undercount
        await using var cmd = db.CreateCommand("""
            SELECT time, value FROM telemetry
            WHERE session_id = $1 AND signal = $2 AND ($3 IS NULL OR time >= $3) AND ($4 IS NULL OR time <= $4)
            ORDER BY time LIMIT $5
            """);
        cmd.Parameters.AddWithValue(session);
        cmd.Parameters.AddWithValue(signal);
        cmd.Parameters.Add(Ts(from));
        cmd.Parameters.Add(Ts(to));
        cmd.Parameters.AddWithValue(maxPoints);
        List<long> t = [];
        List<double> v = [];
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            t.Add(Ms(r.GetDateTime(0)));
            v.Add(r.GetDouble(1));
        }
        var avg = v.ToArray();
        return new Series(signal, "raw", t.ToArray(), avg, avg, avg);
    }

    private static async Task<Series> BucketsAsync(NpgsqlDataSource db, Guid session, string signal,
        DateTime lo, DateTime hiExclusive, int maxPoints, CancellationToken ct)
    {
        // width = ceil(range / maxPoints); buckets start at lo (origin), so there are at most maxPoints of them
        var rangeS = (long)Math.Ceiling((hiExclusive - lo).TotalSeconds);
        var width = Math.Max(1, (rangeS + maxPoints - 1) / maxPoints);
        var (table, unit) = width < 60 ? ("telemetry_1s", "1 second") : ("telemetry_1m", "1 minute");
        // weighted mean: avg of avgs is wrong when buckets hold different sample counts; greatest() keeps the partial first minute in bucket 0
        await using var cmd = db.CreateCommand($"""
            SELECT time_bucket(make_interval(secs => $3), greatest(bucket, $4), $4) AS b,
                   (sum(avg * n) / sum(n)::float8), min(min), max(max)
            FROM {table}
            WHERE session_id = $1 AND signal = $2 AND bucket >= time_bucket(INTERVAL '{unit}', $4) AND bucket < $5
            GROUP BY b ORDER BY b
            """);
        cmd.Parameters.AddWithValue(session);
        cmd.Parameters.AddWithValue(signal);
        cmd.Parameters.AddWithValue(NpgsqlDbType.Double, (double)width);
        cmd.Parameters.Add(Ts(lo));
        cmd.Parameters.Add(Ts(hiExclusive));
        List<long> t = [];
        List<double> avg = [], min = [], max = [];
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            t.Add(Ms(r.GetDateTime(0)));
            avg.Add(r.GetDouble(1));
            min.Add(r.GetDouble(2));
            max.Add(r.GetDouble(3));
        }
        return new Series(signal, $"{width}s", t.ToArray(), avg.ToArray(), min.ToArray(), max.ToArray());
    }
}
