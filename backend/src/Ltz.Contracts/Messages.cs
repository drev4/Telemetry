namespace Ltz.Contracts;

// Validated v1 messages of docs/data-contract.md. Vehicle comes from the topic, not from the payload.
public abstract record IngestMessage(string Vehicle, string Device);

/// <summary>One sample: offset in ms relative to the message t0.</summary>
public sealed record Sample(string Signal, long OffsetMs, double Value);

public sealed record TelemetryMessage(
    string Vehicle, string Device, Guid Session, long Seq, long T0, IReadOnlyList<Sample> Samples)
    : IngestMessage(Vehicle, Device);

public sealed record EventMessage(
    string Vehicle, string Device, Guid Session, long Seq, long Ts,
    string Type, string Severity, double? Value, string? DetailJson)
    : IngestMessage(Vehicle, Device);

public sealed record StatusMessage(
    string Vehicle, string Device, bool Online, string? Fw, Guid? Session, long Ts)
    : IngestMessage(Vehicle, Device);
