# Failure Model and Recovery Requirements

## 1. Failure assumptions

The system must assume:
- A process can crash at any instruction.
- A host can lose power.
- A network can partition or become highly delayed.
- RPC requests and responses can be lost independently.
- A request can complete while its response is lost.
- Nodes can restart with stale local state.
- Disks can return I/O errors or corrupted data.
- Metadata database connections can fail.
- Clocks can drift.
- Two components can temporarily disagree about node health.

The first release does not claim protection against correlated loss of all replicas, malicious administrators, or catastrophic loss of the entire cluster.

## 2. Failure classes

### Client failure
- Client disconnects during upload.
- Client retries after an uncertain response.
- Client cancels download.

Expected behavior: session remains uncommitted until commit succeeds; retries are idempotent; abandoned sessions expire and are cleaned up.

### Coordinator failure
- Coordinator crashes before upload metadata is created.
- Coordinator crashes after staging but before metadata commit.
- Coordinator crashes after metadata commit but before replying to client.

Expected behavior: durable metadata and idempotency keys allow the client to query/retry; reconciliation resolves staged/orphaned data.

### Storage-node failure
- Node crashes during write.
- Node crashes after flush but before acknowledgement.
- Node becomes unreachable during read.
- Node returns with local data.

Expected behavior: incomplete staged data is not treated as committed; reads may fail over to another healthy replica; returning nodes are reconciled before being trusted.

### Network partition
A node may be unreachable from the coordinator but still running. Do not immediately delete its metadata or assume its data is gone. Avoid conflicting writes and unsafe membership changes.

### Disk failure/corruption
Checksum mismatch marks a replica `Corrupt`. Do not serve it as healthy. Repair from a verified replica if one exists. If no verified replica remains, report data loss explicitly.

### Metadata database failure
The coordinator must fail closed for operations whose correctness depends on metadata. It must not invent object placement or acknowledge commits without durable metadata.

## 3. Recovery mechanisms

- Idempotent RPCs and operation IDs.
- Upload-session expiration.
- Startup reconciliation.
- Periodic replica verification.
- Under-replication repair.
- Bounded retry with backoff and jitter.
- Node drain and graceful shutdown.
- Explicit repair/restore procedures.
- Backups and tested metadata restoration.

## 4. Consistency and durability contract

For v0.2, a single metadata authority serializes object state transitions. For v0.3, replication must satisfy the configured write acknowledgement policy. M8 introduces stronger coordination for metadata leadership.

The implementation must state:
- What an upload success guarantees.
- How many copies are required.
- Whether replicas are on independent failure domains.
- What happens if a node fails immediately after acknowledgement.
- Whether reads are allowed from replicas that have not completed verification.
- What guarantees are lost during a network partition.

Do not use the phrase “strong consistency” without specifying the operations and failure conditions to which it applies.

## 5. Required failure tests

- Kill a node during upload.
- Kill a node after staging but before acknowledgement.
- Kill coordinator after staging but before metadata commit.
- Kill coordinator after metadata commit but before client response.
- Drop the response to a successful idempotent request and retry.
- Partition one node from the coordinator.
- Restart a node with staged temporary files.
- Corrupt bytes on disk and verify detection.
- Make metadata database unavailable.
- Fill a node disk and verify controlled rejection/backpressure.
