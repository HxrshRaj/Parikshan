# Recipe change management

> Simulated recipes. The rules mirror normal fab change control, scaled down.

`RecipeStore` (`src/EquipmentSimulator.Core/Recipes`) holds every recipe as
numbered, immutable versions.

```
Submit (author) ──> PendingApproval ──approve (different person)──> Active ──(newer version approved)──> Superseded
                          │                                           ▲                                  │
                          └──reject (reason required)──> Rejected     └──────────rollback (audited)──────┘
```

Rules enforced in code (and tested):

1. **Every change is a new version.** Content (step count, simulated failure rate, setpoints) is immutable and has a SHA-256 checksum over a canonical, sorted form.
2. **Two-person rule.** The approver must not be the author (case-insensitive).
3. **One pending change at a time** per recipe, and a change with identical content is refused.
4. **Only an Active version runs.** The gateway (REST `POST /api/recipes/{id}/run`, OPC UA `RunRecipe`, Modbus code 4, SECS `RUN`) refuses a recipe with no approved active version. While a new version is pending, the previous active version stays live.
5. **Rollback** re-activates a previously approved (Superseded) version. It restores known-good content, so it needs no second approval, but it requires an actor and a reason and is audited.
6. **Diffs** are field level (`Added` / `Removed` / `Modified`) between any two versions.
7. **Audit trail.** SUBMIT, APPROVE, REJECT, ROLLBACK and RUN are appended to a hash-chained log: each entry stores the SHA-256 of the previous one. `GET /api/recipes/audit` re-verifies the chain and reports the first broken entry. This makes edits and deletions *evident*; it does not stop someone who can rewrite the whole log, and it is not a Part 11 e-signature system.

## REST API

| Method | Path | Body |
|---|---|---|
| GET | `/api/recipes` | list with active version and checksum |
| GET | `/api/recipes/{id}/versions[/{v}]` | |
| POST | `/api/recipes/{id}/versions` | `{author, changeReason, stepCount, stepFailureRate, setpoints}` -> 201 |
| POST | `/api/recipes/{id}/versions/{v}/approve` | `{reviewer, comment}` |
| POST | `/api/recipes/{id}/versions/{v}/reject` | `{reviewer, comment}` (comment is the required reason) |
| POST | `/api/recipes/{id}/rollback` | `{toVersion, actor, reason}` |
| GET | `/api/recipes/{id}/diff?from=1&to=2` | |
| GET | `/api/recipes/audit` | `{chainIntact, firstBrokenSequence, entries}` |
| POST | `/api/recipes/{id}/run` | runs the active version on the loaded wafer |

Status codes: 404 unknown recipe/version, 409 refused by a change-control rule
or an equipment interlock, 400 invalid content.

Limitations: the store is in memory (a restart resets it to the seeded
PLASMA-ETCH v1), and author/approver names are taken from the request body.
There is no authentication, so the two-person rule only binds honest callers.
