namespace EquipmentSimulator.Core;

/// <summary>
/// Defines which state transitions are physically/operationally valid for the
/// wafer handling robot. This is the single source of truth for transition
/// legality; <see cref="WaferHandlingRobot"/> consults it every time it changes
/// state so an invalid transition can never be silently allowed.
/// </summary>
public static class StateTransitionTable
{
    private static readonly IReadOnlyDictionary<EquipmentState, IReadOnlySet<EquipmentState>> Transitions =
        new Dictionary<EquipmentState, IReadOnlySet<EquipmentState>>
        {
            [EquipmentState.Idle] = new HashSet<EquipmentState>
            {
                EquipmentState.Initializing,
                EquipmentState.Maintenance,
                EquipmentState.Error
            },
            [EquipmentState.Initializing] = new HashSet<EquipmentState>
            {
                EquipmentState.Ready,
                EquipmentState.Error
            },
            [EquipmentState.Ready] = new HashSet<EquipmentState>
            {
                EquipmentState.Running,
                EquipmentState.Error,
                EquipmentState.Maintenance
            },
            [EquipmentState.Running] = new HashSet<EquipmentState>
            {
                EquipmentState.Paused,
                EquipmentState.Ready,
                EquipmentState.Error
            },
            [EquipmentState.Paused] = new HashSet<EquipmentState>
            {
                EquipmentState.Running,
                EquipmentState.Ready,
                EquipmentState.Error
            },
            [EquipmentState.Error] = new HashSet<EquipmentState>
            {
                EquipmentState.Maintenance
            },
            [EquipmentState.Maintenance] = new HashSet<EquipmentState>
            {
                EquipmentState.Idle
            }
        };

    /// <summary>Returns true if moving from <paramref name="from"/> to <paramref name="to"/> is a legal transition.</summary>
    public static bool IsValid(EquipmentState from, EquipmentState to) =>
        Transitions.TryGetValue(from, out var allowed) && allowed.Contains(to);

    /// <summary>The set of states reachable in one step from <paramref name="from"/>.</summary>
    public static IReadOnlySet<EquipmentState> AllowedNextStates(EquipmentState from) =>
        Transitions.TryGetValue(from, out var allowed) ? allowed : new HashSet<EquipmentState>();
}
