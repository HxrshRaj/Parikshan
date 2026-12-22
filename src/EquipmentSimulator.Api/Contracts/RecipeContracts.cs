using EquipmentSimulator.Core.Recipes;

namespace EquipmentSimulator.Api.Contracts;

public sealed record SubmitRecipeRequest(string Author, string ChangeReason, int StepCount, double StepFailureRate, Dictionary<string, double>? Setpoints);

public sealed record ReviewRequest(string Reviewer, string? Comment);

public sealed record RollbackRequest(int ToVersion, string Actor, string Reason);

public sealed record RecipeSummaryResponse(string RecipeId, int? ActiveVersion, string? ActiveChecksum, int VersionCount);

public sealed record RecipeVersionResponse(
    string RecipeId, int Version, string Status, int StepCount, double StepFailureRate, IReadOnlyDictionary<string, double> Setpoints,
    string Checksum, string Author, string ChangeReason, DateTimeOffset CreatedUtc, string? ReviewedBy, DateTimeOffset? ReviewedUtc, string? ReviewComment)
{
    public static RecipeVersionResponse From(RecipeVersion v) => new(
        v.RecipeId, v.Version, v.Status.ToString(), v.Content.StepCount, v.Content.StepFailureRate, v.Content.Setpoints,
        v.Checksum, v.Author, v.ChangeReason, v.CreatedUtc, v.ReviewedBy, v.ReviewedUtc, v.ReviewComment);
}

public sealed record AuditTrailResponse(bool ChainIntact, long? FirstBrokenSequence, IReadOnlyList<AuditEntry> Entries);

public sealed record CommandResponse(string Ack, string Message);
