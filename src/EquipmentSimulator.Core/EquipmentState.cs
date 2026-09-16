namespace EquipmentSimulator.Core;

/// <summary>
/// Operational states for the wafer handling robot, modeled after the states
/// exposed by real semiconductor equipment controllers (SEMI E30/GEM style
/// equipment state models, simplified for this simulator).
/// </summary>
public enum EquipmentState
{
    /// <summary>Powered but not initialized. No wafer handling is possible.</summary>
    Idle,

    /// <summary>Running power-on self-test. Transient state entered by Initialize().</summary>
    Initializing,

    /// <summary>Self-test passed. Equipment can load wafers and start processes.</summary>
    Ready,

    /// <summary>Actively executing a process recipe.</summary>
    Running,

    /// <summary>A running process was paused by the operator.</summary>
    Paused,

    /// <summary>A fault was detected (failed self-test, failed process step, or failed diagnostics).</summary>
    Error,

    /// <summary>Equipment is offline for scheduled or corrective maintenance.</summary>
    Maintenance
}
