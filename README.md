# Equipment Control Simulator & Test Automation Framework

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
  EquipmentSimulator.Core/   the simulator: state machine, fault injection, structured logging
  EquipmentSimulator.Api/    REST control surface (ASP.NET Core minimal API)
tests/
  EquipmentSimulator.UnitTests/         175+ xUnit tests against the simulator directly
  EquipmentSimulator.IntegrationTests/  end-to-end tests driving the real HTTP API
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

Then open `coverage/index.html`. Last measured: **97.9% line / 89.4% branch
coverage**; the one deliberate, documented gap is explained in
[docs/test-procedures.md](docs/test-procedures.md#what-not-covered-and-why).

## Documentation

- [docs/architecture.md](docs/architecture.md) — state machine diagram, API design rationale, concurrency model
- [docs/test-procedures.md](docs/test-procedures.md) — test strategy, how to run/extend the suite, coverage report
- [docs/bugs-found.md](docs/bugs-found.md) — three real bugs found and fixed during testing, with root cause and regression tests
