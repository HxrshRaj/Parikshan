using System.Text.Json;
using System.Text.Json.Serialization;

namespace EquipmentSimulator.Qualification;

/// <summary>
/// The approved installation baseline that IQ compares the live install
/// against. Kept as a versioned JSON file in the repository
/// (<c>qualification/iq-manifest.json</c>), so changing the baseline is
/// itself a reviewed change.
/// </summary>
public sealed record InstallationManifest
{
    public required string EquipmentId { get; init; }

    public required int RequiredRuntimeMajorVersion { get; init; }

    public required string CoreAssemblyVersion { get; init; }

    public required string ConfigurationChecksum { get; init; }

    public required IReadOnlyList<string> RequiredSensors { get; init; }

    public double MaxInitializationFailureRate { get; init; } = 0.05;

    public IReadOnlyList<string> RequiredRecipes { get; init; } = Array.Empty<string>();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static InstallationManifest Parse(string json) =>
        JsonSerializer.Deserialize<InstallationManifest>(json, JsonOptions)
        ?? throw new InvalidDataException("Installation manifest is empty.");

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
