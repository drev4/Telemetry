using System.IO.Compression;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Ltz.Contracts;

namespace Ltz.Ingest.Core;

/// <summary>The file is unusable as a whole (bad header or session); the upload answers 400.</summary>
public sealed class InvalidSessionFileException(string message) : Exception(message);

/// <summary>The decompressed content exceeds the allowed size (gzip bomb protection); the upload answers 413.</summary>
public sealed class FileTooLargeException : Exception;

/// <summary>Counts the bytes read and throws past the limit.</summary>
internal sealed class LimitedStream(Stream inner, long max) : Stream
{
    private long _read;
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        var n = await inner.ReadAsync(buffer, ct);
        if ((_read += n) > max) throw new FileTooLargeException();
        return n;
    }
    public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long o, SeekOrigin f) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException();
    public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
}

/// <summary>
/// Reads a session file (.ndjson or .ndjson.gz, docs/data-contract.md) as a stream of validated messages.
/// Untrusted input: a line is capped at 1 MiB so a gzip bomb cannot exhaust memory through one huge line.
/// </summary>
public sealed class SessionFileReader(MessageParser parser, IngestMetrics metrics)
{
    private const int MaxLine = 1024 * 1024;

    /// <summary>
    /// Yields one item per non-blank line after the header; null = rejected (counted in the metrics).
    /// <paramref name="onHeader"/> runs with (vehicle, device) before the first message is yielded.
    /// Throws <see cref="FileTooLargeException"/> past <paramref name="maxBytes"/> of decompressed content.
    /// </summary>
    public async IAsyncEnumerable<IngestMessage?> ReadAsync(Stream body, Guid session, long maxBytes,
        Func<string, string, Task>? onHeader = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var (raw, gzip) = await OpenAsync(body, ct);
        var data = new LimitedStream(raw, maxBytes);
        string? vehicle = null, device = null;
        await foreach (var line in Lines(data, gzip, ct))
        {
            if (vehicle is null)
            {
                (vehicle, device) = Header(line, session);
                if (onHeader is not null) await onHeader(vehicle, device);
                continue;
            }
            yield return Message(line, $"{vehicle}/{device}/", session);
        }
        if (vehicle is null) throw new InvalidSessionFileException("empty file, expected a header line");
    }

    private static async Task<(Stream Data, bool Gzip)> OpenAsync(Stream body, CancellationToken ct)
    {
        var pipe = PipeReader.Create(body);
        ReadResult r;
        while (true)
        {
            r = await pipe.ReadAsync(ct);
            if (r.Buffer.Length >= 2 || r.IsCompleted) break;
            pipe.AdvanceTo(r.Buffer.Start, r.Buffer.End); // examined everything: wait for more bytes
        }
        var gzip = r.Buffer.Length >= 2 && r.Buffer.FirstSpan[0] == 0x1f && r.Buffer.Slice(1, 1).FirstSpan[0] == 0x8b;
        pipe.AdvanceTo(r.Buffer.Start); // consume nothing: the stream below re-reads the peeked bytes
        var raw = pipe.AsStream();
        return (gzip ? new GZipStream(raw, CompressionMode.Decompress) : raw, gzip);
    }

    private static (string Vehicle, string Device) Header(byte[]? line, Guid session)
    {
        try
        {
            if (line is null) throw new InvalidSessionFileException("header line too long");
            using var doc = JsonDocument.Parse(line);
            var h = doc.RootElement;
            if (h.ValueKind != JsonValueKind.Object || Str(h, "type") != "header")
                throw new InvalidSessionFileException("first line must be the header");
            if (!h.TryGetProperty("v", out var v) || !v.TryGetInt64(out var ver) || ver != 1)
                throw new InvalidSessionFileException("unsupported header version");
            if (Str(h, "vehicle") is not { } vehicle || !MessageParser.IsId(vehicle)
                || Str(h, "device") is not { } device || !MessageParser.IsId(device))
                throw new InvalidSessionFileException("header vehicle/device missing or not a valid id");
            if (!Guid.TryParseExact(Str(h, "session"), "D", out var s) || s != session)
                throw new InvalidSessionFileException("header session differs from the URL");
            return (vehicle, device);
        }
        catch (JsonException) { throw new InvalidSessionFileException("header is not valid JSON"); }
    }

    private IngestMessage? Message(byte[]? line, string topicPrefix, Guid session)
    {
        if (line is null) return Rejected("bad_json"); // over the line limit
        string kind;
        try
        {
            // parsed twice (kind here, fields in MessageParser): lines are ~1 s of samples, cheap next to the insert
            using var doc = JsonDocument.Parse(line);
            kind = doc.RootElement.ValueKind != JsonValueKind.Object ? "" :
                doc.RootElement.TryGetProperty("samples", out _) ? "telemetry" :
                doc.RootElement.TryGetProperty("type", out _) ? "events" : "";
        }
        catch (JsonException) { kind = ""; }
        if (kind == "") return Rejected("bad_json");

        var m = parser.Parse(topicPrefix + kind, line);
        var s = m switch { TelemetryMessage t => t.Session, EventMessage e => e.Session, _ => session };
        return s == session || m is null ? m : Rejected("session_mismatch");
    }

    private IngestMessage? Rejected(string reason)
    {
        metrics.Rejected(reason);
        return null;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    /// <summary>Non-blank lines; null for a line over MaxLine (skipped without buffering it).</summary>
    private static async IAsyncEnumerable<byte[]?> Lines(Stream s, bool gzip, [EnumeratorCancellation] CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        var line = new MemoryStream();
        var (pos, len, tooLong) = (0, 0, false);
        while (true)
        {
            if (pos == len)
            {
                len = await s.ReadAsync(buf, ct);
                pos = 0;
                if (len == 0) break;
            }
            var nl = Array.IndexOf(buf, (byte)'\n', pos, len - pos);
            var end = nl < 0 ? len : nl;
            if (!tooLong)
            {
                if (line.Length + end - pos > MaxLine) { tooLong = true; line.SetLength(0); }
                else line.Write(buf, pos, end - pos);
            }
            pos = nl < 0 ? len : nl + 1;
            if (nl < 0) continue;
            if (tooLong) yield return null;
            else if (line.Length > 0) yield return line.ToArray();
            line.SetLength(0);
            tooLong = false;
        }
        // GZipStream does not report a truncated stream; writers end every line with a newline, so a partial last line means truncation
        if (gzip && (tooLong || line.Length > 0)) throw new InvalidDataException("truncated gzip stream");
        if (tooLong) yield return null;
        else if (line.Length > 0) yield return line.ToArray();
    }
}
