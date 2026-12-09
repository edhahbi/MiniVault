# ADR-0011: File deletion removes metadata; physical cleanup is tracked

- **Status:** Accepted (interim; revisit in M5)
- **Date:** 2026-12-09
- **Milestone:** M5

## Context

The original data model keeps a deleted object as a terminal `Deleted` record. MiniVault marks
the file `Deleting`, sends `DeleteBlock` to every replica, records a `PendingDeletion` row for
each replica it could not delete, and then removes the file, block and replica rows.

## Decision

- `DELETE /api/files/{id}` is a **logical** delete. After a `204`, the file is gone from every
  listing and download, and its name is free for reuse in that directory.
- The `204` does **not** mean every replica is physically gone. Replicas that could not be
  deleted are kept as `PendingDeletion` rows and retried by the cleanup worker until the node
  answers `Ok`. `DeleteBlock` is idempotent: a node answers `Ok` when the block is already
  absent.
- No tombstone is kept. UUIDs are random, so a file ID is never reused in practice.

## Open points (decided in M5)

1. Should a tombstone with `DeletedAt` be kept for audit (M10) and idempotent repeat deletes?
   **Interim behaviour:** none; a second `DELETE` returns `404 files.not-found`.
2. A crash between "mark `Deleting`" and "remove rows" leaves the file `Deleting` forever,
   because the cleanup worker does not scan `Deleting` files. M5 must add that sweep.
3. `PendingDeletion` rows for a node that never returns are retried forever. M7 defines when an
   operator may discard them (node decommission).
