using System.Diagnostics.Metrics;

namespace Ltz.Ingest.Core;

public sealed class IngestMetrics : IDisposable
{
    public const string MeterName = "Ltz.Ingest";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _rejected, _filtered, _duplicates, _rows, _unhandled;

    /// <summary>Set by the host to the current channel length.</summary>
    public Func<int> QueueDepth { get; set; } = () => 0;

    public IngestMetrics()
    {
        _rejected = _meter.CreateCounter<long>("ingest_messages_rejected_total");
        _filtered = _meter.CreateCounter<long>("ingest_samples_filtered_total");
        _duplicates = _meter.CreateCounter<long>("ingest_duplicates_total");
        _rows = _meter.CreateCounter<long>("ingest_rows_written_total");
        _unhandled = _meter.CreateCounter<long>("ingest_unhandled_total");
        _meter.CreateObservableGauge("ingest_queue_depth", () => QueueDepth());
    }

    public void Rejected(string reason) => _rejected.Add(1, new KeyValuePair<string, object?>("reason", reason));
    public void Filtered(string signal) => _filtered.Add(1, new KeyValuePair<string, object?>("signal", signal));
    public void Duplicate(long n) => _duplicates.Add(n);
    public void RowsWritten(long n) => _rows.Add(n);
    public void Unhandled(string topic) => _unhandled.Add(1, new KeyValuePair<string, object?>("topic", topic));

    public void Dispose() => _meter.Dispose();
}
