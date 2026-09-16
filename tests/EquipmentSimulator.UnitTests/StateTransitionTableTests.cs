using EquipmentSimulator.Core;
using Xunit;

namespace EquipmentSimulator.UnitTests;

public class StateTransitionTableTests
{
    public static IEnumerable<object[]> ValidTransitions => new List<object[]>
    {
        new object[] { EquipmentState.Idle, EquipmentState.Initializing },
        new object[] { EquipmentState.Idle, EquipmentState.Maintenance },
        new object[] { EquipmentState.Idle, EquipmentState.Error },
        new object[] { EquipmentState.Initializing, EquipmentState.Ready },
        new object[] { EquipmentState.Initializing, EquipmentState.Error },
        new object[] { EquipmentState.Ready, EquipmentState.Running },
        new object[] { EquipmentState.Ready, EquipmentState.Error },
        new object[] { EquipmentState.Ready, EquipmentState.Maintenance },
        new object[] { EquipmentState.Running, EquipmentState.Paused },
        new object[] { EquipmentState.Running, EquipmentState.Ready },
        new object[] { EquipmentState.Running, EquipmentState.Error },
        new object[] { EquipmentState.Paused, EquipmentState.Running },
        new object[] { EquipmentState.Paused, EquipmentState.Ready },
        new object[] { EquipmentState.Paused, EquipmentState.Error },
        new object[] { EquipmentState.Error, EquipmentState.Maintenance },
        new object[] { EquipmentState.Maintenance, EquipmentState.Idle },
    };

    [Theory]
    [MemberData(nameof(ValidTransitions))]
    public void IsValid_ReturnsTrue_ForDefinedTransitions(EquipmentState from, EquipmentState to)
    {
        Assert.True(StateTransitionTable.IsValid(from, to));
    }

    public static IEnumerable<object[]> InvalidTransitions()
    {
        var allStates = Enum.GetValues<EquipmentState>();
        var validPairs = ValidTransitions.Select(row => ((EquipmentState)row[0], (EquipmentState)row[1])).ToHashSet();

        foreach (var from in allStates)
        {
            foreach (var to in allStates)
            {
                if (!validPairs.Contains((from, to)))
                {
                    yield return new object[] { from, to };
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(InvalidTransitions))]
    public void IsValid_ReturnsFalse_ForUndefinedTransitions(EquipmentState from, EquipmentState to)
    {
        Assert.False(StateTransitionTable.IsValid(from, to));
    }

    [Fact]
    public void IsValid_SelfTransitions_AreAllRejected()
    {
        foreach (var state in Enum.GetValues<EquipmentState>())
        {
            Assert.False(StateTransitionTable.IsValid(state, state));
        }
    }

    [Theory]
    [InlineData(EquipmentState.Error)]
    [InlineData(EquipmentState.Maintenance)]
    public void AllowedNextStates_TerminalWorkflowStates_HaveExactlyOneExit(EquipmentState state)
    {
        Assert.Single(StateTransitionTable.AllowedNextStates(state));
    }

    [Fact]
    public void AllowedNextStates_UnknownState_OutsideEnumRange_ReturnsEmptySet()
    {
        var bogusState = (EquipmentState)999;
        Assert.Empty(StateTransitionTable.AllowedNextStates(bogusState));
    }
}
