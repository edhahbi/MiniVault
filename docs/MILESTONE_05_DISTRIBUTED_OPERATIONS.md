# Milestone 05 — DISTRIBUTED — OPERATIONS: Distributed File Operations

## Objective
Complete end-to-end upload, commit, download, and delete across coordinator and storage nodes.

## Scope
- Implement upload planning and target selection.
- Transfer data to selected nodes through the Coordinator (ADR-0005).
- Verify size and checksum at each target.
- Implement commit protocol and explicit commit point.
- Implement file lookup and replica selection for downloads.
- Implement logical delete and retryable physical cleanup.
- Implement idempotent retries (`Idempotency-Key`); decide whether an operation-status API is needed (G-19).
- Add reconciliation for coordinator crashes between node and metadata steps.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists: streaming upload through the Coordinator, explicit commit point (ADR-0007), failover download, logical delete with retried physical cleanup, idempotent completion per upload id.

Must close: **G-02**, **G-03**, **G-04**, **G-15**, **G-19**, **G-21**, **G-23**, **G-24**, the ADR-0011 open points, and the five kill/retry failure tests in FAILURE_MODEL §5.

## Acceptance criteria
- [ ] Client can upload, retrieve, and delete files through stable APIs.
- [ ] Files are never downloadable or reported `Available` before the commit point.
- [ ] Retries after uncertain responses do not create duplicate files or spurious conflicts.
- [ ] Coordinator restart does not permanently orphan block data or leave files stuck in `Uploading` or `Deleting`.
- [ ] Large transfers remain bounded in memory.
- [ ] End-to-end tests run against multiple real node processes or containers.

## Deliverable
Deliver v0.2: functional distributed storage without promising replica fault tolerance yet.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
