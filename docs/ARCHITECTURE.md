# System Architecture

Gap IDs (G-nn) point to [`BASELINE.md`](BASELINE.md). Each flow below states what happens
today when a step fails; where that is not acceptable, the gap and its milestone are named.

## 1. Architectural style

One Coordinator process and several storage-node processes
([ADR-0008](decisions/0008-single-coordinator.md)). The Coordinator owns metadata, membership,
placement, background work and the client data path. Storage nodes own block bytes. The
Coordinator may later become a replicated service (M8).

```text
 Browser / CLI ──HTTP (cookie or JWT)──▶ Coordinator ──EF Core──▶ Metadata DB
                                          │    ▲                  (PostgreSQL)
                     TCP VLT1 (PutBlock,  │    │ HTTP register / heartbeat
                     GetBlock, DeleteBlock,│    │ (X-Cluster-Secret)
                     CopyBlock, Ping)     ▼    │
                                  Storage node 1 … n ──TCP CopyBlock──▶ Storage node k
```

## 2. Components

### Clients
- **Web app** (Blazor, served by the Coordinator): cookie authentication; upload, browse,
  download, delete; admin dashboard for the `admin` role.
- **CLI** (`MiniVault.Cli`): JWT authentication over the HTTP API.
- Clients never see node addresses ([ADR-0005](decisions/0005-coordinator-mediated-data-path.md)).

### Coordinator (`MiniVault.Coordinator`)
- **API** — minimal-API endpoints under `/api/*`, ProblemDetails errors, auth and rate limits.
- **Upload and download** — `VaultFileTransferService`, `UploadService`, `FileQueryService`:
  spools uploads, splits blocks, relays blocks to and from nodes.
- **Metadata** — `CoordinatorDbContext` (EF Core). Single source of truth for files,
  directories, blocks, replicas, nodes, uploads, repairs and pending deletions.
- **Placement** — part of `UploadService` and `RepairService`: choose `Healthy` nodes with
  enough free space and no replica of the block, lowest utilization first.
- **Cluster manager** — `NodeRegistry`: registration, heartbeats, `Healthy`/`Suspect`/`Offline`.
- **Background workers** — `NodeMonitorService` (1 s), `RepairBackgroundService` (2 s),
  `CleanupBackgroundService` (30 s). Each runs one bounded scan per tick.
- **Dashboard notifier** — SignalR broadcasts so dashboard pages refresh on change.

### Storage node (`MiniVault.StorageNode`)
- **Block store** — one file per block under a data directory, plus a `temp/` directory for
  in-progress writes. Verifies the SHA-256 of every block before storing it.
- **TCP block server** — serves the `VLT1` protocol with bounded concurrent connections.
- **Heartbeat service** — registers with its stable `NodeId` and its block inventory, then sends
  heartbeats every 2 s.
- A node never decides on its own that a file is committed.

## 3. State ownership

| State | Owner |
|---|---|
| File, directory, block, replica, upload, repair, pending-deletion records | Metadata DB, written only by the Coordinator |
| Block bytes and temporary files | Each storage node |
| Node liveness (`Healthy`/`Suspect`/`Offline`) | Coordinator `NodeRegistry` |
| Repair and deletion work | Coordinator background workers, recorded in metadata |

Clients cannot change metadata except through the API.

## 4. Request flows

### 4.1 Upload

`PUT /api/files/upload?path=/dir/name` with the file as the request body.

1. **Authenticate** the user; validate the path.
2. **Spool** the body to `minivault-upload-<guid>.tmp` in the Coordinator's temp directory,
   computing the whole-file SHA-256 and size. Reject files over `MaxFileSizeBytes`.
3. **Plan** (`UploadService.InitiateAsync`): check the parent directory exists and the name is
   free; require at least `R` `Healthy` nodes; split into blocks; choose `R` distinct nodes per
   block. One transaction inserts the file (`Uploading`), the upload (`Pending`), the blocks and
   one replica per destination (`Copying`).
4. **Transfer**: for each block in order, read it from the spool, compute its SHA-256, and send
   `PutBlock` to each destination in turn. A node answers `Ok` only after verifying the
   checksum and writing the block (see §6 for the persistence boundary).
5. **Commit** (`UploadService.CompleteAsync`): check that every planned replica has an
   acknowledgement with matching checksum and size. One transaction marks every replica
   `Healthy`, the file `Available` and the upload `Completed`. **This transaction is the commit
   point.** Before it, the file appears in directory listings with status `Uploading` but
   cannot be downloaded (`409 files.not-available`).
6. Respond `201 Created` with file metadata, then delete the spool file.

| Failure | Behaviour today | Required |
|---|---|---|
| Client disconnects during spooling | Request cancelled; spool deleted; no metadata written | Same |
| Name exists, or fewer than `R` healthy nodes | `409 uploads.already-exists` / `503 cluster.insufficient-nodes`; nothing written | Same |
| `PutBlock` fails on any destination | `503 uploads.node-write-failed`; file stays `Uploading`, upload `Pending`; blocks already written stay on nodes until stale-upload cleanup (§4.6) | Mark the upload `Failed` and free the name immediately, then clean up (G-02) |
| Coordinator crashes after planning, before commit | Same as above, found by stale-upload cleanup after 30 min | Same, plus G-02 |
| Coordinator crashes after commit, before responding | File is `Available`; a retry gets `409 uploads.already-exists` | Retry with the same idempotency key returns the original result (G-04) |
| Bytes corrupted between client and Coordinator | Not detected; the hash is computed from what arrived | Client may declare size and SHA-256; mismatch rejects the upload (G-21) |

### 4.2 Download

`GET /api/files/{id}/content`.

1. Authenticate; load the file scoped to its owner (another user's file → `404`). A file that is
   not `Available` → `409 files.not-available`.
2. Build the plan: blocks in index order, each with **all** its replicas, ordered so that
   replicas on `Healthy` nodes come first and, among those, `Healthy` replicas come first. Replicas on `Suspect` or `Offline`
   nodes, and `Missing` replicas, stay in the list as a last resort.
3. For each block, try replicas in order: `GetBlock`, verify the block's SHA-256 against
   metadata, write the bytes to the response. On failure or checksum mismatch, try the next
   replica. Reading a replica that is not `Healthy` is safe because its bytes are checked
   against the block checksum.

| Failure | Behaviour today | Required |
|---|---|---|
| Every replica of a block fails **before the first byte is sent** | `503 files.block-unavailable` | Same |
| Every replica of a block fails **after bytes were sent** | Response ends short; status was already `200` | Client can detect it: whole-file SHA-256 exposed and checked (G-15) |
| Replica returns corrupt bytes | Skipped; next replica tried; nothing recorded | Mark the replica `Corrupt` and schedule repair (G-05) |
| Client cancels | Request cancelled; no state change | Same |

### 4.3 Delete

`DELETE /api/files/{id}` ([ADR-0011](decisions/0011-file-deletion-semantics.md)).

1. Authenticate; load the file scoped to its owner (missing or not owned → `404`).
2. Mark the file `Deleting`; commit.
3. Send `DeleteBlock` to every replica. Record a `PendingDeletion` for each one that fails.
4. One transaction removes the file, its blocks and replicas, and inserts the pending deletions.
5. Respond `204`. The cleanup worker retries pending deletions (§4.6).

| Failure | Behaviour today | Required |
|---|---|---|
| A node is unreachable | `PendingDeletion` recorded; retried every 30 s | Same; a decommissioned node's rows can be discarded by an operator (G-18) |
| Coordinator crashes after step 2 | File stays `Deleting` forever; hidden from downloads but blocks remain | A sweep resumes deletion of `Deleting` files (G-03) |
| Repeated `DELETE` | `404 files.not-found` | Decided in M5 (ADR-0011) |

### 4.4 Node registration and heartbeat

1. On start a node scans its data directory (deleting leftover `temp/*.tmp` files) and sends
   `POST /api/cluster/nodes/register` with `NodeId`, host, TCP port, capacity, used bytes and
   the list of block IDs it holds, authenticated by `X-Cluster-Secret`.
2. The Coordinator checks the host against `AllowedNodeHosts` (when set), inserts or updates the
   node as `Healthy`, and for each known replica on that node marks it `Healthy` if the block ID
   is in the list and `Missing` otherwise. It replies with cluster settings.
3. Every 2 s the node sends `POST /api/cluster/nodes/heartbeat`. An unknown node is told to
   register again.

| Failure | Behaviour today | Required |
|---|---|---|
| Wrong secret or disallowed host | `401`; node retries | Same |
| Block ID present but bytes corrupt or truncated | Replica marked `Healthy` anyway | Verify size and checksum before marking `Healthy` (G-06) |
| Blocks on disk with no metadata (orphans) | Ignored forever | Reconcile and delete orphans after a safety window (G-08) |
| Node block-size limit below Coordinator block size | Registration rejected with `400 nodes.block-size-unsupported`; the node retries and is never placed | Same (G-11 closed in M3) |

### 4.5 Failure detection and repair

1. Every second `NodeMonitorService` sets each node's status from the time since its last
   heartbeat: `Healthy` (< 6 s), `Suspect` (6–15 s), `Offline` (> 15 s). `Draining` nodes are
   left alone. Replicas follow: `Suspect` → replicas `Suspected`; `Offline` → `Missing`; back to
   `Healthy` → `Suspected` replicas become `Healthy`. `Copying` replicas are not changed.
2. Every 2 s `RepairService` selects up to 10 blocks of `Available` files with fewer than `R`
   `Healthy` replicas on `Healthy` nodes.
3. For each: skip if a repair is already active; pick the least-utilized healthy source and the
   least-utilized healthy destination without a replica row; record a `RepairOperation`
   (`Copying`); send `CopyBlock` to the source, which pushes the block to the destination with
   `PutBlock`. On `Ok`, add or update the destination replica as `Healthy`.
4. A block with no healthy replica is logged as lost.

| Failure | Behaviour today | Required |
|---|---|---|
| Short network blip (node `Suspect` for a few seconds) | Repair starts at once and creates an extra copy that is never trimmed | Repair only after `Offline`, or trim over-replication (G-07) |
| Node returns after `Offline` | `Healthy` at once; `Missing` replicas stay `Missing` | Reconcile (`Recovering`) before placement and reads (G-07, G-17) |
| `CopyBlock` fails | Operation `Failed`; block picked again on a later scan | Same, with backoff using `RepairRetryDelaySeconds` (G-22) |
| Coordinator crashes during `CopyBlock` | Operation stuck in `Copying`; block never repaired again | Expire stale operations (G-22) |
| No healthy replica left | Logged as lost; not surfaced to users | Report data loss explicitly (M7) |

### 4.6 Cleanup

Every 30 s `CleanupService`:

1. Finds up to 20 uploads `Pending` for more than `StaleUploadMinutes` (30). For each, records a
   `PendingDeletion` per replica and removes the file, blocks, replicas and upload.
2. Sends `DeleteBlock` for the oldest pending deletions; removes the row on `Ok` (a node answers
   `Ok` for a block that is already absent), otherwise increments `Attempts`.

| Failure | Behaviour today | Required |
|---|---|---|
| Node unreachable | Row kept and retried every run, with no backoff or limit | Backoff and operator discard for decommissioned nodes (G-18) |
| Coordinator crash mid-run | Each step is idempotent; the next run continues | Same |

### 4.7 Restart and recovery

- **Storage node restart:** deletes `temp/*.tmp`, rebuilds its block index from the data
  directory, and re-registers (§4.4). Covered by `RestartNode_RecoversPersistedBlocks`.
- **Coordinator restart:** all state is in metadata. Background workers resume on their next
  tick; nodes get `RegistrationRequired` only if their node row is missing. Uploads that were
  in flight are abandoned and cleaned up (§4.1, §4.6). Repairs in flight are stuck (G-22).
- **Metadata database unavailable:** API calls fail with a ProblemDetails `500` (no `code`
  extension yet, G-24); workers log and retry on the next tick. The Coordinator never invents placement or commits without the database.

## 5. Technology

| Concern | Choice |
|---|---|
| Runtime | .NET 11 ([ADR-0009](decisions/0009-runtime-dotnet-11.md)) |
| Public API | ASP.NET Core minimal APIs, JSON, ProblemDetails ([ADR-0004](decisions/0004-rest-api-and-binary-tcp-protocol.md)) |
| Web UI | Blazor Web App (interactive server), SignalR, Chart.js |
| Node protocol | Binary TCP `VLT1` ([`PROTOCOL.md`](PROTOCOL.md)) |
| Metadata | EF Core on PostgreSQL 18 (Npgsql); optimistic concurrency and database constraints ([ADR-0006](decisions/0006-sqlite-now-postgresql-in-m4.md), [ADR-0012](decisions/0012-metadata-concurrency-and-idempotency.md)) |
| Byte storage | Local filesystem, one file per block |
| Auth | JWT bearer (API), cookies (web), cluster shared secret (nodes) |
| Telemetry | Structured `ILogger` logs; Prometheus overlay. OpenTelemetry in M11 (G-13) |
| Deployment | Docker Compose; secrets from `.env` |
| Tests | xUnit v3; in-process cluster fixture. Testcontainers PostgreSQL from M4 |

## 6. Architectural constraints

- No distributed database or consensus library before M8.
- The Coordinator is the data-plane bottleneck by design until M9
  ([ADR-0005](decisions/0005-coordinator-mediated-data-path.md)).
- A heartbeat timeout is suspicion, not proof of failure. Destructive actions (deleting replica
  records or data) never follow from a timeout alone.
- Supported filesystems for the node persistence contract: Linux ext4, xfs and btrfs, which honour fsync on files and directories. Windows and other filesystems are unsupported for production.
- Node persistence boundary: write to `temp/`, fsync the file, rename into place, fsync the
  directory, then answer `Ok` ([ADR-0007](decisions/0007-durability-and-commit-point.md)).
- No unbounded in-memory queues. Background workers process a bounded batch per tick.
- No database transaction is held open while block bytes are transferred.

## 7. Evolution path

- M1: align the specification with the codebase (this pack).
- M2 (done): node persistence contract (fsync), engine tests for restart, corruption and disk full.
- M3: node/Coordinator configuration checks; protocol hardening.
- M4: PostgreSQL, idempotency storage, transition enforcement.
- M5: failed-upload handling, idempotent API, delete sweep, end-to-end integrity.
- M6–M7: corruption handling, reconciliation, safe repair.
- M8: Coordinator leadership and fencing.
- M9–M12: performance, security, observability and operational hardening.
