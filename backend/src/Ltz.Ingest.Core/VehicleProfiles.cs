using System.Globalization;
using Microsoft.Extensions.Logging;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Ltz.Ingest.Core;

/// <summary>Thresholds from vehicles/{vehicle}.yaml. Null = TODO (pending manual or measurement) or missing profile.</summary>
public sealed record Thresholds(double? EngineHoursMinRpm, double? ImpactG);

public sealed class VehicleProfiles(IngestOptions options, ILogger<VehicleProfiles> log)
{
    private sealed class Profile { public Engine? Engine { get; set; } public Alerts? Alerts { get; set; } }
    private sealed class Engine { public string? EngineHoursMinRpm { get; set; } }
    private sealed class Alerts { public string? ImpactG { get; set; } }

    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties().Build();

    // not cached: sessions close rarely, and filling a TODO in the YAML then takes effect without a restart
    public Thresholds Get(string vehicle)
    {
        var path = Path.Combine(options.VehiclesPath, vehicle + ".yaml");
        if (!File.Exists(path))
        {
            log.LogWarning("No vehicle profile at {Path}; thresholds unavailable", path);
            return new Thresholds(null, null);
        }
        var p = Yaml.Deserialize<Profile?>(File.ReadAllText(path));
        return new Thresholds(Num(p?.Engine?.EngineHoursMinRpm), Num(p?.Alerts?.ImpactG));
    }

    private static double? Num(string? s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null; // "TODO" -> null
}
