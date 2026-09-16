using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.Core.Process;
using EquipmentSimulator.UnitTests.Support;
using Xunit;

namespace EquipmentSimulator.UnitTests.RobotTests;

public class EmergencyStopTests
{
    [Theory]
    [InlineData(EquipmentState.Initializing)]
    [InlineData(EquipmentState.Ready)]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Paused)]
    public void EmergencyStop_FromAnyActiveState_TransitionsToError(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        robot.EmergencyStop();

        Assert.Equal(EquipmentState.Error, robot.State);
    }

    [Theory]
    [InlineData(EquipmentState.Idle)]
    [InlineData(EquipmentState.Error)]
    [InlineData(EquipmentState.Maintenance)]
    public void EmergencyStop_FromInactiveState_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(robot.EmergencyStop);
    }

    [Fact]
    public void EmergencyStop_DuringRunningProcess_AbandonsRecipe_SoStopProcessNoLongerApplies()
    {
        var robot = RobotTestHelpers.CreateRunningRobot(new ProcessRecipe("R", stepCount: 5));

        robot.EmergencyStop();

        Assert.Equal(EquipmentState.Error, robot.State);
        // The active recipe was cleared; recovering via maintenance and re-initializing
        // must not let a stale ExecuteNextStep() resume the abandoned run.
        robot.BeginMaintenance();
        robot.CompleteMaintenance();
        robot.Initialize();
        Assert.Throws<EquipmentPreconditionException>(robot.ExecuteNextStep);
    }

    [Fact]
    public void EmergencyStop_IsLoggedAsATransition_NotSilent()
    {
        var robot = RobotStateBuilder.Build(EquipmentState.Running);

        robot.EmergencyStop();

        var lastEntry = robot.GetLog()[^1];
        Assert.Equal(EquipmentState.Error, lastEntry.ToState);
        Assert.Contains("Emergency stop", lastEntry.Description);
    }
}
