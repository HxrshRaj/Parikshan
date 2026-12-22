namespace EquipmentSimulator.Core.Recipes;

/// <summary>Thrown when a change-control rule refuses an action (for example self-approval, or approving twice).</summary>
public sealed class RecipeChangeException : Exception
{
    public RecipeChangeException(string message)
        : base(message)
    {
    }
}
