namespace EquipmentSimulator.Core.Process;

/// <summary>
/// Describes a process run: how many discrete steps it has, and the
/// per-step probability of a simulated transient failure (e.g. a gas flow
/// controller momentarily out of spec). Validated eagerly so a bad recipe
/// fails fast at construction rather than surfacing confusingly mid-run.
/// </summary>
public sealed class ProcessRecipe
{
    public string RecipeId { get; }
    public int StepCount { get; }
    public double StepFailureRate { get; }

    public ProcessRecipe(string recipeId, int stepCount, double stepFailureRate = 0.0)
    {
        if (string.IsNullOrWhiteSpace(recipeId))
        {
            throw new ArgumentException("Recipe ID must not be empty.", nameof(recipeId));
        }

        if (stepCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(stepCount), stepCount, "Step count must be positive.");
        }

        if (stepFailureRate < 0.0 || stepFailureRate > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(stepFailureRate), stepFailureRate, "Step failure rate must be between 0 and 1.");
        }

        RecipeId = recipeId;
        StepCount = stepCount;
        StepFailureRate = stepFailureRate;
    }
}
