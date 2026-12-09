# Data Model and State Machines

This is the logical metadata model, implemented in
`MiniVault.Coordinator/Infrastructure/Persistence/CoordinatorDbContext.cs`. SQL types may change
with the move to PostgreSQL (M4); the semantics may not. Each state machine shows the
**current** transitions (in code today) and the **target** transitions (required by this pack).
A transition in the target but not the current machine is a gap; its ID points to
[`BASELINE.md`](BASELINE.md).

All IDs are random UUIDs. All timestamps are UTC (`DateTimeOffset`) and come from the
injected `TimeProvider`.

## 1. Entities

### User
| Field | Notes |
|---|---|
| `Id` | |
| `Username`, `NormalizedUsername` | max 32; `NormalizedUsername` unique |
| `PasswordHash` | ASP.NET Core Identity password hasher |
| `IsAdmin` | admin role for the dashboard and cluster endpoints |
| `CreatedAt` | |

### DirectoryEntry
| Field | Notes |
|---|---|
| `Id`, `OwnerId` | |
| `ParentDirectoryId` | null only for the owner's root directory |
| `Name` | max 255 |
| `CreatedAt` | |

### FileEntry
| Field | Notes |
|---|---|
| `Id`, `OwnerId`, `ParentDirectoryId` | |
| `Name` | max 255 |
| `Size` | bytes, measured by the Coordinator while spooling |
| `ContentHash` | SHA-256 hex of the whole file; set at commit |
| `Status` | `Uploading`, `Available`, `Deleting`, `Failed` |
| `CreatedAt`, `UpdatedAt` | |
| `Version` | PostgreSQL `xmin` row version; concurrent changes fail the later save (ADR-0012) |

### Block
| Field | Notes |
|---|---|
| `Id`, `FileId` | |
| `Index` | 0-based position in the file |
| `Size` | bytes; ≤ block size; only the last block may be shorter |
| `Checksum` | SHA-256 hex of the block |
| `CreatedAt` | |

### BlockReplica
| Field | Notes |
|---|---|
| `BlockId`, `StorageNodeId` | composite key |
| `State` | `Copying`, `Healthy`, `Suspected`, `Missing` (target adds `Corrupt`, G-05) |
| `VerifiedAt` | last time the replica was confirmed |

### StorageNode
| Field | Notes |
|---|---|
| `Id` | stable; chosen and persisted by the node |
| `Host`, `TcpPort` | advertised TCP endpoint |
| `Status` | `Healthy`, `Suspect`, `Offline`, `Draining` (target adds `Joining`, `Recovering`, G-17) |
| `LastHeartbeatAt`, `RegisteredAt` | `LastHeartbeatAt` is a concurrency token for the monitor (ADR-0012) |
| `CapacityBytes`, `UsedBytes`, `BlockCount` | as last reported; `AvailableBytes` and `Utilization` derived |

### UploadOperation
| Field | Notes |
|---|---|
| `Id`, `FileId` | one upload per file |
| `OwnerId` | the file's owner; added in M4 so keys are unique per owner |
| `IdempotencyKey` | optional, 1–128 visible ASCII characters, unique per owner (G-04, ADR-0012) |
| `RequestHash` | SHA-256 of the normalized path, size and content hash; tells a repeat from a reuse |
| `Status` | `Pending`, `Committing`, `Completed`, `Failed` |
| `Error` | max 1024; safe for clients |
| `CreatedAt`, `CompletedAt` | |

### RepairOperation
| Field | Notes |
|---|---|
| `Id`, `BlockId`, `SourceNodeId`, `DestinationNodeId` | |
| `Status` | `Pending`, `Copying`, `Completed`, `Failed` |
| `Error` | max 1024 |
| `CreatedAt`, `CompletedAt` | |

### PendingDeletion
| Field | Notes |
|---|---|
| `Id`, `BlockId`, `StorageNodeId` | `BlockId` has no foreign key: the block row is usually gone |
| `Attempts`, `LastAttemptAt`, `Error` | |
| `CreatedAt` | |

## 2. Invariants

Status column: ✅ holds today · ⚠️ partly · ❌ not yet.

| # | Invariant | Status |
|---|---|---|
| 1 | A file in `Available` has a `ContentHash`, and every block has a `Checksum` and `Size`. | ✅ |
| 2 | At the commit point, every block of the file has `R` replica acknowledgements on distinct nodes. | ✅ |
| 3 | A replica becomes `Healthy` only after its bytes were verified against the block checksum. | ⚠️ true for upload and repair; registration trusts presence of the ID (G-06) |
| 4 | Nodes that are not `Healthy` are never chosen for new replicas. | ✅ |
| 5 | A heartbeat timeout alone never deletes replica records or block data. | ✅ |
| 6 | Changes to file visibility (`Available`, removal) happen in one transaction. | ✅ |
| 7 | Repeating a request with the same idempotency key produces one logical operation. | ⚠️ upload initiation in the service, including concurrent repeats (M4); not exposed over HTTP until M5 (G-04) |
| 8 | Replica records are not discarded when a node becomes `Offline`. | ✅ |
| 9 | IDs are never reused. | ✅ random UUIDs |
| 10 | Metadata plus node inventories are enough to reconcile after any restart. | ⚠️ G-06, G-07, G-08 |
| 11 | A block never has two replicas on the same node. | ✅ composite key |
| 12 | A name is unique among the files **and** directories of one parent directory. | ⚠️ file–file and dir–dir by unique index; file–dir by application check only |
| 13 | Each owner has exactly one root directory. | ✅ filtered unique index (M4) |
| 14 | Status columns only hold values of their state machine. | ✅ check constraints (M4) |
| 15 | Only the transitions in §3–§7 happen. | ✅ guarded domain methods with private setters; every rejection is unit-tested (M4) |

## 3. File state machine

```text
Current:                              Target:
Uploading -> Available                Uploading -> Available
Uploading -> (removed)  stale cleanup Uploading -> Failed            (G-02)
Available -> Deleting                 Uploading -> Deleting
Uploading -> Deleting                 Available -> Deleting
Deleting  -> (removed)                Failed    -> Deleting          (G-02)
                                      Deleting  -> (removed)         (ADR-0011)
```

- `MarkAvailable` is allowed only from `Uploading`. `MarkDeleting` is allowed from any state
  and is a no-op on `Deleting`. Rejections throw `InvalidStateTransitionException` (M4).
- Commit, delete and cleanup can race on one file. The `xmin` row version makes the later save
  fail; commit then answers from the stored state (`409 uploads.file-not-uploading` if the file
  is being deleted), delete answers `409 files.concurrent-change`, cleanup retries next tick.
- **Target rules:** `Failed` frees the file's name (so the unique index must exclude `Failed`
  rows, or the row is renamed or removed); a `Deleting` file is never downloadable; a
  `Deleting` file left by a crash is resumed by a sweep (G-03). Every other transition is
  rejected with an exception that tests cover (M4).

## 4. Upload state machine

```text
Current:                     Target:
Pending -> Completed         Pending    -> Committing -> Completed
Pending -> (removed)         Pending    -> Failed                     (G-02)
                             Committing -> Failed                     (G-02)
                             Pending    -> (removed) after expiry
```

`CompleteAsync` returns the existing result for an upload that is already `Completed`
(idempotent per upload ID), `409 uploads.failed` for one that is `Failed`, and
`409 uploads.file-not-uploading` when its file is no longer `Uploading`. `MarkCompleted` is
allowed only from `Pending` (M4).

## 5. Replica state machine

```text
Current:                                   Target adds:
Copying   -> Healthy     commit / repair   Healthy   -> Corrupt     checksum mismatch  (G-05)
Healthy   -> Suspected   node Suspect      Corrupt   -> (removed)   via PendingDeletion
Suspected -> Healthy     node Healthy      Missing   -> Healthy     only after verified reconciliation (G-06, G-07)
Healthy   -> Missing     node Offline      Copying   -> (removed)   upload failed (G-02)
Suspected -> Missing     node Offline
Missing   -> Healthy     re-registration with the block ID present
(any)     -> (removed)   file deleted or stale upload removed
```

`Copying` replicas are never changed by node status changes or by registration: only the
upload commit or the repair that owns them makes them `Healthy`. Since M4 the methods reject
`Copying → Suspected`, `Copying → Missing` and `Missing → Suspected`; before M4,
`Missing → Suspected` was possible and the next heartbeat then marked a replica `Healthy` whose
node did not hold the block. Repair never targets a node that
already has a replica row for the block, in any state, so a `Missing` row also blocks that node
from receiving a fresh copy.

## 6. Node state machine

```text
Current:                               Target:
(new)   -> Healthy    registration     (new)      -> Joining -> Healthy        (G-17)
Healthy <-> Suspect   heartbeat age    Healthy   <-> Suspect
Suspect -> Offline                     Suspect    -> Offline
Offline -> Healthy    heartbeat        Offline    -> Recovering -> Healthy     after reconciliation (G-07)
Draining (never entered)               Healthy    -> Draining -> Offline       operator action (G-17)
```

Only heartbeats and registration make a node `Healthy`. The monitor moves a node one step per
scan, `Healthy → Suspect → Offline`; `Healthy → Offline` and `Offline → Suspect` are rejected
(M4). If a heartbeat lands after the monitor read the node, the monitor's save fails on the
`LastHeartbeatAt` token and the node is re-evaluated on the next scan.

Thresholds: `Suspect` after `SuspectAfterSeconds` (6), `Offline` after `OfflineAfterSeconds`
(15), with heartbeats every `HeartbeatIntervalSeconds` (2). Start-up validation requires
heartbeat interval < suspect < offline.

## 7. Repair state machine

```text
Pending -> Copying -> Completed
                   -> Failed
```

Operations are created `Pending` and moved to `Copying` before the copy starts. `Completed`
and `Failed` are reachable only from `Copying` (M4). Target: an operation in `Copying` older than
a timeout is marked `Failed` so the block can be retried (G-22).

## 8. Indexes and constraints

| Table | Constraint or index |
|---|---|
| Users | unique `NormalizedUsername` |
| DirectoryEntries | unique `(OwnerId, ParentDirectoryId, Name)`; unique `OwnerId` where `ParentDirectoryId IS NULL` (one root per owner; plain unique indexes treat NULLs as distinct); parent `Restrict` delete |
| Files | unique `(OwnerId, ParentDirectoryId, Name)`; index `(Status, CreatedAt)`; check `Status`; row version `xmin` |
| Blocks | unique `(FileId, Index)`; cascade from file |
| BlockReplicas | key `(BlockId, StorageNodeId)`; check `State`; cascade from block and node |
| StorageNodes | check `Status`; concurrency token `LastHeartbeatAt` |
| UploadOperations | unique `FileId`; unique `(OwnerId, IdempotencyKey)` where the key is not NULL; index `(Status, CreatedAt)`; check `Status`; cascade from file and owner |
| RepairOperations | index `(BlockId, Status)`; check `Status` |
| PendingDeletions | unique `(BlockId, StorageNodeId)`; index `StorageNodeId` |

Check constraints list the enum names, which are stored as strings. Migrations:
`InitialCreate` (pre-M4 model on PostgreSQL) and `MetadataConstraints` (M4). The M4 migration
fills `UploadOperations.OwnerId` from the file and removes duplicate pending deletions,
keeping the oldest, before it creates the new constraints.
