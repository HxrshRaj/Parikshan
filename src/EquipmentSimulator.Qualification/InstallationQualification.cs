using System.Globalization;
using System.Reflection;
using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Recipes;

namespace EquipmentSimulator.Qualification;

/// <summary>What IQ inspects: the live runtime, the live configuration, and the live recipe store.</summary>
public sealed record InstallationSnapshot(
    Version RuntimeVersion,
    string CoreAssemblyVersion,
    EquipmentOptions Options,
    RecipeStore? Recipes)
{
    public static InstallationSnapshot Capture(EquipmentOptions options, RecipeStore? recipes) => new(
        Environment.Version,
        typeof(WaferHandlingRobot).Assembly.GetName().Version?.ToString() ?? "unknown",
        options,
        recipes);
}

/// <summary>Installation Qualification: compares an <see cref="InstallationSnapshot"/> with the approved <see cref="InstallationManifest"/>.</summary>
public static class InstallationQualification
{
    public static IReadOnlyList<QualificationTestResult> Run(InstallationManifest manifest, InstallationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(snapshot);

        var results = new List<QualificationTestResult>();
        var n = 0;
        string NextId() => $"IQ-{++n:D3}";

        results.Add(Result(
            NextId(), ".NET runtime version",
            $"Runtime major version equals {manifest.RequiredRuntimeMajorVersion}",
            $"{manifest.RequiredRuntimeMajorVersion}.x",
            snapshot.RuntimeVersion.ToString(),
            snapshot.RuntimeVersion.Major == manifest.RequiredRuntimeMajorVersion));

        results.Add(Result(
            NextId(), "Simulator core assembly version",
            "Installed EquipmentSimulator.Core version equals the approved version",
            manifest.CoreAssemblyVersion,
            snapshot.CoreAssemblyVersion,
            snapshot.CoreAssemblyVersion == manifest.CoreAssemblyVersion));

        var checksum = ConfigurationFingerprint.Compute(snapshot.Options);
        results.Add(Result(
            NextId(), "Configuration checksum",
            "SHA-256 of the installed equipment configuration equals the approved baseline",
            manifest.ConfigurationChecksum,
            checksum,
            string.Equals(checksum, manifest.ConfigurationChecksum, StringComparison.OrdinalIgnoreCase)));

        results.Add(Result(
            NextId(), "Self-test failure rate within limit",
            $"InitializationFailureRate <= {F(manifest.MaxInitializationFailureRate)}",
            $"<= {F(manifest.MaxInitializationFailureRate)}",
            F(snapshot.Options.InitializationFailureRate),
            snapshot.Options.InitializationFailureRate <= manifest.MaxInitializationFailureRate));

        foreach (var sensor in manifest.RequiredSensors)
        {
            var profile = snapshot.Options.SensorProfiles.FirstOrDefault(p => p.Name == sensor);
            results.Add(Result(
                NextId(), $"Required sensor present: {sensor}",
                "Sensor is configured",
                "present",
                profile is null ? "missing" : "present",
                profile is not null));

            if (profile is not null)
            {
                var nominalInBand = profile.Nominal >= profile.MinValid && profile.Nominal <= profile.MaxValid;
                results.Add(Result(
                    NextId(), $"Sensor range sane: {sensor}",
                    "MinValid <= Nominal <= MaxValid",
                    "nominal inside valid band",
                    $"min={F(profile.MinValid)} nominal={F(profile.Nominal)} max={F(profile.MaxValid)}",
                    nominalInBand));
            }
        }

        foreach (var recipeId in manifest.RequiredRecipes)
        {
            var active = snapshot.Recipes is null || !snapshot.Recipes.RecipeIds.Contains(recipeId)
                ? null
                : snapshot.Recipes.GetActive(recipeId);
            results.Add(Result(
                NextId(), $"Approved recipe installed: {recipeId}",
                "Recipe exists and has an approved, active version",
                "active version present",
                active is null ? "no active version" : $"v{active.Version} checksum {active.Checksum[..12]}",
                active is not null));
        }

        return results;
    }

    private static QualificationTestResult Result(string id, string title, string criterion, string expected, string actual, bool passed) =>
        new(id, QualificationPhase.IQ, title, criterion, expected, actual, passed);

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
