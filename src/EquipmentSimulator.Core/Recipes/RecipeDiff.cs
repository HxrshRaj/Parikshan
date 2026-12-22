namespace EquipmentSimulator.Core.Recipes;

/// <summary>How one field changed between two recipe versions.</summary>
public enum RecipeChangeKind
{
    Added,
    Removed,
    Modified
}

/// <summary>One field-level difference between two recipe versions.</summary>
public sealed record RecipeFieldChange(string Field, RecipeChangeKind Kind, string? OldValue, string? NewValue);

/// <summary>Field-level diff between two recipe contents, computed from their canonical forms.</summary>
public static class RecipeDiff
{
    public static IReadOnlyList<RecipeFieldChange> Compare(RecipeContent from, RecipeContent to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        var before = Parse(from);
        var after = Parse(to);
        var changes = new List<RecipeFieldChange>();

        foreach (var key in before.Keys.Union(after.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            var inBefore = before.TryGetValue(key, out var oldValue);
            var inAfter = after.TryGetValue(key, out var newValue);

            if (inBefore && !inAfter)
            {
                changes.Add(new RecipeFieldChange(key, RecipeChangeKind.Removed, oldValue, null));
            }
            else if (!inBefore && inAfter)
            {
                changes.Add(new RecipeFieldChange(key, RecipeChangeKind.Added, null, newValue));
            }
            else if (oldValue != newValue)
            {
                changes.Add(new RecipeFieldChange(key, RecipeChangeKind.Modified, oldValue, newValue));
            }
        }

        return changes;
    }

    private static Dictionary<string, string> Parse(RecipeContent content) =>
        content.ToCanonicalString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
}
