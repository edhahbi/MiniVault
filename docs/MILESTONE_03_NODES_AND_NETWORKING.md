# Milestone 03 — NODES — AND — NETWORKING: Storage Nodes and Networking

## Objective
Separate the storage engine into independently running storage-node processes and add coordinator-to-node communication.

## Scope
- Create node host and coordinator host projects or equivalent deployable processes.
- Keep the versioned `VLT1` TCP block protocol and the HTTP control-plane contracts (ADR-0004); gRPC is not adopted.
- Implement node identity, registration, heartbeat, and graceful shutdown.
- Expose node health and capacity information.
- Add deadlines, cancellation, bounded message sizes, and structured RPC errors.
- Add Docker Compose development topology with one coordinator and at least three nodes.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists: separate Coordinator and node processes, registration and heartbeats over HTTP, `VLT1` TCP protocol with frame tests, Docker Compose with one Coordinator and three nodes, graceful TCP shutdown.

Must close: **G-11** (block-size compatibility at registration). Protocol is TCP + HTTP, not gRPC (ADR-0004).

## Acceptance criteria
- [ ] Three independent node processes can register with the coordinator.
- [ ] Coordinator can call node health and storage operations.
- [ ] Node restart and graceful shutdown are handled.
- [ ] RPC deadlines and cancellation are tested.
- [ ] No client-facing operation depends on hard-coded node addresses.

## Deliverable
Deliver a reproducible local cluster with three storage nodes.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
