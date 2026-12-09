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
| `LastHeartbeatAt`, `RegisteredAt` | |
| `CapacityBytes`, `UsedBytes`, `BlockCount` | as last reported; `AvailableBytes` and `Utilization` derived |

### UploadOperation
| Field | Notes |
|---|---|
| `Id`, `FileId` | |
| `Status` | `Pending`, `Committing`, `Completed`, `Failed` |
| `Error` | max 1024; safe for clients |
| `CreatedAt`, `CompletedAt` | |

Target (G-04): add `IdempotencyKey` and a hash of the request, unique per owner.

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
| 7 | Repeating a request with the same idempotency key produces one logical operation. | ❌ G-04 |
| 8 | Replica records are not discarded when a node becomes `Offline`. | ✅ |
| 9 | IDs are never reused. | ✅ random UUIDs |
| 10 | Metadata plus node inventories are enough to reconcile after any restart. | ⚠️ G-06, G-07, G-08 |
| 11 | A block never has two replicas on the same node. | ✅ composite key |
| 12 | A name is unique among the files **and** directories of one parent directory. | ⚠️ file–file and dir–dir by unique index; file–dir by application check only |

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
  and is a no-op on `Deleting`.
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
(idempotent per upload ID) and `409 uploads.failed` for one that is `Failed`.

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

`Copying` replicas are never changed by node status changes. Repair never targets a node that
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

Thresholds: `Suspect` after `SuspectAfterSeconds` (6), `Offline` after `OfflineAfterSeconds`
(15), with heartbeats every `HeartbeatIntervalSeconds` (2). Start-up validation requires
heartbeat interval < suspect < offline.

## 7. Repair state machine

```text
Pending -> Copying -> Completed
                   -> Failed
```

Today operations are created directly in `Copying`. Target: an operation in `Copying` older than
a timeout is marked `Failed` so the block can be retried (G-22).

## 8. Indexes and constraints

| Table | Constraint or index |
|---|---|
| Users | unique `NormalizedUsername` |
| DirectoryEntries | unique `(OwnerId, ParentDirectoryId, Name)`; parent `Restrict` delete |
| Files | unique `(OwnerId, ParentDirectoryId, Name)`; status stored as string |
| Blocks | unique `(FileId, Index)`; cascade from file |
| BlockReplicas | key `(BlockId, StorageNodeId)`; cascade from block and node |
| UploadOperations | index `FileId`; cascade from file |
| RepairOperations | index `(BlockId, Status)` |
| PendingDeletions | index `StorageNodeId`, index `BlockId` |

**Target additions (M4):**
- unique `(OwnerId, IdempotencyKey)` on upload operations (G-04);
- unique `(BlockId, StorageNodeId)` on pending deletions (today only stale-upload cleanup checks
  for duplicates);
- one root directory per owner (`ParentDirectoryId` null), enforced by a filtered unique index;
  SQLite and PostgreSQL treat nulls as distinct in plain unique indexes;
- check constraints on status columns;
- an index on `(Status, CreatedAt)` for files and uploads to serve cleanup scans.
