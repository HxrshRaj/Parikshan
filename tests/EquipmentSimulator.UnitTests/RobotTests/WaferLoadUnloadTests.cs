using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.UnitTests.Support;
using Xunit;

namespace EquipmentSimulator.UnitTests.RobotTests;

public class WaferLoadUnloadTests
{
    [Fact]
    public void LoadWafer_WhenReadyAndEmpty_SetsWaferPresentAndId()
    {
        var robot = RobotTestHelpers.CreateReadyRobot();

        robot.LoadWafer("LOT7-W03");

        Assert.True(robot.WaferPresent);
        Assert.Equal("LOT7-W03", robot.CurrentWaferId);
        Assert.Equal(EquipmentState.Ready, robot.State); // loading does not transition state
    }

    [Theory]
    [InlineData(EquipmentState.Idle)]
    [InlineData(EquipmentState.Initializing)]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Paused)]
    [InlineData(EquipmentState.Error)]
    [InlineData(EquipmentState.Maintenance)]
    public void LoadWafer_WhenNotReady_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(() => robot.LoadWafer("ANY"));
    }

    [Fact]
    public void LoadWafer_WhenAlreadyLoaded_ThrowsPreconditionException_AndKeepsOriginalWafer()
    {
        var robot = RobotTestHelpers.CreateReadyRobotWithWafer("FIRST");

        var ex = Assert.Throws<EquipmentPreconditionException>(() => robot.LoadWafer("SECOND"));

        Assert.Contains("already loaded", ex.Message);
        Assert.Equal("FIRST", robot.CurrentWaferId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void LoadWafer_WithBlankId_ThrowsArgumentException(string waferId)
    {
        var robot = RobotTestHelpers.CreateReadyRobot();

        Assert.Throws<ArgumentException>(() => robot.LoadWafer(waferId));
    }

    [Fact]
    public void LoadWafer_WithNullId_ThrowsArgumentException()
    {
        var robot = RobotTestHelpers.CreateReadyRobot();

        Assert.Throws<ArgumentException>(() => robot.LoadWafer(null!));
    }

    [Fact]
    public void UnloadWafer_WhenLoaded_ClearsWaferState()
    {
        var robot = RobotTestHelpers.CreateReadyRobotWithWafer("LOT9-W01");

        robot.UnloadWafer();

        Assert.False(robot.WaferPresent);
        Assert.Null(robot.CurrentWaferId);
    }

    [Fact]
    public void UnloadWafer_WhenNoneLoaded_ThrowsPreconditionException()
    {
        var robot = RobotTestHelpers.CreateReadyRobot();

        Assert.Throws<EquipmentPreconditionException>(robot.UnloadWafer);
    }

    [Theory]
    [InlineData(EquipmentState.Idle)]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Error)]
    public void UnloadWafer_WhenNotReady_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(robot.UnloadWafer);
    }

    [Fact]
    public void LoadThenUnloadThenReload_WithDifferentWafer_Succeeds()
    {
        var robot = RobotTestHelpers.CreateReadyRobot();

        robot.LoadWafer("A");
        robot.UnloadWafer();
        robot.LoadWafer("B");

        Assert.True(robot.WaferPresent);
        Assert.Equal("B", robot.CurrentWaferId);
    }
}
