# Milestone 06 — REPLICATION: Data Replication

## Objective
Store multiple verified copies and make write durability policy explicit.

## Scope
- Add configurable replication factor and acknowledgement policy.
- Implement replica placement across distinct nodes and, where available, failure domains.
- Implement replication with per-replica acknowledgements.
- Record replica lifecycle and verified checksums.
- Implement read selection among healthy replicas.
- Implement initial repair for missing replicas.
- Document the exact write acknowledgement and durability guarantee.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists: `R` = 2 on distinct healthy nodes, all-replicas acknowledgement, verified reads with failover, node-to-node repair (`StoppingNode_TriggersRepair_AndDownloadStillSucceeds`).

Must close: **G-05** (`Corrupt` state, scrubbing, explicit data-loss reporting). Failure domains beyond "distinct node" are optional.

## Acceptance criteria
- [ ] A successful write meets the configured acknowledgement policy.
- [ ] No two replicas for one block are placed on the same node.
- [ ] A failed replica is not treated as healthy.
- [ ] Reads can use another verified replica when one node is unavailable.
- [ ] Repair restores the configured replica count when enough healthy capacity exists.
- [ ] Tests cover partial replication and coordinator restart.

## Deliverable
Deliver v0.3 replication with a documented durability contract.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
