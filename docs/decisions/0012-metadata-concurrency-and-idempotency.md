# ADR-0012: Metadata concurrency control and idempotency keys

- **Status:** Accepted
- **Date:** 2026-12-09
- **Milestone:** M4

## Context

On PostgreSQL several Coordinator code paths can change the same rows at once: an upload commit,
a file delete and stale-upload cleanup all change a file; heartbeats and the node monitor change
a node; repair adds replicas and updates node usage. With last-write-wins saves, a commit could
make a file `Available` after a delete had marked it `Deleting`, and the monitor could mark a node
`Suspect` on a heartbeat time it read just before a new heartbeat landed.

Clients also need to retry upload initiation safely (G-04). PROTOCOL §6 defines the target: same
key and same request return the original result; same key and a different request are a conflict.

## Decision

1. **Status changes go through guarded domain methods.** Status setters are private; every
   transition not in DATA_MODEL §3–§7 throws `InvalidStateTransitionException`. Callers that
   apply a node-wide change (monitor, registration) select only the replicas the change applies to.
2. **Optimistic concurrency, not locks.**
   - `Files` carry PostgreSQL's `xmin` row version. Commit, delete and cleanup fail with a
     concurrency conflict when the file changed since they read it, then answer from what is
     stored: commit returns the committed file or `409 uploads.file-not-uploading`; delete returns
     `409 files.concurrent-change`; cleanup and the monitor skip and retry on their next tick.
   - `StorageNodes.LastHeartbeatAt` is a concurrency token, because the monitor decides from it.
     A full row version on nodes is not used: repair's usage update would then conflict with every
     heartbeat. Repair counts a copy with an atomic `UPDATE … SET "UsedBytes" = "UsedBytes" + n`.
3. **Uniqueness races are settled by the database.** The unique index on
   `(OwnerId, ParentDirectoryId, Name)` decides concurrent uploads to one name (losers get the
   normal `409 uploads.already-exists`), and the composite key decides duplicate replicas.
4. **Idempotency keys live on `UploadOperations`**, with a SHA-256 of the normalized request
   (path, size, content hash) and a unique index on `(OwnerId, IdempotencyKey)`. A key is
   1–128 visible ASCII characters. A repeat returns the original plan; a different request is
   `409 idempotency.conflict`. When concurrent requests race, the database index picks one and
   the others replay it. The key lives as long as the upload record: once the file is deleted or
   the stale upload is cleaned up, the key can be used again.
5. **M4 stops at the service.** `UploadService.InitiateAsync` takes the key; the HTTP
   `Idempotency-Key` header and its use on `PUT /api/files/upload` are M5.

## Consequences

- Each conflict path above has a test against real PostgreSQL.
- Expected races now get `409` instead of an unhandled `500`.
- A key that outlives its upload record is not remembered. M5 decides whether keys need their
  own retention (for example 24 hours) once the HTTP API exposes them.

## Alternatives considered

- **Pessimistic locks (`SELECT … FOR UPDATE`).** Rejected: commit and delete hold the row while
  talking to nodes, so locks would block across network calls.
- **A separate idempotency table.** Deferred to M5. Only upload initiation takes keys today, and
  the upload row already has the needed lifetime.
