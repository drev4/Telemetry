namespace Ltz.Ingest.Core;

/// <summary>Physical/sensor limits of a signal; a missing bound means unbounded. The key set defines the known signals.</summary>
public sealed class SignalRange
{
    public double? Min { get; set; }
    public double? Max { get; set; }
}

public sealed class IngestOptions
{
    public const string Section = "Ingest";

    public string VehiclesPath { get; set; } = "vehicles";
    public TimeSpan SessionIdleTimeout { get; set; } = TimeSpan.FromMinutes(2);
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromMilliseconds(500);
    public int FlushRows { get; set; } = 5000;
    public int QueueCapacity { get; set; } = 10000;
    public Dictionary<string, SignalRange> SignalRanges { get; set; } = new();
}
