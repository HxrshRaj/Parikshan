using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.UnitTests.Support;
using Xunit;

namespace EquipmentSimulator.UnitTests.RobotTests;

public class MaintenanceTests
{
    [Theory]
    [InlineData(EquipmentState.Idle)]
    [InlineData(EquipmentState.Error)]
    public void BeginMaintenance_FromIdleOrError_TransitionsToMaintenance(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        robot.BeginMaintenance();

        Assert.Equal(EquipmentState.Maintenance, robot.State);
    }

    [Theory]
    [InlineData(EquipmentState.Initializing)]
    [InlineData(EquipmentState.Ready)]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Paused)]
    [InlineData(EquipmentState.Maintenance)]
    public void BeginMaintenance_FromOtherStates_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(robot.BeginMaintenance);
    }

    [Fact]
    public void CompleteMaintenance_FromMaintenance_TransitionsToIdle()
    {
        var robot = RobotTestHelpers.CreateMaintenanceRobot();

        robot.CompleteMaintenance();

        Assert.Equal(EquipmentState.Idle, robot.State);
    }

    [Fact]
    public void CompleteMaintenance_ClearsAnyLoadedWafer_AsASafetyCloseOut()
    {
        var robot = RobotTestHelpers.CreateReadyRobotWithWafer("W-LEFTOVER");
        robot.EmergencyStop(); // Ready -> Error, wafer stays present
        robot.BeginMaintenance();
        Assert.True(robot.WaferPresent);

        robot.CompleteMaintenance();

        Assert.False(robot.WaferPresent);
        Assert.Null(robot.CurrentWaferId);
    }

    [Theory]
    [InlineData(EquipmentState.Idle)]
    [InlineData(EquipmentState.Ready)]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Error)]
    public void CompleteMaintenance_WhenNotInMaintenance_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(robot.CompleteMaintenance);
    }

    [Fact]
    public void FullMaintenanceCycle_ReturnsEquipmentToOperableReadyState()
    {
        var robot = RobotStateBuilder.Build(EquipmentState.Error);

        robot.BeginMaintenance();
        robot.CompleteMaintenance();
        robot.Initialize();

        Assert.Equal(EquipmentState.Ready, robot.State);
    }
}
