using System.Text.Json;
using System.Text.RegularExpressions;
using Ltz.Contracts;

namespace Ltz.Ingest.Core;

/// <summary>
/// Validates a raw payload against the v1 contract. Rejections are counted by reason and return null;
/// this is the only place that touches untrusted input (shared by MQTT and file upload).
/// </summary>
public sealed partial class MessageParser(IngestOptions options, IngestMetrics metrics)
{
    // ids end up in file paths (vehicles/{vehicle}.yaml), so keep them to a safe charset
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex IdPattern();

    public static bool IsId(string s) => IdPattern().IsMatch(s);

    private sealed class Reject(string reason) : Exception(reason);

    public IngestMessage? Parse(string topic, byte[] payload)
    {
        var parts = topic.Split('/');
        if (parts.Length != 3 || !IsId(parts[0]) || !IsId(parts[1]))
            return Rejected("bad_topic");
        var (vehicle, device, kind) = (parts[0], parts[1], parts[2]);
        if (kind == "rider")
        {
            metrics.Unhandled("rider"); // format defined in block C
            return null;
        }
        if (kind is not ("telemetry" or "events" or "status"))
            return Rejected("bad_topic");

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new Reject("bad_json");
            if (!root.TryGetProperty("v", out var v) || !Long(v, out var ver)) throw new Reject("missing_field");
            if (ver != 1) throw new Reject("version");
            if (Str(root, "device") != device) throw new Reject("device_mismatch");

            return kind switch
            {
                "telemetry" => Telemetry(root, vehicle, device),
                "events" => Event(root, vehicle, device),
                _ => Status(root, vehicle, device),
            };
        }
        catch (Reject r) { return Rejected(r.Message); }
        catch (JsonException) { return Rejected("bad_json"); }
    }

    private IngestMessage? Rejected(string reason)
    {
        metrics.Rejected(reason);
        return null;
    }

    private TelemetryMessage Telemetry(JsonElement e, string vehicle, string device)
    {
        var session = Session(e);
        var seq = Seq(e);
        var t0 = Time(e, "t0");
        if (!e.TryGetProperty("samples", out var arr) || arr.ValueKind != JsonValueKind.Array) throw new Reject("missing_field");
        var samples = new List<Sample>(arr.GetArrayLength());
        foreach (var s in arr.EnumerateArray())
        {
            if (s.ValueKind != JsonValueKind.Array || s.GetArrayLength() != 3
                || s[0].ValueKind != JsonValueKind.String
                || !Long(s[1], out var off) || off is < 0 or > 86_400_000
                || s[2].ValueKind != JsonValueKind.Number || !s[2].TryGetDouble(out var val) || !double.IsFinite(val))
                throw new Reject("bad_samples");
            var signal = s[0].GetString()!;
            if (!options.SignalRanges.TryGetValue(signal, out var range)) { metrics.Filtered("unknown"); continue; }
            if (val < range.Min || val > range.Max) { metrics.Filtered(signal); continue; }
            samples.Add(new Sample(signal, off, val));
        }
        return new TelemetryMessage(vehicle, device, session, seq, t0, samples);
    }

    private EventMessage Event(JsonElement e, string vehicle, string device)
    {
        double? value = null;
        if (e.TryGetProperty("value", out var v) && v.ValueKind != JsonValueKind.Null)
        {
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var d) || !double.IsFinite(d)) throw new Reject("missing_field");
            value = d;
        }
        string? detail = e.TryGetProperty("detail", out var det) && det.ValueKind != JsonValueKind.Null ? det.GetRawText() : null;
        if (detail?.Contains("\\u0000") == true) throw new Reject("bad_json"); // jsonb cannot store NUL
        var type = Str(e, "type") ?? throw new Reject("missing_field");
        var severity = Str(e, "severity") ?? throw new Reject("missing_field");
        if (type.Contains('\0') || severity.Contains('\0')) throw new Reject("bad_json"); // text cannot store NUL
        return new EventMessage(vehicle, device, Session(e), Seq(e), Time(e, "ts"), type, severity, value, detail);
    }

    private StatusMessage Status(JsonElement e, string vehicle, string device)
    {
        if (!e.TryGetProperty("online", out var on) || on.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new Reject("missing_field");
        Guid? session = e.TryGetProperty("session", out var s) && s.ValueKind != JsonValueKind.Null ? Session(e) : null;
        return new StatusMessage(vehicle, device, on.GetBoolean(), Str(e, "fw"), session, Time(e, "ts"));
    }

    private static bool Long(JsonElement e, out long n)
    {
        n = 0;
        return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out n);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && p.GetString() is { Length: > 0 } s ? s : null;

    private static Guid Session(JsonElement e)
    {
        var s = Str(e, "session") ?? throw new Reject("missing_field");
        return Guid.TryParseExact(s, "D", out var g) ? g : throw new Reject("bad_session");
    }

    private static long Seq(JsonElement e) =>
        e.TryGetProperty("seq", out var p) && Long(p, out var n) && n >= 0 ? n : throw new Reject("missing_field");

    private static long Time(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var p) || !Long(p, out var ms)) throw new Reject("missing_field");
        // 0 .. 9999-12-31 keeps DateTime and timestamptz conversions safe
        return ms is >= 0 and <= 253402300799999 ? ms : throw new Reject("missing_field");
    }
}
