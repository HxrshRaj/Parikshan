# Bugs found during testing

This project's tests are not a formality layered on top of already-correct
code. Bugs 1 to 3 below were caught by tests written *before* the fix
existed, in the normal course of building out the unit and integration
suites — not injected afterward for the sake of this document. Each entry
gives the symptom, the root cause, the fix, and the regression test that now
guards it.

---

## Bug 1 — `EmergencyStop()` could never actually interrupt initialization

**Found while writing:** `EmergencyStopTests` (unit), specifically trying to
test that an e-stop during `Initializing` correctly lands the equipment in
`Error`.

**Symptom:** `EquipmentState.Initializing` is a real, documented state, and
`EmergencyStop()` explicitly lists it as a valid source state. But the
original `Initialize()` ran the whole `Idle → Initializing → (Ready | Error)`
sequence synchronously, inside a single lock, in a single method call:

```csharp
public void Initialize()
{
    lock (_sync)
    {
        EnsureState(nameof(Initialize), EquipmentState.Idle);
        TransitionTo(EquipmentState.Initializing, "Initialize requested");
        // ... self-test runs immediately, no other call can interleave ...
        TransitionTo(EquipmentState.Ready, "Power-on self-test passed");
    }
}
```

No other thread or caller could ever observe the equipment sitting in
`Initializing`, because the lock was held for the entire sequence and the
method returned only after the self-test had already resolved to `Ready` or
`Error`. `EmergencyStop()`'s `Initializing` branch was therefore dead code —
reachable by nothing except a unit test calling it directly against a
hand-rolled invalid object graph, which isn't possible through the public
API at all.

**Why this matters for real equipment:** an emergency stop that can't
actually interrupt initialization is not a real e-stop. A wafer handler
mid-self-test (extending an arm, spinning up a vacuum pump) needs to be
haltable *during* that sequence, not only before or after it.

**Fix:** split `Initialize()` into `BeginInitialize()` (`Idle → Initializing`)
and `CompleteInitialize()` (`Initializing → Ready | Error`, runs the
self-test). `Initialize()` is kept as a convenience wrapper that calls both
in sequence for callers that don't need the interruption point. The API
gained two new endpoints, `/initialize/begin` and `/initialize/complete`, so
an operator/automation client can now genuinely park the equipment in
`Initializing` and issue `/emergency-stop` against it.

**Regression test:** [`InitializeTests.BeginInitialize_ThenEmergencyStop_ReachesErrorWithoutRunningSelfTest`](../tests/EquipmentSimulator.UnitTests/RobotTests/InitializeTests.cs)

---

## Bug 2 — `EquipmentOptions.Default.SensorProfiles` was `null`

**Found while writing:** `DiagnosticsTests` (unit) — `RunDiagnostics_FromIdle_AllReadingsCentered_PassesAndStaysIdle` and two siblings failed with `NullReferenceException` inside `WaferHandlingRobot.RunDiagnostics()`, not inside the test.

**Symptom:**

```
System.NullReferenceException : Object reference not set to an instance of an object.
   at EquipmentSimulator.Core.WaferHandlingRobot.RunDiagnostics()
```

**Root cause:** a classic C# static-initialization-order bug. The original
`EquipmentOptions` declared its members in this order:

```csharp
public IReadOnlyList<SensorProfile> SensorProfiles { get; init; } = DefaultSensorProfiles;
public static EquipmentOptions Default { get; } = new();                 // <- runs BEFORE the field below
private static readonly IReadOnlyList<SensorProfile> DefaultSensorProfiles = new[] { ... };
```

Static field initializers run in the order they are *declared in the file*,
top to bottom, the first time the type is touched. `Default`'s initializer —
`new EquipmentOptions()` — runs the instance property initializer
`SensorProfiles = DefaultSensorProfiles`, but at that point in the static
constructor's execution, `DefaultSensorProfiles` (declared further down the
file) has not been assigned yet and is still its default value: `null`. The
result: `EquipmentOptions.Default.SensorProfiles` was silently `null` for
the lifetime of the process. Nothing failed at startup — the field simply
held `null` — until the first call to `RunDiagnostics()` tried to `foreach`
over it.

**Why this is dangerous:** this is exactly the kind of bug that survives
casual manual testing (`dotnet run` + a couple of curl calls against
`/initialize` and `/status` never touches `/diagnostics`) and only surfaces
under systematic, data-driven testing that actually exercises every
operation.

**Fix:** reordered the fields so `DefaultSensorProfiles` is declared, and
therefore initialized, before `Default` references it. Added a comment at
the field explaining why the order is load-bearing, so a future edit doesn't
reintroduce the bug.

**Regression test:** [`DiagnosticsTests.RunDiagnostics_ReadingNamesMatchConfiguredSensorProfiles`](../tests/EquipmentSimulator.UnitTests/RobotTests/DiagnosticsTests.cs) and the other `DiagnosticsTests` cases that construct a robot with `EquipmentOptions.Default` (implicitly, via the no-args constructor) now fail immediately if this regresses.

---

## Bug 3 — `RunDiagnostics()` silently reported "passed" when no sensors were configured

**Found while writing:** a deliberately adversarial test added during fault-injection testing (Part 2.5), asking "what happens if `EquipmentOptions.SensorProfiles` is empty?"

**Symptom:** none visible at first glance — that's the problem. `RunDiagnostics()` computed pass/fail with:

```csharp
var passed = readings.All(r => r.IsWithinRange);
```

LINQ's `All()` over an empty sequence returns `true` by definition (vacuous
truth). With zero sensor profiles configured, `readings` is an empty list,
so `passed` was always `true` — the equipment would report a clean,
passing self-test having checked precisely nothing.

**Why this matters:** an empty sensor list is a configuration mistake (a
typo'd options object, a botched dependency-injection override, a stripped-down
test double copied without its profiles). A real equipment self-test that
silently "passes" while checking zero sensors is worse than one that fails
loudly — it actively misleads whoever is relying on the result (an operator,
an automated test, a release gate) into believing the hardware was verified
when it wasn't.

**Fix:** `WaferHandlingRobot`'s constructor now validates
`options.SensorProfiles.Count > 0` and throws `ArgumentException` immediately
if not, so a misconfigured robot fails fast and loudly at construction
instead of silently lying about diagnostics results later.

**Regression test:** [`DiagnosticsTests.RunDiagnostics_WithNoConfiguredSensors_DoesNotSilentlyReportPass`](../tests/EquipmentSimulator.UnitTests/RobotTests/DiagnosticsTests.cs)

---

## Bug 4 — OPC UA tags were stale right after a Modbus or SECS command <a id="bug-4"></a>

**Found by:** `tools/python-clients/interop_check.py`, the cross-stack check
that drives a running simulator with pymodbus and asyncua (not the .NET
clients the test suite uses).

**Symptom:** the check sent INITIALIZE, LOAD, RUN over Modbus (all
acknowledged, Modbus state register = Ready), then opened an OPC UA session
and read `Robot.State`. It got `Idle`. Polling on a timeline showed the value
caught up within at most 500 ms.

**Root cause:** the OPC UA node manager copied the gateway's state into its
variables only on a 500 ms timer and after *its own* method calls. A command
arriving through Modbus or SECS changed the robot but not the OPC UA
variables until the next tick, so a read inside that window returned the
previous state. The .NET integration test never caught it because it only
changed state through OPC UA methods, which refreshed immediately.

**Fix:** `EquipmentCommandGateway` raises `CommandExecuted` after every
command, whatever protocol it came from, and the node manager refreshes on it.
The timer remains for changes made outside the gateway (REST) and for sensor
drift.

**Regression test:** `OpcUaIntegrationTests.Command_from_another_protocol_is_visible_on_the_very_next_read`
sets the refresh timer to **one hour**, executes a command through the
gateway, and asserts the very next OPC UA read sees it. Only the
command-driven refresh can make it pass.

---

## Known issue (mitigated, not root-caused) — OPC UA shutdown hang under coverage

One full-suite run with coverage collection hung. A `--blame-hang-timeout`
dump showed the host's shutdown thread blocked in
`Opc.Ua.Server.MasterNodeManager.Dispose` (inside the OPC Foundation stack)
during `ProtocolHostedService.StopAsync`, with no other thread holding the
semaphore it waited on. It did not reproduce in 15 targeted repeat runs.
Mitigation: protocol shutdown is now idempotent (each server is swapped out
atomically and stopped once, in case the host's StopAsync and DisposeAsync
overlap), and the OPC UA stop runs on the thread pool with a 10 s bound, so it
cannot hang the host. CI runs the tests with `--blame-hang-timeout` so a
recurrence produces a dump instead of a stuck job.

---

## Bugs considered and ruled out

Not every adversarial test turns up a bug — worth recording what was
checked and found correct, since "we tested X and it was fine" is also a
real testing result:

- **Concurrent HTTP requests against the singleton robot.** Fired 20
  simultaneous `POST /wafer/load` and 20 simultaneous `POST /process/step`
  requests at the in-process API (`ConcurrencyIntegrationTests`). The
  internal `lock (_sync)` correctly serialized every command: exactly one
  `LoadWafer` succeeded and the other 19 got a clean `409 Conflict`; all 20
  process steps were numbered 1–20 with no duplicates or gaps. No race
  condition found.
- **`InvalidStateTransitionException`'s throw site in `TransitionTo()`.**
  Confirmed (and left) unreachable through the public API — every operation
  guards its own target transition with `EnsureState()` first, so the
  transition-table check in `TransitionTo()` is a verified-but-dead safety
  net, not a live bug. See `docs/test-procedures.md` for why this is an
  intentional, documented coverage gap rather than a fix target.
