using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ltz.Ingest.Tests;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Ltz.Api.Tests;

[Collection("api")]
public class ApiTests(ApiFixture fx)
{
    private HttpClient Client(string? key = ApiFixture.Key)
    {
        var c = fx.Factory.CreateClient();
        if (key is not null) c.DefaultRequestHeaders.Add("X-Api-Key", key);
        return c;
    }

    private static string Inv(FormattableString s) => FormattableString.Invariant(s);

    /// <summary>One message per second, 10 Hz per signal, rpm = 1000 + seq (and a straight GPS track when gps).</summary>
    private static string[] Ride(Guid session, int seconds, bool gps = false) =>
        Enumerable.Range(0, seconds).Select(seq =>
        {
            var samples = Enumerable.Range(0, 10).SelectMany(i => gps
                ? new[] { Inv($"[\"rpm\",{i * 100},{1000 + seq}]"), Inv($"[\"lat\",{i * 100},{40 + seq * 0.0001:F4}]"),
                          Inv($"[\"lon\",{i * 100},{-3 + seq * 0.0001:F4}]"), Inv($"[\"speed_kmh\",{i * 100},{seq % 100}]") }
                : [Inv($"[\"rpm\",{i * 100},{1000 + seq}]")]);
            return Env.TelemetryJson(session, seq, "[" + string.Join(",", samples) + "]", Env.T0 + seq * 1000L);
        }).ToArray();

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] SessionFile(Guid header, IEnumerable<string> lines, string vehicle = ApiFixture.Vehicle, string device = Env.Device) =>
        [$$"""{"type":"header","v":1,"vehicle":"{{vehicle}}","device":"{{device}}","session":"{{header}}","started_at":{{Env.T0}},"fw":"t"}""", .. lines];

    private static byte[] Gzip(IEnumerable<string> lines)
    {
        var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            gz.Write(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));
        return ms.ToArray();
    }

    /// <summary>Delivers at most one byte per read, like a very slow client.</summary>
    private sealed class OneByteStream(byte[] data) : Stream
    {
        private int _pos;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Yield();
            if (_pos >= data.Length || buffer.Length == 0) return 0;
            buffer.Span[0] = data[_pos++];
            return 1;
        }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin f) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    private static ByteArrayContent Ndjson(IEnumerable<string> lines) => new(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));

    // ---- upload ----

    [Fact]
    public async Task Upload_fills_exactly_the_gap_left_by_live_ingestion()
    {
        var gz = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ride.ndjson.gz"));
        string[] lines;
        using (var zr = new StreamReader(new GZipStream(new MemoryStream(gz), CompressionMode.Decompress)))
            lines = (await zr.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var header = JsonDocument.Parse(lines[0]).RootElement;
        var (vehicle, device, session) = (header.GetProperty("vehicle").GetString()!, header.GetProperty("device").GetString()!,
            Guid.Parse(header.GetProperty("session").GetString()!));
        var all = lines.Skip(1).Select(l => (Seq: JsonDocument.Parse(l).RootElement.GetProperty("seq").GetInt32(), Json: l)).ToList();
        var n = all.Count;
        Assert.Equal(Enumerable.Range(0, n), all.Select(a => a.Seq)); // the fixture is the complete file

        // MQTT delivered everything except the dropout window seq 30..89 (60 messages)
        var live = all.Where(a => a.Seq is < 30 or > 89).Select(a => a.Json).ToArray();
        await fx.IngestAsync("telemetry", live, device, vehicle);
        Assert.Equal(n - 60, await Q.Scalar<long>(fx.Db, "SELECT count(*) FROM received_messages WHERE session_id = $1", session));

        var http = Client();
        var first = await Json(await http.PostAsync($"/api/sessions/{session}/upload", new ByteArrayContent(gz)));
        Assert.Equal(60, first.GetProperty("fresh").GetInt32());
        Assert.Equal(n - 60, first.GetProperty("duplicates").GetInt32());
        Assert.Equal(n, first.GetProperty("received").GetInt32());
        Assert.Equal(0, first.GetProperty("rejected").GetInt32());

        Assert.Equal(n, await Q.Scalar<long>(fx.Db, "SELECT count(*) FROM received_messages WHERE session_id = $1", session));
        Assert.Equal(0, await Q.Scalar<long>(fx.Db,
            "SELECT count(*) FROM (SELECT 1 FROM telemetry WHERE session_id = $1 GROUP BY time, signal HAVING count(*) > 1) d", session));
        var parser = fx.Factory.Services.GetRequiredService<Ltz.Ingest.Core.MessageParser>();
        var expectedRows = all.Sum(a => ((Ltz.Contracts.TelemetryMessage)parser.Parse($"{vehicle}/{device}/telemetry", Encoding.UTF8.GetBytes(a.Json))!).Samples.Count);
        Assert.Equal(expectedRows, await Q.Scalar<long>(fx.Db, "SELECT count(*) FROM telemetry WHERE session_id = $1", session));
        Assert.Equal("mixed", await Q.Scalar<string>(fx.Db, "SELECT source FROM sessions WHERE id = $1", session));
        Assert.NotNull(await Q.Scalar<DateTime?>(fx.Db, "SELECT ended_at FROM sessions WHERE id = $1", session)); // summary recomputed

        var again = await Json(await http.PostAsync($"/api/sessions/{session}/upload", new ByteArrayContent(gz)));
        Assert.Equal(0, again.GetProperty("fresh").GetInt32());
        Assert.Equal(n, again.GetProperty("duplicates").GetInt32());

        // same file, uncompressed: gzip is detected by its magic bytes, not by a name or header
        var plain = await Json(await http.PostAsync($"/api/sessions/{session}/upload", Ndjson(lines)));
        Assert.Equal(0, plain.GetProperty("fresh").GetInt32());
        Assert.Equal(n, plain.GetProperty("duplicates").GetInt32());
    }

    [Fact]
    public async Task Upload_counts_bad_lines_and_marks_the_session_as_upload()
    {
        var s = Guid.NewGuid();
        var good = Ride(s, 1)[0];
        var otherSession = Ride(Guid.NewGuid(), 1)[0];
        var tooLong = new string('x', 1_500_000); // over the 1 MiB line limit
        var r = await Json(await Client().PostAsync($"/api/sessions/{s}/upload",
            Ndjson(SessionFile(s, [tooLong, good, "not json", otherSession, """{"v":1,"hello":true}"""]))));  // the long line (first) must not cut the rest
        Assert.Equal(5, r.GetProperty("received").GetInt32());
        Assert.Equal(1, r.GetProperty("fresh").GetInt32());
        Assert.Equal(4, r.GetProperty("rejected").GetInt32());
        Assert.Equal("upload", await Q.Scalar<string>(fx.Db, "SELECT source FROM sessions WHERE id = $1", s));
    }

    [Theory]
    [InlineData("header-url-mismatch")]
    [InlineData("no-header")]
    [InlineData("empty")]
    [InlineData("bad-device")]
    public async Task Upload_rejects_an_unusable_file_with_400(string kind)
    {
        var s = Guid.NewGuid();
        var body = kind switch
        {
            "header-url-mismatch" => SessionFile(Guid.NewGuid(), []),
            "no-header" => [Ride(s, 1)[0]],
            "bad-device" => [$$"""{"type":"header","v":1,"vehicle":"x","device":"../etc","session":"{{s}}"}"""],
            _ => Array.Empty<string>(),
        };
        var res = await Client().PostAsync($"/api/sessions/{s}/upload", Ndjson(body));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Upload_accepts_a_body_arriving_one_byte_at_a_time()
    {
        var s = Guid.NewGuid();
        foreach (var body in new[] { Gzip(SessionFile(s, Ride(s, 2))), Encoding.UTF8.GetBytes(string.Join("\n", SessionFile(s, Ride(s, 2)))) })
        {
            var r = await Json(await Client().PostAsync($"/api/sessions/{s}/upload", new StreamContent(new OneByteStream(body))));
            Assert.Equal(2, r.GetProperty("received").GetInt64());
            Assert.Equal(2, r.GetProperty("fresh").GetInt64() + r.GetProperty("duplicates").GetInt64());
        }
    }

    [Fact]
    public async Task Upload_counts_a_message_with_no_samples_as_fresh()
    {
        var s = Guid.NewGuid();
        var r = await Json(await Client().PostAsync($"/api/sessions/{s}/upload", Ndjson(SessionFile(s, [Env.TelemetryJson(s, 0, "[]")]))));
        Assert.Equal(1, r.GetProperty("fresh").GetInt64());
        Assert.Equal(1, await Q.Scalar<long>(fx.Db, "SELECT count(*) FROM received_messages WHERE session_id = $1", s));
    }

    [Fact]
    public async Task Upload_rejects_truncated_or_corrupt_gzip_with_400()
    {
        var s = Guid.NewGuid();
        var good = Gzip(SessionFile(s, Ride(s, 20)));
        var http = Client();
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync($"/api/sessions/{s}/upload", new ByteArrayContent(good[..(good.Length / 2)]))).StatusCode);
        var corrupt = good.ToArray();
        for (var i = 20; i < corrupt.Length; i += 7) corrupt[i] ^= 0xff;
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync($"/api/sessions/{s}/upload", new ByteArrayContent(corrupt))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync($"/api/sessions/{s}/upload", new ByteArrayContent([0x1f, 0x8b, 1, 2, 3]))).StatusCode);
    }

    [Fact]
    public async Task Upload_over_the_decompressed_limit_is_413()
    {
        var s = Guid.NewGuid();
        await using var host = fx.Host(ApiFixture.Key, ("Api:MaxUploadDecompressedBytes", "500"));
        var c = host.CreateClient();
        c.DefaultRequestHeaders.Add("X-Api-Key", ApiFixture.Key);
        // small on the wire, over the limit once decompressed
        var res = await c.PostAsync($"/api/sessions/{s}/upload", new ByteArrayContent(Gzip(SessionFile(s, Ride(s, 5)))));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, res.StatusCode);
        Assert.Equal(0, await Q.Scalar<long>(fx.Db, "SELECT count(*) FROM sessions WHERE id = $1", s));
    }

    [Fact]
    public async Task Upload_for_a_session_or_device_owned_by_another_is_409_and_writes_nothing()
    {
        var s = Guid.NewGuid();
        await fx.IngestAsync("telemetry", Ride(s, 1)); // session s belongs to Env.Device of ApiFixture.Vehicle
        var http = Client();
        var otherDevice = await http.PostAsync($"/api/sessions/{s}/upload", Ndjson(SessionFile(s, Ride(s, 3), device: "someone-else")));
        Assert.Equal(HttpStatusCode.Conflict, otherDevice.StatusCode);
        var s2 = Guid.NewGuid();
        var otherVehicle = await http.PostAsync($"/api/sessions/{s2}/upload", Ndjson(SessionFile(s2, Ride(s2, 3), vehicle: "other-veh")));
        Assert.Equal(HttpStatusCode.Conflict, otherVehicle.StatusCode);
        Assert.Equal(1, await Q.Scalar<long>(fx.Db, "SELECT count(*) FROM received_messages WHERE session_id = $1", s));
        Assert.Equal(0, await Q.Scalar<long>(fx.Db, "SELECT count(*) FROM sessions WHERE id = $1", s2));
    }

    // ---- auth ----

    [Fact]
    public async Task Write_endpoints_need_the_api_key()
    {
        var s = Guid.NewGuid();
        foreach (var key in new string?[] { null, "wrong", "" })
        {
            var c = Client(key);
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsync($"/api/sessions/{s}/upload", new ByteArrayContent([]))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsync("/api/events/1/ack", null)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await Client(null).GetAsync("/api/sessions?limit=1")).StatusCode); // reads are open
    }

    [Fact]
    public async Task Write_endpoints_are_refused_when_no_key_is_configured()
    {
        await using var host = fx.Host("");
        foreach (var key in new[] { "", "anything" })
        {
            var c = host.CreateClient();
            c.DefaultRequestHeaders.Add("X-Api-Key", key);
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsync("/api/events/1/ack", null)).StatusCode);
        }
    }

    // ---- queries ----

    [Fact]
    public async Task Telemetry_resolution_is_raw_for_short_ranges_and_never_exceeds_maxPoints()
    {
        var s = Guid.NewGuid();
        await fx.IngestAsync("telemetry", Ride(s, 1500)); // 15000 rpm samples over 25 min
        await fx.RefreshAggregates();
        var http = Client(null);

        var raw = (await Json(await http.GetAsync($"/api/sessions/{s}/telemetry?signals=rpm&from={Env.T0}&to={Env.T0 + 9999}")))[0];
        Assert.Equal("raw", raw.GetProperty("resolution").GetString());
        Assert.Equal(100, raw.GetProperty("t").GetArrayLength());
        Assert.Equal(1000, raw.GetProperty("avg")[0].GetDouble());
        Assert.Equal(raw.GetProperty("avg").GetRawText(), raw.GetProperty("min").GetRawText()); // raw: min = max = avg

        var secs = (await Json(await http.GetAsync($"/api/sessions/{s}/telemetry?signals=rpm&from={Env.T0}&to={Env.T0 + 299_999}&maxPoints=100")))[0];
        Assert.Equal("3s", secs.GetProperty("resolution").GetString());
        Assert.Equal(100, secs.GetProperty("t").GetArrayLength());
        Assert.Equal(Env.T0, secs.GetProperty("t")[0].GetInt64());
        Assert.Equal((1001d, 1000d, 1002d), (secs.GetProperty("avg")[0].GetDouble(), secs.GetProperty("min")[0].GetDouble(), secs.GetProperty("max")[0].GetDouble()));

        // 1500 s / 10 points = 150 s buckets: read from telemetry_1m
        var mins = (await Json(await http.GetAsync($"/api/sessions/{s}/telemetry?signals=rpm&maxPoints=10")))[0];
        Assert.Equal("150s", mins.GetProperty("resolution").GetString());
        Assert.InRange(mins.GetProperty("t").GetArrayLength(), 1, 10);
        Assert.Equal(1000, mins.GetProperty("min")[0].GetDouble());
        Assert.Equal(1000 + 179, mins.GetProperty("max")[0].GetDouble()); // minutes 0..2 = seq 0..179
        Assert.Equal(1000 + 89.5, mins.GetProperty("avg")[0].GetDouble(), 6); // weighted by sample count

        foreach (var max in new[] { 10, 37, 500, 2000, 10000 })
        {
            var all = await Json(await http.GetAsync($"/api/sessions/{s}/telemetry?signals=rpm&maxPoints={max}"));
            Assert.InRange(all[0].GetProperty("t").GetArrayLength(), 1, max);
        }
    }

    [Theory]
    [InlineData("signals=", HttpStatusCode.BadRequest)]
    [InlineData("signals=nope", HttpStatusCode.BadRequest)]
    [InlineData("signals=rpm&maxPoints=5", HttpStatusCode.BadRequest)]
    [InlineData("signals=rpm&maxPoints=10001", HttpStatusCode.BadRequest)]
    [InlineData("signals=rpm&from=-1", HttpStatusCode.BadRequest)]
    public async Task Telemetry_validates_its_query(string query, HttpStatusCode expected)
    {
        var res = await Client(null).GetAsync($"/api/sessions/{Guid.NewGuid()}/telemetry?{query}");
        Assert.Equal(expected, res.StatusCode);
    }

    [Fact]
    public async Task Unknown_session_is_404_everywhere()
    {
        var http = Client(null);
        var s = Guid.NewGuid();
        foreach (var path in new[] { "", "/telemetry?signals=rpm", "/track", "/events" })
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/sessions/{s}{path}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/devices/nope/status")).StatusCode);
    }

    [Fact]
    public async Task Sessions_are_paginated_newest_first()
    {
        // three sessions starting 1 h, 2 h and 3 h after the others in this test class
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
        var t0 = Env.T0 + 400L * 86_400_000; // later than every other test's data
        for (var i = 0; i < 3; i++)
            await fx.IngestAsync("telemetry", [Env.TelemetryJson(ids[i], 0, """[["rpm",0,1000]]""", t0 + i * 3_600_000L)]);
        var http = Client(null);

        var page = await Json(await http.GetAsync("/api/sessions?limit=2&offset=0"));
        Assert.True(page.GetProperty("total").GetInt64() >= 3);
        Assert.Equal(ids[2], page.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(ids[1], page.GetProperty("items")[1].GetProperty("id").GetGuid());
        var next = await Json(await http.GetAsync("/api/sessions?limit=1&offset=2"));
        Assert.Equal(ids[0], next.GetProperty("items")[0].GetProperty("id").GetGuid());
        var beyond = await Json(await http.GetAsync("/api/sessions?limit=5&offset=100000"));
        Assert.Equal(0, beyond.GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/sessions?limit=201")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/sessions?offset=-1")).StatusCode);

        var one = await Json(await http.GetAsync($"/api/sessions/{ids[0]}"));
        Assert.Equal((ApiFixture.Vehicle, Env.Device, "live"),
            (one.GetProperty("vehicle").GetString(), one.GetProperty("device").GetString(), one.GetProperty("source").GetString()));
        Assert.Equal(t0, one.GetProperty("startedAt").GetInt64());
    }

    [Fact]
    public async Task Events_are_listed_and_ack_is_idempotent()
    {
        var s = Guid.NewGuid();
        await fx.IngestAsync("events",
            [$$"""{"v":1,"device":"{{Env.Device}}","session":"{{s}}","seq":0,"ts":{{Env.T0}},"type":"overheat","severity":"warning","value":120.5,"detail":{"rpm":4500} }"""]);
        var http = Client();

        var list = await Json(await http.GetAsync($"/api/sessions/{s}/events"));
        Assert.Equal(1, list.GetArrayLength());
        var ev = list[0];
        Assert.Equal(("overheat", "warning", 120.5, 4500), (ev.GetProperty("type").GetString(), ev.GetProperty("severity").GetString(),
            ev.GetProperty("value").GetDouble(), ev.GetProperty("detail").GetProperty("rpm").GetInt32()));
        Assert.Equal(JsonValueKind.Null, ev.GetProperty("acknowledgedAt").ValueKind);

        var id = ev.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsync($"/api/events/{id}/ack", null)).StatusCode);
        var acked = (await Json(await http.GetAsync($"/api/sessions/{s}/events")))[0].GetProperty("acknowledgedAt").GetInt64();
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsync($"/api/events/{id}/ack", null)).StatusCode);
        Assert.Equal(acked, (await Json(await http.GetAsync($"/api/sessions/{s}/events")))[0].GetProperty("acknowledgedAt").GetInt64()); // unchanged
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync("/api/events/999999999/ack", null)).StatusCode);
    }

    [Fact]
    public async Task Devices_are_listed_and_sessions_filter_by_device()
    {
        var (sa, sb) = (Guid.NewGuid(), Guid.NewGuid());
        await fx.IngestAsync("telemetry", [Env.TelemetryJson(sa, 0, """[["rpm",0,1000]]""", Env.T0, "dev-list-a")], "dev-list-a");
        await fx.IngestAsync("telemetry", [Env.TelemetryJson(sb, 0, """[["rpm",0,1000]]""", Env.T0, "dev-list-b")], "dev-list-b");
        var http = Client(null);

        var devices = await Json(await http.GetAsync("/api/devices"));
        var ids = devices.EnumerateArray().Select(d => d.GetProperty("id").GetString()).ToList();
        Assert.Contains("dev-list-a", ids);
        Assert.Contains("dev-list-b", ids);
        Assert.Equal(ApiFixture.Vehicle, devices.EnumerateArray().First(d => d.GetProperty("id").GetString() == "dev-list-a").GetProperty("vehicle").GetString());

        var page = await Json(await http.GetAsync("/api/sessions?device=dev-list-a"));
        Assert.Equal(1, page.GetProperty("total").GetInt64());
        Assert.Equal(sa, page.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(0, (await Json(await http.GetAsync("/api/sessions?device=nobody"))).GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task Alerts_list_unacked_events_newest_first_and_acked_ones_disappear()
    {
        const string dev = "dev-alerts";
        var s = Guid.NewGuid();
        await fx.IngestAsync("events", Enumerable.Range(0, 2).Select(i =>
            $$"""{"v":1,"device":"{{dev}}","session":"{{s}}","seq":{{i}},"ts":{{Env.T0 + i * 1000L}},"type":"overheat","severity":"warning","value":{{100 + i}} }""").ToArray(), dev);
        var http = Client();

        var list = await Json(await http.GetAsync($"/api/devices/{dev}/alerts"));
        Assert.Equal([101d, 100d], list.EnumerateArray().Select(e => e.GetProperty("value").GetDouble()));
        Assert.Equal(s, list[0].GetProperty("session").GetGuid());

        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsync($"/api/events/{list[0].GetProperty("id").GetInt64()}/ack", null)).StatusCode);
        var after = await Json(await http.GetAsync($"/api/devices/{dev}/alerts"));
        Assert.Equal(1, after.GetArrayLength());
        Assert.Equal(100, after[0].GetProperty("value").GetDouble());
    }

    [Fact]
    public async Task Maintenance_returns_items_as_stored()
    {
        const string dev = "dev-maint";
        await fx.IngestAsync("telemetry", [Env.TelemetryJson(Guid.NewGuid(), 0, """[["rpm",0,1000]]""", Env.T0, dev)], dev);
        await using (var cmd = fx.Db.CreateCommand(
            "INSERT INTO maintenance_items (device_id, name, interval_hours, last_done_engine_hours) VALUES ($1, 'oil', 10, 2.5)"))
        {
            cmd.Parameters.AddWithValue(dev);
            await cmd.ExecuteNonQueryAsync();
        }
        var items = await Json(await Client(null).GetAsync($"/api/devices/{dev}/maintenance"));
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal(("oil", 10d, 2.5, JsonValueKind.Null), (items[0].GetProperty("name").GetString(), items[0].GetProperty("intervalHours").GetDouble(),
            items[0].GetProperty("lastDoneEngineHours").GetDouble(), items[0].GetProperty("lastDoneAt").ValueKind));
    }

    [Fact]
    public async Task Alerts_and_maintenance_of_an_unknown_device_are_404()
    {
        var http = Client(null);
        foreach (var path in new[] { "alerts", "maintenance" })
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/devices/nope/{path}")).StatusCode);
    }

    [Fact]
    public async Task Track_arrays_are_aligned_and_reduced()
    {
        var s = Guid.NewGuid();
        await fx.IngestAsync("telemetry", Ride(s, 300, gps: true)); // 3000 fixes
        await fx.RefreshAggregates();
        var http = Client(null);

        foreach (var (max, expected) in new[] { (100, 100), (500, 300), (5000, 3000) })
        {
            var tr = await Json(await http.GetAsync($"/api/sessions/{s}/track?maxPoints={max}"));
            var len = tr.GetProperty("t").GetArrayLength();
            Assert.Equal(expected, len);
            Assert.Equal((len, len, len), (tr.GetProperty("lat").GetArrayLength(), tr.GetProperty("lon").GetArrayLength(), tr.GetProperty("speed_kmh").GetArrayLength()));
            Assert.All(tr.GetProperty("lat").EnumerateArray(), v => Assert.InRange(v.GetDouble(), 40, 40.03));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync($"/api/sessions/{s}/track?maxPoints=9")).StatusCode);
    }

    [Fact]
    public async Task OpenApi_declares_the_key_on_write_endpoints_and_scalar_is_served()
    {
        var http = Client(null);
        var doc = await http.GetStringAsync("/openapi/v1.json");
        Assert.Contains("X-Api-Key", doc);
        var json = JsonDocument.Parse(doc).RootElement.GetProperty("paths");
        Assert.True(json.GetProperty("/api/sessions/{id}/upload").GetProperty("post").TryGetProperty("security", out _));
        Assert.False(json.GetProperty("/api/sessions").GetProperty("get").TryGetProperty("security", out _));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/scalar")).StatusCode);
    }

    // ---- live ----

    [Fact]
    public async Task Hub_delivers_telemetry_only_to_the_subscribed_device()
    {
        await WaitMqtt(fx.Factory);
        await using var a = Hub(fx.Factory);
        await using var b = Hub(fx.Factory);
        var gotA = new TaskCompletionSource<JsonElement>();
        var gotB = new List<JsonElement>();
        a.On<JsonElement>("telemetry", m => gotA.TrySetResult(m));
        b.On<JsonElement>("telemetry", m => { lock (gotB) gotB.Add(m); });
        await a.StartAsync();
        await b.StartAsync();
        await a.InvokeAsync("Subscribe", "hub-a");
        await b.InvokeAsync("Subscribe", "hub-b");

        var payload = Env.TelemetryJson(Guid.NewGuid(), 0, """[["rpm",0,3000],["rpm",100,3100],["speed_kmh",0,12]]""", Env.T0, "hub-a");
        var pub = await fx.MqttClient();
        // the API subscribes right after connecting: keep publishing until the first message arrives
        using var give = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!gotA.Task.IsCompleted && !give.IsCancellationRequested)
        {
            await ApiFixture.Publish(pub, $"{ApiFixture.Vehicle}/hub-a/telemetry", payload);
            await Task.Delay(200);
        }
        var m = await gotA.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("hub-a", m.GetProperty("device").GetString());
        Assert.Equal(Env.T0, m.GetProperty("ts").GetInt64());
        Assert.Equal(3100, m.GetProperty("values").GetProperty("rpm").GetDouble()); // last value of the batch
        Assert.Equal(12, m.GetProperty("values").GetProperty("speed_kmh").GetDouble());

        await Task.Delay(500);
        lock (gotB) Assert.Empty(gotB);
    }

    [Fact]
    public async Task Status_comes_from_the_retained_message_plus_the_database()
    {
        var s = Guid.NewGuid();
        const string dev = "dev-status";
        await fx.IngestAsync("telemetry", [Env.TelemetryJson(s, 0, """[["rpm",0,1000]]""", Env.T0, dev)], dev);
        var pub = await fx.MqttClient();
        await ApiFixture.Publish(pub, $"{ApiFixture.Vehicle}/{dev}/status",
            $$"""{"v":1,"device":"{{dev}}","online":true,"fw":"9.9.9","session":"{{s}}","ts":{{Env.T0}} }""",
            retain: true);

        // a new API instance only learns the status from the broker's retained message
        await using var host = fx.Host(ApiFixture.Key);
        var http = host.CreateClient();
        JsonElement st = default;
        using var give = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!give.IsCancellationRequested)
        {
            st = await http.GetFromJsonAsync<JsonElement>($"/api/devices/{dev}/status");
            if (st.GetProperty("online").ValueKind == JsonValueKind.True) break;
            await Task.Delay(200);
        }
        Assert.Equal(JsonValueKind.True, st.GetProperty("online").ValueKind);
        Assert.Equal("9.9.9", st.GetProperty("fw").GetString());
        Assert.Equal(ApiFixture.Vehicle, st.GetProperty("vehicle").GetString());
        Assert.Equal(s, st.GetProperty("session").GetGuid()); // the open session
        Assert.True(st.GetProperty("lastSeenAt").GetInt64() > 0);
    }

    private static HubConnection Hub(WebApplicationFactory<Program> f)
    {
        var server = f.Server;
        return new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "/hubs/live"), o =>
            {
                o.HttpMessageHandlerFactory = _ => server.CreateHandler();
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling; // TestServer has no WebSockets here
            }).Build();
    }

    private static async Task WaitMqtt(WebApplicationFactory<Program> f)
    {
        var http = f.CreateClient();
        using var give = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!give.IsCancellationRequested
               && !(await http.GetFromJsonAsync<JsonElement>("/health")).GetProperty("mqtt").GetBoolean())
            await Task.Delay(200);
    }
}
