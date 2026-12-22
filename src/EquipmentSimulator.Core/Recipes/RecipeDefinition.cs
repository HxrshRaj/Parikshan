using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EquipmentSimulator.Core.Process;

namespace EquipmentSimulator.Core.Recipes;

/// <summary>Lifecycle of one recipe version under change control.</summary>
public enum RecipeVersionStatus
{
    /// <summary>Submitted by an author, waiting for an approver. Cannot run.</summary>
    PendingApproval,

    /// <summary>Approved and currently the live version for production. Exactly one per recipe at most.</summary>
    Active,

    /// <summary>Was approved and live earlier; replaced by a newer active version. Can be rolled back to.</summary>
    Superseded,

    /// <summary>Rejected by an approver. Never runs.</summary>
    Rejected
}

/// <summary>
/// The content of a recipe: how many steps it runs, the simulated step
/// failure rate, and named process setpoints (for example
/// <c>ChamberTemperatureC = 65</c>). Immutable; a change always produces a
/// new version.
/// </summary>
public sealed record RecipeContent
{
    public RecipeContent(int stepCount, double stepFailureRate, IReadOnlyDictionary<string, double>? setpoints = null)
    {
        // Reuse ProcessRecipe's validation so a recipe that can be approved can always be run.
        _ = new ProcessRecipe("validation", stepCount, stepFailureRate);
        StepCount = stepCount;
        StepFailureRate = stepFailureRate;
        Setpoints = new SortedDictionary<string, double>(
            (setpoints ?? new Dictionary<string, double>()).ToDictionary(kv => kv.Key, kv => kv.Value),
            StringComparer.Ordinal);
    }

    public int StepCount { get; }

    public double StepFailureRate { get; }

    /// <summary>Setpoints, sorted by name so the checksum and diffs are deterministic.</summary>
    public IReadOnlyDictionary<string, double> Setpoints { get; }

    /// <summary>A canonical text form: one "key=value" line per field, sorted.</summary>
    public string ToCanonicalString()
    {
        var sb = new StringBuilder();
        sb.Append("StepCount=").Append(StepCount.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("StepFailureRate=").Append(StepFailureRate.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        foreach (var (key, value) in Setpoints)
        {
            sb.Append("Setpoint.").Append(key).Append('=').Append(value.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>SHA-256 of the canonical form, lowercase hex. Used to prove what was approved is what runs.</summary>
    public string Checksum() =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ToCanonicalString()))).ToLowerInvariant();

    public bool Equals(RecipeContent? other) => other is not null && ToCanonicalString() == other.ToCanonicalString();

    public override int GetHashCode() => ToCanonicalString().GetHashCode(StringComparison.Ordinal);
}

/// <summary>One immutable version of a recipe plus its change-control metadata.</summary>
public sealed record RecipeVersion(
    string RecipeId,
    int Version,
    RecipeContent Content,
    string Checksum,
    string Author,
    string ChangeReason,
    DateTimeOffset CreatedUtc,
    RecipeVersionStatus Status,
    string? ReviewedBy,
    DateTimeOffset? ReviewedUtc,
    string? ReviewComment)
{
    /// <summary>Builds the runnable recipe. Only meaningful for an <see cref="RecipeVersionStatus.Active"/> version.</summary>
    public ProcessRecipe ToProcessRecipe() => new($"{RecipeId}@v{Version}", Content.StepCount, Content.StepFailureRate);
}
