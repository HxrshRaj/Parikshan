# Architecture

## What's being simulated

**A single-wafer front-end handling robot** — the kind of equipment that
moves a silicon wafer between a cassette/load port and a process chamber in
a semiconductor fab tool. It was chosen over, say, a full process chamber
controller because a handler has a small, sharply-defined set of physical
operations (load, unload, move-and-process, diagnose) with clear
preconditions, which makes for a state machine that's realistic without
becoming a simulation of chemistry.

The equipment is modeled as a **single physical device** — one
`WaferHandlingRobot` instance represents the one robot the software
controls, matching how a real equipment controller process owns exactly one
connection to exactly one piece of hardware. In the API, this is a DI
singleton; every HTTP request operates on the same instance.

## State machine

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Initializing: BeginInitialize()
    Idle --> Maintenance: BeginMaintenance()
    Idle --> Error: RunDiagnostics() fault
    Initializing --> Ready: CompleteInitialize() self-test passed
    Initializing --> Error: CompleteInitialize() self-test failed
    Ready --> Running: StartProcess()
    Ready --> Error: RunDiagnostics() fault
    Ready --> Maintenance: BeginMaintenance()
    Running --> Paused: Pause()
    Running --> Ready: ExecuteNextStep() last step ok / StopProcess()
    Running --> Error: ExecuteNextStep() step failed
    Paused --> Running: Resume()
    Paused --> Ready: StopProcess()
    Paused --> Error: EmergencyStop()
    Error --> Maintenance: BeginMaintenance()
    Maintenance --> Idle: CompleteMaintenance()
    Initializing --> Error: EmergencyStop()
    Ready --> Error: EmergencyStop()
    Running --> Error: EmergencyStop()
```

Every transition is validated in exactly one place —
[`StateTransitionTable`](../src/EquipmentSimulator.Core/StateTransitionTable.cs)
— which `WaferHandlingRobot.TransitionTo()` consults on every state change.
This is deliberately redundant with the precondition checks each public
operation performs (`EnsureState(...)`): the precondition checks are what a
caller sees and gets a clear message from, while the transition table is a
safety net that would catch a defect in the robot's own internal logic
(an operation calling `TransitionTo` with a target state its own
`EnsureState` didn't actually license). Tests confirm the table is complete
and that every operation's target transition is always licensed (see
`docs/test-procedures.md` for why `InvalidStateTransitionException`'s throw
site is intentionally uncovered — it's the safety net firing, and firing it
requires bypassing the public API entirely).

### Why `Initializing` is two calls, not one

`Initialize()` is a convenience wrapper around `BeginInitialize()` (Idle →
Initializing) and `CompleteInitialize()` (Initializing → Ready/Error). This
split exists specifically so the equipment can genuinely sit in
`Initializing` between the two calls, which is what lets `EmergencyStop()`
interrupt an in-progress initialization instead of that branch being dead
code. See [bugs-found.md](bugs-found.md) Bug 1 for the full story of why
this changed.

## Operations and their preconditions

| Operation | Requires | Effect |
|---|---|---|
| `BeginInitialize()` / `CompleteInitialize()` / `Initialize()` | `Idle` (begin) / `Initializing` (complete) | Runs power-on self-test; fails a configurable fraction of the time |
| `LoadWafer(id)` | `Ready`, no wafer present | Wafer present = true |
| `UnloadWafer()` | `Ready`, wafer present | Wafer present = false |
| `StartProcess(recipe)` | `Ready`, wafer present | → `Running` |
| `ExecuteNextStep()` | `Running` | Runs one recipe step; each step independently fails at the recipe's configured rate |
| `Pause()` / `Resume()` | `Running` / `Paused` | → `Paused` / `Running` |
| `StopProcess()` | `Running` or `Paused` | Aborts the run → `Ready`, wafer stays loaded |
| `RunDiagnostics()` | `Idle` or `Ready` | Samples every configured sensor; any out-of-range reading → `Error` |
| `BeginMaintenance()` | `Idle` or `Error` | → `Maintenance` |
| `CompleteMaintenance()` | `Maintenance` | Clears any loaded wafer (safety close-out) → `Idle` |
| `EmergencyStop()` | `Initializing`, `Ready`, `Running`, or `Paused` | Immediately → `Error` |

Every rejection — wrong state, or a valid state but a failed precondition
like "no wafer loaded" — throws `EquipmentPreconditionException` and is
logged as a failed operation before the exception propagates. Nothing fails
silently.

## Fault injection

Two independent sources of simulated failure, both driven through
`IRandomSource` so they're fully deterministic in tests
(`ScriptedRandomSource`) while genuinely random in production
(`SystemRandomSource`):

- **Process step failure** — `ProcessRecipe.StepFailureRate` (0.0–1.0),
  checked independently for each `ExecuteNextStep()` call. Models a
  transient fault (e.g. a gas flow controller momentarily out of spec).
- **Sensor out-of-range** — each `SensorProfile` has a nominal value and a
  jitter band; `RunDiagnostics()` samples every configured sensor and fails
  if any reading falls outside `[MinValid, MaxValid]`.

## API design: REST (ASP.NET Core minimal API) over console/WPF

The prompt allows either a REST API or a console/WPF interface; REST was
chosen for three concrete reasons, weighted toward what this project is
actually for:

1. **The test automation framework is the point of this project.** A REST
   API is testable end-to-end with `WebApplicationFactory<Program>` and
   `HttpClient` — real HTTP requests, real JSON serialization, real status
   codes — without mocking anything inside the app. A console or WPF UI
   would force integration tests to either drive a UI (fragile, slow) or
   bypass the "interface" entirely and call the library directly, which
   isn't testing the interface at all.
2. **It matches how real equipment controllers are actually integrated.**
   Semiconductor fab equipment is typically integrated via a defined
   protocol over a network connection (SECS/GEM, OPC-UA) rather than a
   human sitting at a physical console. A REST control surface is the
   closest realistic analog buildable in this scope, and it's the same
   shape of interface a host/MES system would drive in production.
3. **It's directly scriptable from outside .NET** — curl, Postman, a Python
   test script — which mirrors the job posting's emphasis on both C#/.NET
   *and* Python for equipment test tooling.

The trade-off: a REST API doesn't demonstrate WPF/desktop UI skills. Given
the JD's emphasis is on test automation and equipment software, not desktop
application development, that trade was judged worth it.

### Endpoint surface

All endpoints live under `/api/equipment` (see
[`EquipmentEndpoints.cs`](../src/EquipmentSimulator.Api/EquipmentEndpoints.cs)):
`GET /status`, `GET /log`, `POST /initialize[/begin|/complete]`,
`POST /wafer/load`, `POST /wafer/unload`, `POST /process/start`,
`POST /process/step`, `POST /process/run`, `POST /process/pause`,
`POST /process/resume`, `POST /process/stop`, `POST /diagnostics`,
`POST /maintenance/begin`, `POST /maintenance/complete`,
`POST /emergency-stop`.

Every endpoint maps `EquipmentPreconditionException` /
`InvalidStateTransitionException` → **409 Conflict** (the equipment
understood the command but its current state forbids it) and
`ArgumentException` (including `ArgumentOutOfRangeException`) → **400 Bad
Request** (malformed input). This mapping lives in two small generic
helpers (`Execute` / `ExecuteWithResult`) rather than being repeated per
endpoint.

## Concurrency

The equipment singleton is shared across every concurrent HTTP request.
Every public operation on `WaferHandlingRobot` takes an internal `lock`
before touching state, so concurrent commands are serialized exactly like a
real controller process handling one command at a time against one piece of
hardware. `ConcurrencyIntegrationTests` fires genuinely concurrent requests
at the in-process test server to verify this holds (see
[test-procedures.md](test-procedures.md)).

## Project layout

```
src/
  EquipmentSimulator.Core/   the simulator: state machine, fault injection, logging
  EquipmentSimulator.Api/    ASP.NET Core minimal API control surface
tests/
  EquipmentSimulator.UnitTests/         xUnit, no network/process boundary
  EquipmentSimulator.IntegrationTests/  xUnit + WebApplicationFactory, real HTTP through the API
docs/
  architecture.md            this file
  test-procedures.md         how to run/extend the test suite, coverage report
  bugs-found.md              real bugs found and fixed during testing
```
