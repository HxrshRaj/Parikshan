# Test procedures

## Why xUnit

xUnit was chosen over NUnit/MSTest because it's the current default for new
.NET projects, its `[Theory]`/`[InlineData]`/`[MemberData]` model is the
cleanest of the three for the heavily data-driven precondition tests this
project relies on, and it integrates with `coverlet.collector` and
`dotnet test` with zero extra configuration.

## Test project layout

| Project | What it tests | How |
|---|---|---|
| `tests/EquipmentSimulator.UnitTests` | `EquipmentSimulator.Core` — the state machine and fault-injection logic in isolation | Constructs `WaferHandlingRobot` directly, no network/process boundary. Uses `ScriptedRandomSource` to make "random" outcomes deterministic. |
| `tests/EquipmentSimulator.IntegrationTests` | The full stack through the real HTTP surface | `WebApplicationFactory<Program>` hosts the actual API in-process; tests issue real `HttpClient` requests and assert on real status codes and JSON bodies. Nothing inside the app is mocked. |

201 tests total (178 unit + 23 integration) as of the last full run.

## What's tested and why

- **State machine correctness** ([`StateTransitionTableTests`](../tests/EquipmentSimulator.UnitTests/StateTransitionTableTests.cs)) —
  every one of the 42 possible `(from, to)` state pairs is checked: the ~16
  legal ones must return `true`, every other pair must return `false`. This
  is a `[Theory]`/`[MemberData]` test generating the "invalid" set
  programmatically from the "valid" set, so adding a new state to the enum
  without updating the transition table shows up as new uncovered pairs
  automatically rather than needing someone to remember to add cases.
- **Every operation's preconditions and postconditions** (`RobotTests/*`) —
  for each of the 11 public operations: does it succeed from every state it
  should, and get rejected (with the right exception type, and a log entry)
  from every state it shouldn't. State-rejection tests are `[Theory]` over
  `RobotStateBuilder.Build(state)`, which drives a fresh robot into an
  arbitrary target state using only legitimate public operations (never
  reflection) — see [`RobotStateBuilder.cs`](../tests/EquipmentSimulator.UnitTests/Support/RobotStateBuilder.cs).
- **Fault injection** ([`ProcessExecutionTests`](../tests/EquipmentSimulator.UnitTests/RobotTests/ProcessExecutionTests.cs),
  [`DiagnosticsTests`](../tests/EquipmentSimulator.UnitTests/RobotTests/DiagnosticsTests.cs),
  [`FaultInjectionIntegrationTests`](../tests/EquipmentSimulator.IntegrationTests/FaultInjectionIntegrationTests.cs)) —
  `ScriptedRandomSource` forces a step failure at an exact, chosen step
  (`[Theory]` over "fails at step 1 of 3" / "2 of 3" / "3 of 3") and a
  sensor reading to an exact out-of-range value, so these tests assert on
  precise outcomes instead of "run it enough times and hope it fails once."
- **Concurrency** ([`ConcurrencyIntegrationTests`](../tests/EquipmentSimulator.IntegrationTests/ConcurrencyIntegrationTests.cs)) —
  fires genuinely concurrent HTTP requests at the shared equipment singleton
  and asserts the internal lock actually serializes them (exactly one
  `LoadWafer` wins; 20 concurrent process steps come back numbered 1–20 with
  no duplicates or gaps).
- **API contract** ([`PreconditionRejectionIntegrationTests`](../tests/EquipmentSimulator.IntegrationTests/PreconditionRejectionIntegrationTests.cs),
  [`ValidationIntegrationTests`](../tests/EquipmentSimulator.IntegrationTests/ValidationIntegrationTests.cs)) —
  equipment-level rejections map to `409 Conflict`; malformed request bodies
  map to `400 Bad Request`. Both are checked through real HTTP round-trips,
  not by calling the mapping helper directly.

## Running the tests

```bash
# Everything
dotnet test

# One project
dotnet test tests/EquipmentSimulator.UnitTests/EquipmentSimulator.UnitTests.csproj

# One test class or method
dotnet test --filter "FullyQualifiedName~ProcessExecutionTests"
dotnet test --filter "FullyQualifiedName~ExecuteNextStep_StepFailsAtGivenPosition"
```

### What a passing result means

`dotnet test` exits 0 and prints `Passed!` with a count for each project.
Every assertion in the suite checks *actual resulting state* — the robot's
`State`/`WaferPresent` properties, the contents of `GetLog()`, the real HTTP
status code and JSON body — never a mocked return value. A green run means
the state machine, fault injection, logging, and HTTP contract all behaved
as specified against real code paths.

### What a failing result means

A red test is either a real regression (something that used to hold no
longer does) or, if you're adding a new test, a sign the test's assumption
about the system is wrong. Do not "fix" a failing test by weakening its
assertion (e.g. `Assert.True(true)`, loosening an exact match to a type
check) — either the production code has a bug (fix the code; see
[bugs-found.md](bugs-found.md) for three real examples caught exactly this
way) or the test's setup is wrong (fix the test, and if the bug was subtle —
e.g. an off-by-one in how many random draws a setup helper consumes — leave
a comment explaining it, the way `ProcessExecutionTests` does).

## Adding a new test case

1. **Testing a new operation precondition or state rejection?** Add an
   `[InlineData]` case (or a new `[Theory]`) in the relevant `RobotTests/*`
   file, using `RobotStateBuilder.Build(state)` to reach the starting state.
2. **Testing a new fault-injection scenario?** Use
   `new ScriptedRandomSource(...)` to force the exact outcome you want — do
   not rely on the default failure rate and repeated runs; that produces
   flaky, non-reproducible tests. Remember that `Initialize()` (and thus
   every `RobotTestHelpers.CreateReadyRobot*` helper) consumes exactly one
   draw from the shared random source for its self-test check before your
   own scripted values are consumed — account for it, or pass
   `RobotTestHelpers.NeverFail()` if you don't need to control that draw.
3. **Testing the HTTP contract?** Add a test to the appropriate
   `*IntegrationTests` class using `EquipmentApiFactory` — set
   `OptionsOverride = TestOptions.NeverFailInit()` unless the test is
   specifically about initialization failure, so the test isn't flaky.
4. Run `dotnet test` and confirm the new test fails for the reason you
   expect before you write the fix (or passes immediately, if you're
   testing already-correct behavior) — a test that has never been observed
   to fail is not verified to be testing anything.

## Code coverage

Generated with [coverlet.collector](https://github.com/coverlet-coverage/coverlet)
(already wired into both test projects) and rendered with
[ReportGenerator](https://github.com/danielpalme/ReportGenerator):

```bash
dotnet test --collect:"XPlat Code Coverage" --results-directory ./coverage-raw

dotnet tool install -g dotnet-reportgenerator-globaltool   # first time only
reportgenerator -reports:"coverage-raw/*/coverage.cobertura.xml" -targetdir:coverage -reporttypes:Html

# Open coverage/index.html in a browser
```

### Actual results (last full run)

297 tests (262 unit + 35 integration), measured locally on .NET 8.0.428 /
Windows 11 on 2026-12-22. CI re-measures on every push (Ubuntu) and prints
the summary in the job log; the first CI run measured 98.6% line / 90.6%
branch on Linux. The two differ slightly because some socket-teardown
branches only run on one OS.

| Metric | Before the qualification/protocol work (201 tests) | Now (297 tests) |
|---|---|---|
| Line coverage | 97.9% (467 / 477) | **98.2%** (2359 / 2401) |
| Branch coverage | 89.4% (68 / 76) | **91.7%** (644 / 702) |
| Method coverage | 96.2% (76 / 79) | **98.9%** (371 / 375) |

| Assembly | Line |
|---|---|
| `EquipmentSimulator.Api` | 100% |
| `EquipmentSimulator.Core` | 98.4% |
| `EquipmentSimulator.Protocols` | 96.8% |
| `EquipmentSimulator.Qualification` | 99.8% |

The `EquipmentSimulator.QualificationCli` entry point (one line that calls
`QualificationCommand.Run`) is not loaded by any test project, so coverlet does
not measure it; the command logic it calls is covered in `QualificationTests`.

Lowest-covered classes and why: `RobotOpcUaServer` (87.1%: the branch where the
OPC UA stop exceeds its 10 s bound, and the invalid-certificate branch, are not
forced), `HsmsHostClient` (90%: exception branches during socket teardown).

### What's NOT covered, and why

The entire gap is one class: **`InvalidStateTransitionException`** (and the
three-line throw site for it inside `WaferHandlingRobot.TransitionTo()`) —
0% covered, 10 uncovered lines total. This is intentional, not an oversight:

Every public operation on `WaferHandlingRobot` (`LoadWafer`, `StartProcess`,
`Pause`, etc.) guards its own state transition with an `EnsureState(...)`
precondition check *before* ever calling `TransitionTo(...)`. Those
`EnsureState` checks are exhaustively tested (every operation × every state
it should reject, via `RobotStateBuilder`). Because of that, the
`StateTransitionTable.IsValid(...)` check inside `TransitionTo()` — which is
what would throw `InvalidStateTransitionException` — can only ever fail if
an operation's own precondition check disagrees with the transition table,
which `StateTransitionTableTests` proves cannot happen for any transition
any operation actually attempts. Triggering the exception through the
public API is therefore provably impossible; the only way to cover it would
be to call the private `TransitionTo` method via reflection with a
deliberately-wrong target state, which would test the test harness's
ability to break encapsulation, not any real behavior. The class stays as a
verified, permanent safety net rather than dead code to delete, and its
0% coverage is left visible in the report rather than hidden with an
exclusion attribute, so it's an explicit, reviewable decision.
