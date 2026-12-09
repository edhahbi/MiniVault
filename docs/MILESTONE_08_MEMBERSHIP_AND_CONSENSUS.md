# Milestone 08 — MEMBERSHIP — AND — CONSENSUS: Cluster Membership and Consensus

## Objective
Make critical cluster metadata coordination resilient to coordinator failure and split-brain scenarios.

## Scope
- Decide whether to adopt an existing Raft implementation or an external consensus service such as etcd.
- Document quorum, leader, membership-change, and network-partition behavior.
- Persist and recover consensus state according to the selected implementation.
- Integrate leader-aware metadata writes and fencing.
- Define behavior when quorum is unavailable: fail closed for operations requiring consensus.
- Test leader loss, re-election, membership changes, and partitions.
- Document operational backup and restore for consensus state.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists: one Coordinator, metadata in one database (ADR-0008).

Must close: **G-14** (a second Coordinator is refused or fenced).

## Acceptance criteria
- [ ] A single authoritative leader is established by the selected consensus mechanism.
- [ ] Conflicting metadata commits cannot be accepted by competing leaders.
- [ ] Loss of quorum produces documented unavailability rather than unsafe writes.
- [ ] Leader failover and restart tests pass.
- [ ] Consensus state can be backed up and restored using a documented procedure.

## Deliverable
Do not implement a home-grown consensus algorithm for production use. Deliver an integrated and tested coordination layer.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
