using EquipmentSimulator.Core.Diagnostics;
using Xunit;

namespace EquipmentSimulator.UnitTests.Diagnostics;

public class SensorProfileTests
{
    [Fact]
    public void Constructor_WithValidValues_Succeeds()
    {
        var profile = new SensorProfile("Temp", nominal: 50, jitter: 5, minValid: 40, maxValid: 60);

        Assert.Equal("Temp", profile.Name);
        Assert.Equal(50, profile.Nominal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithBlankName_ThrowsArgumentException(string name)
    {
        Assert.Throws<ArgumentException>(() => new SensorProfile(name, 50, 5, 40, 60));
    }

    [Fact]
    public void Constructor_WithNegativeJitter_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SensorProfile("Temp", 50, jitter: -1, minValid: 40, maxValid: 60));
    }

    [Fact]
    public void Constructor_WithMaxValidLessThanMinValid_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SensorProfile("Temp", 50, 5, minValid: 60, maxValid: 40));
    }
}

public class SensorReadingTests
{
    [Theory]
    [InlineData(50, 40, 60, true)]
    [InlineData(40, 40, 60, true)]
    [InlineData(60, 40, 60, true)]
    [InlineData(39.99, 40, 60, false)]
    [InlineData(60.01, 40, 60, false)]
    public void IsWithinRange_ReflectsInclusiveBounds(double value, double min, double max, bool expected)
    {
        var reading = new SensorReading("Temp", value, min, max);

        Assert.Equal(expected, reading.IsWithinRange);
    }
}
