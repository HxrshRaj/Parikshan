namespace EquipmentSimulator.Core.Random;

/// <summary>
/// Deterministic <see cref="IRandomSource"/> that replays a fixed, caller-supplied
/// sequence of values. Intended for tests that need to force a specific
/// simulated failure to happen on an exact step (e.g. "fail step 3 of 5")
/// without depending on statistical chance. Throws once the script is
/// exhausted rather than wrapping around, so a test can also assert exactly
/// how many random draws an operation consumes.
/// </summary>
public sealed class ScriptedRandomSource : IRandomSource
{
    private readonly double[] _script;
    private int _index;

    public ScriptedRandomSource(params double[] script)
    {
        if (script is null || script.Length == 0)
        {
            throw new ArgumentException("Script must contain at least one value.", nameof(script));
        }

        foreach (var value in script)
        {
            if (value < 0.0 || value >= 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(script), value, "Scripted values must be in [0, 1).");
            }
        }

        _script = script;
    }

    /// <summary>Number of values consumed so far.</summary>
    public int CallCount => _index;

    public double NextDouble()
    {
        if (_index >= _script.Length)
        {
            throw new InvalidOperationException(
                $"ScriptedRandomSource exhausted after {_script.Length} value(s); the operation under test drew more random values than the test scripted.");
        }

        return _script[_index++];
    }
}
