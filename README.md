# Equipment Control Simulator & Test Automation Framework

[![CI](https://github.com/HxrshRaj/Parikshan/actions/workflows/ci.yml/badge.svg)](https://github.com/HxrshRaj/Parikshan/actions/workflows/ci.yml)

A C#/.NET simulator of a semiconductor wafer handling robot, built to
exercise real SDET (Software Development Engineer in Test) practice:
designing testable equipment control software and a genuine automated test
framework around it — state machine testing, data-driven testing,
integration testing through a real HTTP API, deliberate fault injection,
and a real code coverage report.

The test automation framework is the actual deliverable here, not a
formality bolted onto the simulator. See [docs/test-procedures.md](docs/test-procedures.md)
for the full test strategy and [docs/bugs-found.md](docs/bugs-found.md) for
three real bugs the test suite caught and fixed during development.

## Equipment engineering features

All equipment, recipes and production data here are **simulated**.

| Area | What it does | Doc |
|---|---|---|
| **Equipment qualification (IQ/OQ/PQ)** | IQ checks runtime/assembly versions, a SHA-256 of the installed configuration against an approved manifest, required sensors and approved recipes. OQ forces every operating mode and every sensor limit (inclusive boundaries and just outside). PQ runs 1000 seeded production cycles and checks yield, throughput (simulated cycle-time model) and fault rate against a fixed spec. Writes a numbered, never-overwritten HTML + JSON report with a record hash and blank sign-off lines, plus a register. | [docs/qualification.md](docs/qualification.md), [latest report](qualification/reports/) |
| **OPC UA server** | OPC Foundation .NET Standard stack: `Objects/WaferHandlingRobot` with state, wafer and sensor tags plus methods (Initialize, LoadWafer, RunRecipe, EmergencyStop, ...). | [docs/protocols.md](docs/protocols.md) |
| **Modbus TCP slave** | NModbus: discrete inputs, coils (e-stop), input registers (state, counters, scaled sensors), and a holding-register command interface, as a PLC/SCADA integration would see it. | [docs/protocols.md](docs/protocols.md#modbus-tcp-register-map-unit-1-zero-based-addresses) |
| **SECS/GEM (simplified)** | SECS-II codec + HSMS passive endpoint written here: S1F1/F2, S1F13/F14, S1F3/F4, S2F41/F42 remote commands, S6F11 event reports on every state change, S9 errors. A **simplified implementation of parts of SEMI E5/E37/E30, not certified.** | [docs/protocols.md](docs/protocols.md#secsgem-simplified) |
| **Recipe change management** | Versioned recipes with checksums, field-level diffs, two-person approval before a version goes live, rollback, and a hash-chained audit trail. Every protocol refuses to run an unapproved recipe. | [docs/change-management.md](docs/change-management.md) |

Measured on the committed qualification run
([`qualification/reports/QR-0001.html`](qualification/reports/QR-0001.html), simulated equipment):

| | Result |
|---|---|
| IQ / OQ / PQ | 11/11, 37/37, 5/5 tests passed |
| PQ cycles (seed 20261222) | 1000 attempted, 987 completed, 13 simulated process faults |
| Yield | 98.7% (spec >= 97%) |
| Throughput | 13.66 wafers/h on the simulated cycle-time model (spec >= 10) |
| Fault rate | 1.3% (spec <= 3%) |
| Interop | `interop_check.py` passed 14/14 checks with pymodbus 3.8.6 and asyncua 1.1.5 |

```bash
dotnet run --project src/EquipmentSimulator.Api                       # REST :5087, OPC UA :4840, Modbus :5020, HSMS :5000
dotnet run --project src/EquipmentSimulator.QualificationCli -- --manifest qualification/iq-manifest.json --out qualification/reports
pip install -r tools/python-clients/requirements.txt && python tools/python-clients/interop_check.py   # cross-stack check
```

## What's being simulated, and why it's structured this way

`EquipmentSimulator.Core` models a single-wafer front-end handling robot —
the equipment that moves a wafer between a cassette/load port and a process
chamber — as an explicit state machine (`Idle`, `Initializing`, `Ready`,
`Running`, `Paused`, `Error`, `Maintenance`) with validated transitions,
realistic operation preconditions (can't start a process without a wafer
loaded; can't load a second wafer onto an occupied handler), and two
independent, configurable sources of simulated failure (a process step that
fails a percentage of the time; a sensor reading that can drift out of
valid range). Every transition and operation is logged with a UTC timestamp.

`EquipmentSimulator.Api` exposes the simulator over a REST control surface
(ASP.NET Core minimal API) rather than a console or WPF UI — chosen
specifically because a REST API is testable end-to-end with real HTTP
requests (`WebApplicationFactory` + `HttpClient`), which is the whole point
of the test automation framework this project is built around. Full
rationale in [docs/architecture.md](docs/architecture.md).

```
src/
  EquipmentSimulator.Core/              the simulator: state machine, fault injection, logging, recipe change control
  EquipmentSimulator.Api/               REST control surface; hosts the protocol servers
  EquipmentSimulator.Protocols/         OPC UA, Modbus TCP, SECS-II/HSMS, shared command gateway
  EquipmentSimulator.Qualification/     IQ/OQ/PQ protocols and report writer
  EquipmentSimulator.QualificationCli/  command-line runner for qualification
tests/
  EquipmentSimulator.UnitTests/         xUnit tests against the libraries directly
  EquipmentSimulator.IntegrationTests/  real HTTP API + real sockets (NModbus master, HSMS host, OPC UA client)
qualification/                          approved IQ manifest and issued reports (versioned)
tools/python-clients/                   pymodbus + asyncua interoperability check
docs/
  architecture.md            state machine diagram, API design rationale
  test-procedures.md         test strategy, how to run/extend it, coverage report
  bugs-found.md              real bugs found and fixed via testing
```

## Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## Build

```bash
dotnet build
```

## Run the simulator

```bash
dotnet run --project src/EquipmentSimulator.Api
```

By default this listens on `http://localhost:5087` (see
[`launchSettings.json`](src/EquipmentSimulator.Api/Properties/launchSettings.json)).
In development mode, Swagger UI is available at `/swagger`.

Example session with `curl`:

```bash
curl -X POST http://localhost:5087/api/equipment/initialize
curl -X POST http://localhost:5087/api/equipment/wafer/load \
  -H "Content-Type: application/json" -d '{"waferId":"LOT42-W07"}'
curl -X POST http://localhost:5087/api/equipment/process/run \
  -H "Content-Type: application/json" \
  -d '{"recipeId":"PLASMA-ETCH","stepCount":5,"stepFailureRate":0.0}'
curl http://localhost:5087/api/equipment/log
```

Full endpoint list in [docs/architecture.md](docs/architecture.md#endpoint-surface).

## Run the tests

```bash
dotnet test
```

Runs both the unit suite (against `EquipmentSimulator.Core` directly) and
the integration suite (real HTTP requests against the real API, in-process).
See [docs/test-procedures.md](docs/test-procedures.md) for how to run a
single test/class, what a failing test means, and how to add new cases.

## View the coverage report

```bash
dotnet test --collect:"XPlat Code Coverage" --results-directory ./coverage-raw

dotnet tool install -g dotnet-reportgenerator-globaltool   # first time only
reportgenerator -reports:"coverage-raw/*/coverage.cobertura.xml" -targetdir:coverage -reporttypes:Html
```

Then open `coverage/index.html`. Last measured (297 tests): **98.2% line / 91.7% branch
coverage**; the one deliberate, documented gap is explained in
[docs/test-procedures.md](docs/test-procedures.md#what-not-covered-and-why).

## Documentation

- [docs/architecture.md](docs/architecture.md) — state machine diagram, API design rationale, concurrency model
- [docs/test-procedures.md](docs/test-procedures.md) — test strategy, how to run/extend the suite, coverage report
- [docs/bugs-found.md](docs/bugs-found.md) — three real bugs found and fixed during testing, with root cause and regression tests
