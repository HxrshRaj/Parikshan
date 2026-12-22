namespace EquipmentSimulator.Core.Recipes;

/// <summary>The approved production recipe every fresh simulator starts with (simulated data).</summary>
public static class RecipeSeed
{
    public const string PlasmaEtch = "PLASMA-ETCH";

    public static RecipeStore CreateDefault(Func<DateTimeOffset>? clock = null)
    {
        var store = new RecipeStore(clock);
        var v1 = store.Submit(
            PlasmaEtch,
            new RecipeContent(5, 0.002, new Dictionary<string, double> { ["ChamberTemperatureC"] = 65, ["ChamberPressureTorr"] = 1.2 }),
            "process.engineer",
            "Initial release");
        store.Approve(PlasmaEtch, v1.Version, "quality.engineer", "Released for production");
        return store;
    }
}
