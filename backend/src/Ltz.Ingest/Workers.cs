using System.Threading.Channels;
using Ltz.Contracts;
using Ltz.Ingest.Core;

namespace Ltz.Ingest;

public sealed class WriterService(BatchWriter writer, Channel<IngestMessage> channel) : BackgroundService
{
    // CancellationToken.None: on shutdown MqttWorker completes the channel and this drains what is left
    protected override Task ExecuteAsync(CancellationToken _) => writer.RunAsync(channel.Reader, CancellationToken.None);
}

public sealed class IdleSessionService(SessionCloser closer, IngestOptions options, ILogger<IdleSessionService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try { await closer.CloseIdleAsync(options.SessionIdleTimeout, ct); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Idle session sweep failed"); }
            }
        }
        catch (OperationCanceledException) { }
    }
}
