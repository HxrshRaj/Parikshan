# Equipment qualification (IQ / OQ / PQ)

> **Simulated equipment.** Everything here qualifies the Parikshan *simulator*,
> not a physical tool. The protocol structure follows normal IQ/OQ/PQ practice;
> the numbers come from the simulator and its cycle-time model.

The qualification module (`src/EquipmentSimulator.Qualification`) runs three
phases in order. A failed phase stops the later ones, as in normal practice: OQ
is not run on a failed installation and PQ is not run on a failed OQ. A phase
that was not executed is reported as not passed.

| Phase | Question | What it checks |
|---|---|---|
| **IQ** Installation | Is the right thing installed and configured? | .NET runtime major version; `EquipmentSimulator.Core` assembly version; SHA-256 of the installed equipment configuration against the approved baseline; self-test failure rate within limit; every required sensor present; each sensor's nominal value inside its own valid band; every required recipe has an approved, active version |
| **OQ** Operational | Does every operating mode and limit behave as specified? | 40 forced-outcome tests with scripted randomness: self-test pass and fail, load/unload, double-load and no-wafer interlocks, full recipe run, forced step failure at a known step, pause/resume, operator stop, e-stop from each of the 4 active states, e-stop refused when idle, diagnostics in spec, **each sensor exactly at its lower and upper limit (inclusive) and just outside both**, diagnostics refused mid-process, 1-step recipe, 0-step and failure-rate > 1 refused, failure rate 1.0 always faults, fault recovery through maintenance, no restart from Error without maintenance, and all 7 states reachable |
| **PQ** Performance | Does it hold spec over many production-like cycles? | N back-to-back cycles (default 1000) of load, run recipe, unload, with a **seeded** random source, diagnostics every 25 cycles, and fault recovery through maintenance. Checks yield, throughput, fault rate, zero controller rejections, and wafer accounting |

## PQ specification (fixed before the run)

| Parameter | Value |
|---|---|
| Cycles | 1000 |
| Seed | 20261222 |
| Recipe | 5 steps, simulated step failure rate 0.002 |
| Yield | >= 97% |
| Throughput | >= 10 wafers/hour |
| Fault rate (process + self-test faults / cycles) | <= 3% |

Throughput uses a **simulated cycle-time model**, because the simulator has no
real motion: load 12 s, unload 12 s, 45 s per step, initialize 30 s,
diagnostics 20 s, fault recovery 900 s. The report prints both the simulated
hours and the real wall-clock time the run took.

## Running it

```bash
dotnet run --project src/EquipmentSimulator.QualificationCli -- \
  --manifest qualification/iq-manifest.json \
  --out qualification/reports \
  --executed-by "your name" \
  --source-revision "$(git rev-parse HEAD)"
```

Exit code 0 = all phases passed, 1 = a test failed, 2 = bad arguments.
Optional: `--cycles N`, `--seed N`.

## Outputs and versioning

Each run writes into the output folder:

- `QR-NNNN.json`: the machine-readable record of every test (expected, actual, pass/fail) and the PQ metrics.
- `QR-NNNN.html`: the report, laid out like a signed-off qualification document: header block, per-phase tables, PQ metrics, the SHA-256 of the JSON record, and **blank** Reviewed-by / Approved-by signature lines.
- `register.json`: an append-only register (number, date, verdict, counts, record hash, source revision).

Report numbers come from the register, so an issued report is never
overwritten; a re-run gets the next number. Reports are committed to git, which
gives them version history.

The signature block is a placeholder for a human reviewer. It is **not** a
21 CFR Part 11 electronic signature, and the record hash proves only that the
HTML and JSON belong together, not who approved them.

## Re-baselining after an approved configuration change

IQ fails if `EquipmentOptions.Default` changes, by design. After the change is
approved, update `configurationChecksum` in `qualification/iq-manifest.json`
(the failing IQ-003 row prints the new value) in the same commit. A unit test
(`Committed_manifest_matches_the_shipped_default_configuration`) fails CI if the
two drift apart.

## Limitations

- IQ checks the software install and configuration only. There is no hardware, no calibration certificates, no utilities.
- PQ yield and fault rate depend on the seeded random draws and the simulated failure rates; they say nothing about a physical tool.
- The protocol is executed by code, not by a person following a paper protocol, so there are no deviation records.
