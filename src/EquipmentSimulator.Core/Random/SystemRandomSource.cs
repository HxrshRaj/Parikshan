namespace EquipmentSimulator.Core.Random;

/// <summary>
/// Production implementation of <see cref="IRandomSource"/> backed by
/// <see cref="System.Random"/>. An explicit seed can be supplied for
/// reproducible-but-still-stochastic runs (useful for demoing failure
/// scenarios without full determinism); omit it for true randomness.
/// </summary>
public sealed class SystemRandomSource : IRandomSource
{
    private readonly System.Random _random;

    public SystemRandomSource() => _random = new System.Random();

    public SystemRandomSource(int seed) => _random = new System.Random(seed);

    public double NextDouble() => _random.NextDouble();
}
