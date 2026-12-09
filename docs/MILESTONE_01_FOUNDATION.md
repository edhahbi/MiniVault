# Milestone 01 — FOUNDATION: Foundation and System Design

## Objective
Define product boundaries, invariants, decisions, and test strategy before implementation.

## Scope
- Read all specification files and inspect the repository.
- Choose file identity, immutability/versioning, initial durability policy, and supported deployment assumptions.
- Document data flow for upload, commit, download, delete, node registration, and recovery.
- Document explicit non-goals and unresolved decisions.
- Create initial architecture decision records (ADRs).

## Acceptance criteria
- [x] PRODUCT_REQUIREMENTS.md, ARCHITECTURE.md, DATA_MODEL.md, PROTOCOL.md, and FAILURE_MODEL.md are internally consistent.
- [x] Every important operation has a sequence description and failure behavior.
- [x] The first release scope is small enough to implement and test.
- [x] No distributed consensus or orchestration complexity is introduced prematurely.

## Outcome (2026-12-09)

Decisions (from the user): the pack describes the existing MiniVault system; per-user
directories stay; REST + binary TCP stay; SQLite moves to PostgreSQL in M4.

| Criterion | Evidence |
|---|---|
| Internal consistency | All five documents use one vocabulary (files, blocks, replicas, nodes), one set of state names (`DATA_MODEL.md`), one protocol (`PROTOCOL.md`) and one gap register (`BASELINE.md`). |
| Sequences with failure behaviour | `ARCHITECTURE.md` §4: upload, download, delete, node registration and heartbeat, failure detection and repair, cleanup, restart; each with a failure table. |
| First-release scope | v0.1 needs only M2's gap G-01 and its engine tests; the system already runs end to end. |
| No premature consensus | ADR-0008: one Coordinator; consensus deferred to M8. |

Artifacts: `BASELINE.md` (24 gaps, open decisions), `decisions/0001`–`0011`, rewritten
`README.md`, `PRODUCT_REQUIREMENTS.md`, `ARCHITECTURE.md`, `DATA_MODEL.md`, `PROTOCOL.md`,
`FAILURE_MODEL.md`, and milestone files M2–M12 aligned with the decisions. No production code
changed, so no tests were added; the existing suite still passes (63 tests).

## Deliverable
No production code is required unless the repository already needs a minimal solution skeleton.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
