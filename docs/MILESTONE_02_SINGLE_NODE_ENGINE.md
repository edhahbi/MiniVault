# Milestone 02 — SINGLE — NODE — ENGINE: Single-Node Storage Engine

## Objective
Build a correct local storage engine that can persist, stream, verify, and recover objects.

## Scope
- Implement a storage abstraction independent of the network layer.
- Implement create/stage, commit, read, and delete operations.
- Stream large objects with bounded memory usage.
- Compute and verify SHA-256 checksums and byte counts.
- Use temporary files and an atomic promotion strategy appropriate to supported filesystems.
- Persist enough local state to recover after process restart.
- Define concurrency control for operations on the same object.
- Implement cleanup for abandoned temporary objects.

## Acceptance criteria
- [ ] Large files are not fully buffered in memory.
- [ ] A restart preserves committed objects and does not expose incomplete uploads as committed.
- [ ] Wrong size or checksum is rejected.
- [ ] Concurrent operations cannot corrupt an object.
- [ ] Disk-full and I/O errors are surfaced safely.
- [ ] Unit and integration tests cover success, cancellation, restart, and corruption.

## Deliverable
Deliver a runnable single-node executable or host plus automated storage-engine tests.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
