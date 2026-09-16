using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.Core.Process;
using EquipmentSimulator.Core.Random;
using EquipmentSimulator.UnitTests.Support;
using Xunit;

namespace EquipmentSimulator.UnitTests.RobotTests;

public class ProcessExecutionTests
{
    [Fact]
    public void StartProcess_WhenReadyWithWafer_TransitionsToRunning()
    {
        var robot = RobotTestHelpers.CreateReadyRobotWithWafer();

        robot.StartProcess(new ProcessRecipe("CLEAN-01", stepCount: 3));

        Assert.Equal(EquipmentState.Running, robot.State);
    }

    [Fact]
    public void StartProcess_WithoutWafer_ThrowsPreconditionException()
    {
        var robot = RobotTestHelpers.CreateReadyRobot();

        var ex = Assert.Throws<EquipmentPreconditionException>(
            () => robot.StartProcess(new ProcessRecipe("CLEAN-01", stepCount: 3)));

        Assert.Contains("no wafer", ex.Message);
    }

    [Theory]
    [InlineData(EquipmentState.Idle)]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Paused)]
    [InlineData(EquipmentState.Error)]
    [InlineData(EquipmentState.Maintenance)]
    public void StartProcess_WhenNotReady_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(
            () => robot.StartProcess(new ProcessRecipe("CLEAN-01", stepCount: 3)));
    }

    [Fact]
    public void StartProcess_WithNullRecipe_ThrowsArgumentNullException()
    {
        var robot = RobotTestHelpers.CreateReadyRobotWithWafer();

        Assert.Throws<ArgumentNullException>(() => robot.StartProcess(null!));
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void ProcessRecipe_WithFailureRateOutsideUnitRange_ThrowsArgumentOutOfRangeException(double invalidRate)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProcessRecipe("R", stepCount: 1, stepFailureRate: invalidRate));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void ProcessRecipe_WithNonPositiveStepCount_ThrowsArgumentOutOfRangeException(int invalidStepCount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProcessRecipe("R", stepCount: invalidStepCount));
    }

    [Fact]
    public void ProcessRecipe_WithBlankRecipeId_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new ProcessRecipe("  ", stepCount: 1));
    }

    [Fact]
    public void ExecuteNextStep_WhenNotRunning_ThrowsPreconditionException()
    {
        var robot = RobotTestHelpers.CreateReadyRobot();

        Assert.Throws<EquipmentPreconditionException>(robot.ExecuteNextStep);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(10)]
    public void ExecuteNextStep_AllStepsSucceed_CompletesRunAndReturnsToReady(int stepCount)
    {
        var robot = RobotTestHelpers.CreateRunningRobot(new ProcessRecipe("ALL-PASS", stepCount));

        for (var i = 0; i < stepCount; i++)
        {
            var result = robot.ExecuteNextStep();
            Assert.True(result.Success);
            Assert.Equal(i + 1, result.StepNumber);
        }

        Assert.Equal(EquipmentState.Ready, robot.State);
    }

    [Theory]
    [InlineData(3, 1)] // fails on first of three
    [InlineData(3, 2)] // fails on middle step
    [InlineData(3, 3)] // fails on last step
    public void ExecuteNextStep_StepFailsAtGivenPosition_TransitionsToError_AndAbandonsRun(int stepCount, int failAtStep)
    {
        // Script: a leading 0.99 satisfies CreateRunningRobot's own Initialize() self-test
        // draw, then 0.99 (pass) repeats until the failing step, which draws 0.0 (fail).
        var script = new[] { 0.99 }
            .Concat(Enumerable.Range(1, stepCount).Select(step => step == failAtStep ? 0.0 : 0.99))
            .ToArray();
        var robot = RobotTestHelpers.CreateRunningRobot(
            new ProcessRecipe("FAIL-INJECTED", stepCount, stepFailureRate: 0.5),
            new ScriptedRandomSource(script));

        for (var i = 1; i <= failAtStep; i++)
        {
            var result = robot.ExecuteNextStep();
            var expectedSuccess = i != failAtStep;
            Assert.Equal(expectedSuccess, result.Success);
        }

        Assert.Equal(EquipmentState.Error, robot.State);
    }

    [Fact]
    public void ExecuteNextStep_AfterFailure_CannotBeCalledAgain_WithoutRecoveringFirst()
    {
        // Leading 0.99 satisfies the Initialize() self-test draw; the second draw (0.0)
        // is consumed by ExecuteNextStep and always fails against stepFailureRate 1.0.
        var robot = RobotTestHelpers.CreateRunningRobot(
            new ProcessRecipe("FAIL-FAST", stepCount: 3, stepFailureRate: 1.0),
            new ScriptedRandomSource(0.99, 0.0));

        robot.ExecuteNextStep(); // fails, -> Error
        Assert.Equal(EquipmentState.Error, robot.State);

        Assert.Throws<EquipmentPreconditionException>(robot.ExecuteNextStep);
    }

    [Fact]
    public void RunProcessToCompletion_AllStepsSucceed_ReturnsCompletedOutcome()
    {
        var robot = RobotTestHelpers.CreateReadyRobotWithWafer();

        var outcome = robot.RunProcessToCompletion(new ProcessRecipe("FULL-RUN", stepCount: 4));

        Assert.True(outcome.Completed);
        Assert.Equal(4, outcome.StepsCompleted);
        Assert.Null(outcome.FailureReason);
        Assert.Equal(EquipmentState.Ready, robot.State);
    }

    [Fact]
    public void RunProcessToCompletion_FailsPartway_ReturnsAccurateStepsCompletedCount()
    {
        // Leading 0.99 satisfies CreateReadyRobotWithWafer's own Initialize() self-test draw.
        // Of the remaining five (one per recipe step): steps 1-2 pass (0.99 >= rate 0.5),
        // step 3 fails (0.0 < rate); steps 4-5 are scripted but never drawn.
        var robot = RobotTestHelpers.CreateReadyRobotWithWafer(
            randomSource: new ScriptedRandomSource(0.99, 0.99, 0.99, 0.0, 0.99, 0.99));

        var outcome = robot.RunProcessToCompletion(new ProcessRecipe("PARTIAL-RUN", stepCount: 5, stepFailureRate: 0.5));

        Assert.False(outcome.Completed);
        Assert.Equal(2, outcome.StepsCompleted);
        Assert.Equal(EquipmentState.Error, robot.State);
    }

    [Fact]
    public void Pause_WhenRunning_TransitionsToPaused()
    {
        var robot = RobotTestHelpers.CreateRunningRobot(new ProcessRecipe("R", stepCount: 5));

        robot.Pause();

        Assert.Equal(EquipmentState.Paused, robot.State);
    }

    [Theory]
    [InlineData(EquipmentState.Idle)]
    [InlineData(EquipmentState.Ready)]
    [InlineData(EquipmentState.Paused)]
    [InlineData(EquipmentState.Error)]
    public void Pause_WhenNotRunning_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(robot.Pause);
    }

    [Fact]
    public void Resume_WhenPaused_TransitionsBackToRunning_AndStepsCanContinue()
    {
        var robot = RobotTestHelpers.CreateRunningRobot(new ProcessRecipe("R", stepCount: 5));
        robot.ExecuteNextStep();
        robot.Pause();

        robot.Resume();

        Assert.Equal(EquipmentState.Running, robot.State);
        var result = robot.ExecuteNextStep();
        Assert.Equal(2, result.StepNumber);
    }

    [Theory]
    [InlineData(EquipmentState.Idle)]
    [InlineData(EquipmentState.Ready)]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Error)]
    public void Resume_WhenNotPaused_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(robot.Resume);
    }

    [Theory]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Paused)]
    public void StopProcess_WhenRunningOrPaused_ReturnsToReady(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        robot.StopProcess();

        Assert.Equal(EquipmentState.Ready, robot.State);
    }

    [Fact]
    public void StopProcess_LeavesWaferLoaded_ForOperatorInspection()
    {
        var robot = RobotTestHelpers.CreateRunningRobot(new ProcessRecipe("R", stepCount: 5), waferId: "W-STOPPED");

        robot.StopProcess();

        Assert.True(robot.WaferPresent);
        Assert.Equal("W-STOPPED", robot.CurrentWaferId);
    }

    [Fact]
    public void StopProcess_ThenStartProcessAgain_ResetsStepCounterFromOne()
    {
        var robot = RobotTestHelpers.CreateRunningRobot(new ProcessRecipe("FIRST", stepCount: 5));
        robot.ExecuteNextStep();
        robot.ExecuteNextStep();
        robot.StopProcess();

        robot.StartProcess(new ProcessRecipe("SECOND", stepCount: 3));
        var result = robot.ExecuteNextStep();

        Assert.Equal(1, result.StepNumber);
    }

    [Theory]
    [InlineData(EquipmentState.Idle)]
    [InlineData(EquipmentState.Ready)]
    [InlineData(EquipmentState.Error)]
    public void StopProcess_WhenNotRunningOrPaused_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(robot.StopProcess);
    }
}
