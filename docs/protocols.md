# Industrial communication: OPC UA, Modbus TCP, SECS/GEM

> **Simulated equipment, simplified protocols.** The SECS/GEM layer is a
> simplified implementation of parts of SEMI E5 (SECS-II), E37 (HSMS) and E30
> (GEM). It is **not** certified, complete or conformance-tested. Nothing here
> has been tested against a commercial MES, PLC or SCADA package.

All three servers start with the API (`dotnet run --project src/EquipmentSimulator.Api`)
and are configured in the `Protocols` section of `appsettings.json`.

| Protocol | Default endpoint | Library |
|---|---|---|
| OPC UA | `opc.tcp://localhost:4840/Parikshan` | OPC Foundation UA .NET Standard 1.5.378 (MIT, NuGet) |
| Modbus TCP | `127.0.0.1:5020`, unit id 1 | NModbus 3.0.83 (MIT) |
| SECS-II over HSMS | `127.0.0.1:5000`, passive (equipment) mode | written in this repo (`src/EquipmentSimulator.Protocols/Secs`) |

Every protocol sends its commands through one `EquipmentCommandGateway`, so
an OPC UA method call, a Modbus register write and a SECS S2F41 hit the same
interlocks as the REST API. **A recipe runs only if it has an approved, active
version** in the recipe store (see [change-management.md](change-management.md)).
The gateway's result codes are shared by all three:

| Code | Meaning | SECS HCACK |
|---|---|---|
| 0 | OK | 0 |
| 1 | Unknown command | 1 |
| 2 | Cannot perform now (interlock / wrong state) | 2 |
| 3 | Invalid parameter (missing, or recipe not approved) | 3 |

Commands: `INITIALIZE`, `LOAD` (WAFERID, optional), `UNLOAD`, `RUN` (RECIPEID),
`START` (RECIPEID), `STEP`, `PAUSE`, `RESUME`, `STOP`, `ESTOP`, `DIAGNOSTICS`,
`MAINT_BEGIN`, `MAINT_END`.

## OPC UA address space

Namespace `urn:parikshan:equipment-simulator`, string node ids.

| Node | Type | Notes |
|---|---|---|
| `Robot` | Object | `Objects/WaferHandlingRobot` |
| `Robot.State`, `Robot.StateCode` | String, Int32 | state name and enum value (Idle=0 ... Maintenance=6) |
| `Robot.WaferPresent`, `Robot.CurrentWaferId` | Boolean, String | |
| `Robot.WafersCompleted`, `Robot.CommandsExecuted` | Int32 | |
| `Robot.Sensors.ChamberTemperatureC`, `...ChamberPressureTorr`, `...ArmVibrationMm` | Double | simulated values |
| Methods `Initialize`, `LoadWafer(WaferId)`, `UnloadWafer`, `RunRecipe(RecipeId)`, `EmergencyStop`, `ExecuteCommand(Command, Argument)` | | each returns `(UInt32 Ack, String Message)` |

Values refresh after every gateway command and on a 500 ms timer (for changes
made through REST and for sensor drift). Endpoints: SecurityPolicy None (local
development and tests) and Basic256Sha256 Sign&Encrypt. Anonymous user tokens
only. A self-signed certificate is created on first start. **The server
auto-accepts untrusted client certificates and the listener binds all
interfaces; that is a simulator convenience and is not safe on a real
network.**

## Modbus TCP register map (unit 1, zero-based addresses)

| Table | Address | Meaning |
|---|---|---|
| Discrete inputs (FC02) | 0 / 1 / 2 / 3 / 4 | wafer present / Ready / Running / Error (faulted) / Maintenance |
| Coils (FC01, FC05, FC15) | 0 | write 1 = emergency stop (always reads back 0) |
| Input registers (FC04) | 0 | state code |
| | 1 | wafer present (0/1) |
| | 2 | wafers completed |
| | 3 | commands executed |
| | 10 + i | sensor i as signed 16-bit, value x 100 (10 = temperature, 11 = pressure, 12 = vibration) |
| Holding registers (FC03, FC06, FC16) | 0 | command register: write a code to execute it (reads back the last code) |
| | 1 | last command result (gateway code above) |
| | 2 | command sequence counter |

Command codes: 1 INITIALIZE, 2 LOAD (auto wafer id), 3 UNLOAD, 4 RUN
(`Protocols:ModbusRunRecipeId`, default PLASMA-ETCH), 5 ESTOP, 6 DIAGNOSTICS,
7 MAINT_BEGIN, 8 MAINT_END, 9 STOP, 10 PAUSE, 11 RESUME. Unmapped addresses read
as 0 and writes to them are ignored.

## SECS/GEM (simplified)

HSMS: Select.req/rsp, Linktest.req/rsp, Separate.req. A data message before
Select gets Reject.req (reason 4); an unsupported control type gets Reject.req
(reason 1). A malformed frame closes the connection. One host at a time. No
T5/T6/T7/T8 timers.

| Message | Direction | Behaviour |
|---|---|---|
| S1F1 / S1F2 Are You There | host -> equipment | `<L [MDLN "PRK-WHR-SIM"] [SOFTREV]>` |
| S1F13 / S1F14 Establish Communications | host -> equipment | COMMACK 0 + MDLN/SOFTREV |
| S1F3 / S1F4 Selected Equipment Status | host -> equipment | SVID 1 state (A), 2 wafer present (BOOLEAN), 3 wafer id (A), 4 wafers completed (U4), 100+i sensor i (F8); unknown SVID -> zero-length item |
| S2F41 / S2F42 Host Command | host -> equipment | `<L [RCMD] <L <L [CPNAME] [CPVAL]> ...>>`, reply HCACK per the table above |
| S6F11 / S6F12 Event Report | equipment -> host | sent on every state change: DATAID, CEID (1000 + state: Idle 1000 ... Ready 1002, Error 1005, Maintenance 1006), one report (RPTID 1) with from-state, to-state, wafer id, timestamp |
| unknown function / stream | | S9F5 / S9F3 with the 10-byte header |

**Not implemented:** GEM control state model (online/offline, local/remote),
dynamic event and report definition (S2F33/S2F35/S2F37), alarms (S5), spooling,
equipment constants (S2F13/S2F15), process program management (S7), terminal
services (S10), clock (S2F17/S2F31), and SECS-I.

## How it is tested

- Unit: SECS-II encode/decode against known SEMI E5 header bytes (U4 = 0xB1, A = 0x41, ...), 1/2/3 length bytes, malformed input, nesting limits; HSMS header layout; every GEM message handler; the Modbus data store's whole map.
- Integration, over real sockets: an NModbus TCP master; the HSMS host client (select, S1F1, S1F13, S1F3, S2F41, unsolicited S6F11 with auto S6F12, linktest, reject-before-select, garbage frame, T3 timeout); the official OPC Foundation client (browse namespace, read tags, call methods); and the real API host starting all three listeners from configuration.
- Cross-stack: `tools/python-clients/interop_check.py` drives a running simulator with **pymodbus** and **asyncua**, two independent non-.NET stacks. It found the stale-tag bug in [bugs-found.md](bugs-found.md#bug-4).
