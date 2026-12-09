# Milestone 07 — FAILURE — DETECTION — RECOVERY: Failure Detection and Recovery

## Objective
Detect suspected failures safely and automate recovery without treating timeouts as proof of death.

## Scope
- Implement heartbeat tracking and configurable suspicion thresholds.
- Model node states and legal transitions.
- Exclude suspected/unavailable nodes from new placement according to policy.
- Implement node drain and graceful departure.
- Reconcile returning nodes before marking them healthy.
- Schedule bounded, idempotent replica repair.
- Expose repair backlog and recovery progress.

## Acceptance criteria
- [ ] Transient network delay does not permanently remove a node.
- [ ] Unavailable nodes are not selected for normal reads/writes.
- [ ] Returning nodes are reconciled before serving data.
- [ ] Repair does not create duplicate replicas or overload the cluster.
- [ ] Failure tests cover process kill, network partition, and restart.

## Deliverable
Deliver automated detection and repair for documented single-node failures.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
