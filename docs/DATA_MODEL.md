# Data Model and State Machines

This document defines the logical metadata model. Exact SQL types and EF Core mappings may evolve, but semantics must remain stable.

## 1. Entities

### Object
- `ObjectId`: globally unique opaque identifier.
- `SizeBytes`: non-negative declared/verified size.
- `ChecksumAlgorithm`: e.g. `SHA256`.
- `Checksum`: digest of the complete object.
- `State`: `Uploading`, `Committed`, `Deleting`, `Deleted`, `Failed`.
- `CreatedAt`, `CommittedAt`, `DeletedAt`.
- `ContentType`: optional untrusted client-supplied metadata.
- `Metadata`: optional bounded key/value metadata.

### UploadSession
- `UploadSessionId`.
- `ObjectId`.
- `IdempotencyKey`.
- `ExpectedSizeBytes`.
- `ExpectedChecksum`.
- `State`.
- `ExpiresAt`.
- `CreatedAt`, `UpdatedAt`.

### StorageNode
- `NodeId`.
- `Endpoint`.
- `State`: `Joining`, `Healthy`, `Suspected`, `Unavailable`, `Recovering`, `Draining`.
- `CapacityBytes`, `UsedBytes`, `AvailableBytes`.
- `LastHeartbeatAt`.
- `SoftwareVersion`.
- `FailureDomain` (optional, e.g. host/rack/zone).

### ObjectReplica
- `ObjectId`.
- `NodeId`.
- `ReplicaState`: `Planned`, `Staging`, `Healthy`, `Missing`, `Corrupt`, `Deleting`, `Deleted`.
- `SizeBytes`.
- `Checksum`.
- `LastVerifiedAt`.
- `UpdatedAt`.

### Operation
- `OperationId`.
- `OperationType`: upload, delete, repair, reconcile.
- `IdempotencyKey`.
- `State`: pending, running, succeeded, failed, retryable.
- `AttemptCount`.
- `LastErrorCode` (safe, bounded).
- `CreatedAt`, `UpdatedAt`.

## 2. Invariants

1. An object in `Committed` state has verified size and checksum metadata.
2. A committed object has at least the number of healthy replicas required by its commit policy.
3. A replica is `Healthy` only after the node has verified the stored bytes.
4. A node marked `Unavailable` is not selected for new writes or reads.
5. A node timeout alone does not authorize destructive data removal.
6. Metadata mutations that affect object visibility are transactional.
7. Repeated commands with the same idempotency key produce one logical operation.
8. Replica records are not silently discarded when a node becomes unavailable.
9. Object IDs are never reused.
10. The metadata model records enough information to reconcile local node state after coordinator or node restart.

## 3. Object state transitions

```text
Uploading -> Committed
Uploading -> Failed
Uploading -> Deleting
Committed -> Deleting
Deleting -> Deleted
Failed -> Deleting
```

Illegal transitions must be rejected. `Deleted` is terminal in the first version.

## 4. Replica state transitions

```text
Planned -> Staging -> Healthy
Staging -> Missing
Staging -> Corrupt
Healthy -> Missing
Healthy -> Corrupt
Healthy -> Deleting -> Deleted
Missing -> Staging
Corrupt -> Deleting
```

## 5. Node state transitions

```text
Joining -> Healthy
Healthy -> Suspected -> Unavailable
Suspected -> Healthy
Unavailable -> Recovering -> Healthy
Healthy -> Draining -> Unavailable
```

A node may return from `Suspected` to `Healthy` if heartbeats resume. Recovery from `Unavailable` requires reconciliation before it is eligible for normal placement.

## 6. Indexes and constraints

Recommended:
- Unique `ObjectId`.
- Unique `(ClientScope, IdempotencyKey)` for operations/sessions.
- Unique `(ObjectId, NodeId)` for replica records.
- Index object state and creation time for cleanup scans.
- Index node state and heartbeat time.
- Index replica state for repair scheduling.

Use database constraints where possible, not only application validation.
