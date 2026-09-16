namespace EquipmentSimulator.Core.Exceptions;

/// <summary>
/// Thrown when code attempts to move the equipment state machine between two
/// states that are not connected by a legal transition in
/// <see cref="StateTransitionTable"/>. This should only ever surface as a
/// defect in the robot's own operation logic (each public operation is
/// expected to guard its target transition with a precondition check first);
/// tests exercise it directly to prove the safety net actually works.
/// </summary>
public sealed class InvalidStateTransitionException : Exception
{
    public EquipmentState FromState { get; }
    public EquipmentState ToState { get; }

    public InvalidStateTransitionException(EquipmentState fromState, EquipmentState toState)
        : base($"Cannot transition from '{fromState}' to '{toState}': no such transition is defined.")
    {
        FromState = fromState;
        ToState = toState;
    }
}
