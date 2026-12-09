# Milestone 04 — METADATA — MANAGEMENT: Metadata Management

## Objective
Introduce durable metadata for objects, upload sessions, nodes, and replicas.

## Scope
- Implement the logical entities and invariants in DATA_MODEL.md.
- Use PostgreSQL as the initial metadata authority.
- Add migrations, unique constraints, and indexes.
- Implement transactional state transitions.
- Persist idempotency keys and operation status.
- Keep large byte transfers outside database transactions.
- Add metadata repository tests against a real PostgreSQL test container.

## Acceptance criteria
- [ ] Metadata survives coordinator restart.
- [ ] Illegal object and replica state transitions are rejected.
- [ ] Idempotency key reuse returns the original operation when payload matches and conflicts when it differs.
- [ ] Concurrent updates cannot create duplicate replica records or contradictory object state.
- [ ] Migrations work from an empty database and from the previous schema version.

## Deliverable
Deliver durable metadata with migration and integration-test coverage.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
