using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Ltz.Ingest.Core;

public static class IngestServiceCollectionExtensions
{
    /// <summary>
    /// Registers the pipeline shared by the ingest service and the API. Options come from ingestsettings.json
    /// (next to the assembly) with the host configuration on top, so environment variables still win.
    /// </summary>
    public static IServiceCollection AddIngestCore(this IServiceCollection services, IConfiguration config)
    {
        // resolved lazily so settings added after this call (e.g. by a test host) are seen
        services.AddSingleton(_ => new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "ingestsettings.json"), optional: false)
            .AddConfiguration(config)
            .Build().GetSection(IngestOptions.Section).Get<IngestOptions>() ?? new IngestOptions());
        services.AddSingleton(_ => NpgsqlDataSource.Create(
            config.GetConnectionString("Telemetry") ?? throw new InvalidOperationException("ConnectionStrings:Telemetry is not set")));
        services.AddSingleton<IngestMetrics>();
        services.AddSingleton<MessageParser>();
        services.AddSingleton<SessionFileReader>();
        services.AddSingleton<VehicleProfiles>();
        services.AddSingleton<SessionCloser>();
        services.AddSingleton<BatchWriter>();
        return services;
    }
}
