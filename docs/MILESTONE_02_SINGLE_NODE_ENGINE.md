# Milestone 02 — SINGLE — NODE — ENGINE: Single-Node Storage Engine

## Objective
Build a correct local storage engine that can persist, serve, verify, and recover blocks.

## Scope
- Implement a storage abstraction independent of the network layer.
- Implement write (stage and promote), read, and delete operations for blocks.
- Keep memory bounded: at most one block (4 MiB) per in-flight operation (ADR-0003).
- Compute and verify SHA-256 checksums and byte counts.
- Use temporary files and an atomic promotion strategy appropriate to supported filesystems: write to `temp/`, fsync the file, rename into place, fsync the directory, then acknowledge (ADR-0007, G-01).
- Persist enough local state to recover after process restart.
- Define concurrency control for operations on the same block.
- Implement cleanup for abandoned temporary block files.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists: `BlockStore` writes to `temp/` then renames, verifies SHA-256 before writing, rebuilds its index and clears `temp/` at start-up (`RestartNode_RecoversPersistedBlocks`).

Must close: **G-01** (fsync file and directory before `Ok`). Must add the failure tests "restart with temporary files present", "corrupt bytes on disk" (node side) and "fill a node disk" (FAILURE_MODEL §5), and verify the supported filesystems (ext4, xfs).

## Acceptance criteria
- [ ] No more than one block per in-flight operation is buffered in memory.
- [ ] A restart, and a power loss simulated by dropping unsynced writes, preserves acknowledged blocks and never exposes incomplete writes as stored.
- [ ] Wrong size or checksum is rejected.
- [ ] Concurrent operations cannot corrupt a block.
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
