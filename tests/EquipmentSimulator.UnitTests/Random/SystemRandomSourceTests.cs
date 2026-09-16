using EquipmentSimulator.Core.Random;
using Xunit;

namespace EquipmentSimulator.UnitTests.Random;

public class SystemRandomSourceTests
{
    [Fact]
    public void NextDouble_ParameterlessConstructor_ReturnsValueInUnitRange()
    {
        var source = new SystemRandomSource();

        var value = source.NextDouble();

        Assert.InRange(value, 0.0, 1.0);
    }

    [Fact]
    public void NextDouble_WithSeed_IsReproducibleAcrossInstances()
    {
        var first = new SystemRandomSource(seed: 42);
        var second = new SystemRandomSource(seed: 42);

        Assert.Equal(first.NextDouble(), second.NextDouble());
        Assert.Equal(first.NextDouble(), second.NextDouble());
    }
}
