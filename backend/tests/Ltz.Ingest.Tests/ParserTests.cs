using Ltz.Contracts;

namespace Ltz.Ingest.Tests;

public class ParserTests
{
    private static readonly Guid S = Guid.NewGuid();

    [Fact]
    public void Glitch_values_and_unknown_signals_are_dropped_and_counted()
    {
        using var env = new Env(null!);
        var msg = (TelemetryMessage)env.Parse("telemetry", Env.TelemetryJson(S, 1,
            """[["rpm",0,4210],["rpm",50,-999],["speed_kmh",0,99999],["speed_kmh",50,42.5],["bogus",0,1]]"""))!;

        Assert.Equal(["rpm", "speed_kmh"], msg.Samples.Select(s => s.Signal));
        Assert.Equal(1, env.Probe["ingest_samples_filtered_total|rpm"]);
        Assert.Equal(1, env.Probe["ingest_samples_filtered_total|speed_kmh"]);
        Assert.Equal(1, env.Probe["ingest_samples_filtered_total|unknown"]);
    }

    [Theory]
    [InlineData("""{"v":2,"device":"dev-1","session":"{S}","seq":1,"t0":1,"samples":[]}""", "version")]
    [InlineData("""{"v":1,"device":"other","session":"{S}","seq":1,"t0":1,"samples":[]}""", "device_mismatch")]
    [InlineData("""{"v":1,"device":"dev-1","session":"nope","seq":1,"t0":1,"samples":[]}""", "bad_session")]
    [InlineData("""{"v":1,"device":"dev-1","session":"{S}","t0":1,"samples":[]}""", "missing_field")]
    [InlineData("""{"v":1,"device":"dev-1","session":"{S}","seq":"1","t0":1,"samples":[]}""", "missing_field")]
    [InlineData("""{"v":1,"device":"dev-1","session":"{S}","seq":1,"t0":1,"samples":[["rpm",0]]}""", "bad_samples")]
    [InlineData("""{"v":1,"device":"dev-1","session":"{S}","seq":1,"t0":1,"samples":[["rpm",0,"x"]]}""", "bad_samples")]
    [InlineData("not json", "bad_json")]
    [InlineData("[1,2]", "bad_json")]
    public void Invalid_payload_is_rejected_with_reason(string json, string reason)
    {
        using var env = new Env(null!);
        Assert.Null(env.Parse("telemetry", json.Replace("{S}", S.ToString())));
        Assert.Equal(1, env.Probe["ingest_messages_rejected_total|" + reason]);
    }

    [Fact]
    public void Bad_topic_is_rejected_and_rider_is_counted_unhandled()
    {
        using var env = new Env(null!);
        Assert.Null(env.Parse("telemetry", "{}", vehicle: "../etc"));
        Assert.Equal(1, env.Probe["ingest_messages_rejected_total|bad_topic"]);
        Assert.Null(env.Parse("rider", "{}"));
        Assert.Equal(1, env.Probe["ingest_unhandled_total|rider"]);
    }

    [Fact]
    public void Status_and_event_parse()
    {
        using var env = new Env(null!);
        var st = (StatusMessage)env.Parse("status", $$"""{"v":1,"device":"dev-1","online":false,"fw":"0.1.0","session":"{{S}}","ts":5}""")!;
        Assert.False(st.Online);
        Assert.Equal(S, st.Session);
        var ev = (EventMessage)env.Parse("events", $$$"""{"v":1,"device":"dev-1","session":"{{{S}}}","seq":3,"ts":9,"type":"impact","severity":"warning","value":4.5,"detail":{"a":1}}""")!;
        Assert.Equal(("impact", 4.5, """{"a":1}"""), (ev.Type, ev.Value, ev.DetailJson));
    }
}
