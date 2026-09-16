using EquipmentSimulator.Core.Random;
using Xunit;

namespace EquipmentSimulator.UnitTests.Random;

public class ScriptedRandomSourceTests
{
    [Fact]
    public void NextDouble_ReplaysValuesInOrder()
    {
        var source = new ScriptedRandomSource(0.1, 0.2, 0.3);

        Assert.Equal(0.1, source.NextDouble());
        Assert.Equal(0.2, source.NextDouble());
        Assert.Equal(0.3, source.NextDouble());
    }

    [Fact]
    public void NextDouble_PastEndOfScript_Throws()
    {
        var source = new ScriptedRandomSource(0.5);
        source.NextDouble();

        Assert.Throws<InvalidOperationException>(() => source.NextDouble());
    }

    [Fact]
    public void CallCount_TracksNumberOfDrawsConsumed()
    {
        var source = new ScriptedRandomSource(0.1, 0.2, 0.3);

        source.NextDouble();
        source.NextDouble();

        Assert.Equal(2, source.CallCount);
    }

    [Fact]
    public void Constructor_WithEmptyScript_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new ScriptedRandomSource());
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public void Constructor_WithValueOutsideZeroToOneExclusive_ThrowsArgumentOutOfRangeException(double invalidValue)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptedRandomSource(invalidValue));
    }
}
