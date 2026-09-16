namespace EquipmentSimulator.Core.Random;

/// <summary>
/// Abstraction over a source of uniform random doubles in [0, 1). Every piece
/// of stochastic behavior in the simulator (self-test failures, process step
/// failures, sensor jitter) is driven through this interface instead of
/// calling System.Random directly, so tests can substitute a deterministic
/// source and assert exact outcomes instead of tolerating flakiness.
/// </summary>
public interface IRandomSource
{
    /// <summary>Returns the next pseudo-random double in the range [0, 1).</summary>
    double NextDouble();
}
