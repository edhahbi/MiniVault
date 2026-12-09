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
- [x] No more than one block per in-flight operation is buffered in memory.
- [x] A restart, and a power loss simulated by dropping unsynced writes, preserves acknowledged blocks and never exposes incomplete writes as stored.
- [x] Wrong size or checksum is rejected.
- [x] Concurrent operations cannot corrupt a block.
- [x] Disk-full and I/O errors are surfaced safely.
- [x] Unit and integration tests cover success, cancellation, restart, and corruption.

## Outcome (2026-12-09)

| Criterion | Evidence |
|---|---|
| One block in memory per operation | The frame codec rejects payloads over `MaxPayloadBytes` before allocating (`ReadFrame_PayloadTooLarge_ThrowsBeforeAllocating`); the store rejects blocks over `MaxBlockSizeBytes` before writing (`PutAsync_BlockLargerThanMaximum_IsRejectedBeforeWriting`); connections are bounded by `MaxConnections`. |
| Restart and power loss | `Restart_PreservesStoredBlocks`, `Restart_WithLeftoverTemporaryFiles_…`, `PutAsync_AcknowledgedBlock_SurvivesPowerLoss`, `PutAsync_PowerLossBeforeContentIsFlushed_…`, `PutAsync_DirectorySyncFails_…`, `DeleteAsync_AcknowledgedDelete_SurvivesPowerLoss`. Removing either fsync makes the power-loss tests fail (checked by mutation). |
| Wrong size or checksum | `PutBlockRequest_SizeMismatch_Throws`, `PutAsync_ChecksumMismatch_IsRejectedAndNothingIsStored`, `PutAsync_DifferentBytesForExistingId_…`. |
| Concurrency | One write lock for writes and deletes; reads see whole blocks only, through atomic rename. `PutAsync_ConcurrentDifferentBytesForOneId_…`, `GetAsync_DuringConcurrentWrites_NeverReturnsAPartialBlock` (this test found G-25, fixed). |
| Disk full and I/O errors | ENOSPC/EDQUOT → `InsufficientSpace`; other I/O errors → `IOError` → protocol `InternalError` "Storage I/O error." without paths; temporary or renamed files are removed. `PutAsync_DiskFull_…`, `PutAsync_IOError_…`, `GetAsync_IOError_…`, `IsDiskFull_RealEnospcFromTheRuntime_…` (`/dev/full`). |
| Success, cancellation, restart, corruption | `BlockStoreTests`, `BlockStoreDurabilityTests` (`PutAsync_CancelledDuringWrite_…`), `GetAsync_BytesCorruptedOnDisk_…`; integration test `RestartNode_RecoversPersistedBlocks`. |

**Design.** Storage I/O goes through `IBlockFileSystem` (`PhysicalBlockFileSystem` in
production). Directory fsync uses libc `open`/`fsync`/`close`, because .NET has no managed API
for it; it is a no-op on Windows, which is unsupported for production. The tests use
`SimulatedPowerLossFileSystem`, which keeps only flushed file content and synced directory
entries when `PowerLoss()` is called.

**Supported filesystems.** Linux ext4, xfs and btrfs. The tests ran on btrfs; no real power-cut
test was run, so the guarantee rests on POSIX fsync semantics plus the simulated tests.

**Known limitations.**
- The node stores no checksum of its own, so it cannot detect corruption by itself: it returns
  the checksum of the bytes on disk and the caller compares (Coordinator on read, source node on
  `CopyBlock`). Scrubbing and a `Corrupt` state are G-05 (M6).
- `PutBlock` for an id whose local copy is corrupt answers `AlreadyExists` instead of replacing
  the copy. M6/M7 decide how repair replaces corrupt replicas.
- One write lock serializes every write's fsyncs, which limits node write throughput. Measure in M9.
- No end-to-end test fills a real disk; disk-full is tested with the simulated filesystem and a
  real ENOSPC from `/dev/full`.

## Deliverable
Deliver a runnable single-node executable or host plus automated storage-engine tests.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
