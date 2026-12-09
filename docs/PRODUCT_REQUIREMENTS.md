# Product Requirements

Gap IDs (G-nn) point to [`BASELINE.md`](BASELINE.md), which tracks requirements MiniVault does
not meet yet.

## 1. Purpose

Provide a network-accessible distributed file-storage service. Users upload, browse, download
and delete files without knowing which storage nodes hold them.

## 2. Primary users

- **End users** who store files through the web app or the CLI.
- **Application developers** who integrate through the HTTP API.
- **Operators and administrators** who deploy the cluster and watch its health and capacity.

## 3. Core capabilities

### User-facing
- Create an account and sign in.
- Create directories and browse a personal directory tree.
- Upload a file as a stream.
- Retrieve file metadata by ID or virtual path.
- Download a file as a stream.
- Delete a file.

### Cluster-facing
- Register and identify storage nodes.
- Track node health and capacity.
- Select eligible nodes for block placement.
- Store block replicas and track their state and checksums.
- Detect unavailable nodes.
- Repair under-replicated blocks.
- Recover node state after restart.

### Operator-facing
- Inspect cluster and node health.
- Inspect block and replica placement.
- View storage capacity and replication status.
- Diagnose failed operations using logs, metrics and traces.
- Follow documented maintenance and recovery procedures.

## 4. File semantics

- A file has a random UUID that is never reused, an owner, a parent directory and a name that is
  unique within that directory.
- A file is split into fixed-size blocks; each block and the whole file have a SHA-256 checksum
  ([ADR-0003](decisions/0003-fixed-size-blocks.md)).
- Files are immutable once `Available`.
- Upload data cannot be downloaded, and the file is not reported `Available`, until the commit
  point is passed
  ([ADR-0007](decisions/0007-durability-and-commit-point.md)).
- A failed or abandoned upload is never visible and is cleaned up after a configured retention
  period. A failed upload must not keep its name reserved (G-02).
- A successful upload response reflects the configured durability policy.
- A download verifies every block checksum before sending it, and the client must be able to
  detect an incomplete or corrupt download (G-15).
- Delete is a logical metadata change followed by asynchronous physical cleanup. The API never
  reports physical deletion as complete unless it is
  ([ADR-0011](decisions/0011-file-deletion-semantics.md)).

## 5. Durability policy

- Replication factor `R` is configurable (`Cluster:ReplicationFactor`, default 2).
- A write is acknowledged only after **every** planned replica of every block has acknowledged
  (all-replicas policy). Quorum acknowledgement may come later, only with an explicit
  consistency and failure analysis.
- The policy in force is visible in configuration and documentation.
- The system never acknowledges a write as durable before the bytes and metadata are durably
  persisted under the documented storage contract. **Today nodes do not fsync, so this holds
  for process crashes but not for power loss (G-01, closed in M2).**

## 6. Non-functional requirements

### Correctness
- No silent data corruption.
- No file is visible as `Available` before the commit point.
- Concurrent operations must not create contradictory metadata states.
- Retrying a mutation with the same idempotency key must not create a second logical file or
  operation (G-04).

### Resource control
- Large files are streamed; a file is never buffered whole in memory. At most one block per
  in-flight transfer is held in memory.
- Upload and download concurrency and per-request buffers are bounded (G-16).
- Queues are bounded and apply backpressure.
- Disk, network and memory limits are configurable.

### Operability
- Every request has a correlation identifier that reaches storage nodes (G-13).
- Logs are structured.
- Key system and storage metrics are exported.
- Start-up validates configuration and required dependencies.
- Shutdown stops accepting new work and drains or aborts in-flight work safely.

### Security
- Production traffic is encrypted (G-10).
- Nodes authenticate to the cluster on every channel (G-09, G-10).
- Users authenticate before accessing their files; another user's file is answered with `404`.
- Authorization is enforced server-side.
- Secrets are never logged or committed to source control.

## 7. Out of scope for v1.0

- POSIX filesystem semantics (links, permission bits, appends, in-place writes).
- Sharing files between users.
- Overwriting a file in place.
- Block storage.
- Multi-region active-active replication.
- Erasure coding.
- Automatic tiering to cloud object stores.
- Public anonymous access.
- Global deduplication.
- Search or indexing of file contents.
- Transactions across several files.

## 8. Success criteria

The system can be deployed as a multi-node cluster, store and retrieve files, maintain the
configured replication factor, survive the failure scenarios in `FAILURE_MODEL.md`, recover
after restart, and give operators enough telemetry and procedures to diagnose incidents.
