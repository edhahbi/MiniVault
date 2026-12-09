# System Architecture

## 1. Architectural style

Use a modular distributed system with separate coordinator and storage-node processes. Keep the initial implementation operationally simple: one logical coordinator and multiple storage nodes. The coordinator may later become a replicated service.

## 2. Logical components

### Client SDK / API
- Provides upload, commit, metadata lookup, download, and delete operations.
- Hides physical node locations.
- Supports streaming and cancellation.
- Carries idempotency keys for retryable mutations.

### Coordinator
- Authenticates client requests.
- Creates and tracks upload sessions.
- Chooses storage nodes for new objects.
- Coordinates writes and commits.
- Resolves object metadata for reads.
- Schedules delete and repair work.
- Does not proxy object bytes by default once a direct node transfer is supported. The first implementation may proxy bytes if that materially simplifies the MVP; document the choice.

### Metadata service
- Persists object records, upload sessions, node records, and replica records.
- Enforces legal state transitions transactionally.
- Provides lookup and placement information.
- PostgreSQL is the initial implementation.

### Storage node
- Owns a local storage root.
- Writes and reads object bytes.
- Computes/verifies checksums.
- Persists local object state.
- Exposes internal RPC endpoints.
- Does not independently declare an object globally committed.

### Placement service
- Selects eligible nodes based on node state, capacity, and failure-domain rules.
- Initially may be a coordinator module.
- Must be deterministic for a given cluster view and policy where practical.

### Cluster manager
- Tracks node registration and liveness.
- Maintains cluster membership view.
- Initially uses coordinator-managed membership and heartbeats.
- Consensus-backed membership/metadata coordination is deferred to M8.

### Background workers
- Clean up abandoned uploads and deleted objects.
- Repair missing replicas.
- Reconcile metadata with node-reported local state.
- Use bounded queues and idempotent work handlers.

## 3. Request flows

### Upload
1. Client requests an upload session with size, checksum (if known), and idempotency key.
2. Coordinator validates request and chooses target nodes.
3. Metadata records the session as `Created`/`Uploading`.
4. Client or coordinator transfers bytes to each target node.
5. Each node writes to a temporary object location, flushes according to the durability contract, verifies size/checksum, and returns a durable-staging acknowledgement.
6. Coordinator verifies the configured acknowledgement policy.
7. Metadata transaction changes the object to `Committed` and records replica states.
8. Client receives success only after the commit point.

If any required step fails, the session remains uncommitted and can be retried or cleaned up.

### Download
1. Client requests an object by ID.
2. Coordinator verifies object is committed and authorized.
3. Coordinator selects a healthy replica.
4. Client receives a stream or a short-lived transfer route.
5. Storage node streams bytes and optionally verifies checksum.
6. Failed reads may retry another healthy replica if the response has not irreversibly committed bytes to the client.

### Delete
1. Coordinator validates authorization and object state.
2. Metadata transaction marks object `Deleting`.
3. Background worker sends idempotent delete commands to known replicas.
4. Replica deletion results are recorded.
5. Metadata becomes `Deleted` when the configured cleanup condition is met.
6. Physical cleanup failures remain observable and retryable.

## 4. State ownership

- Global object state is owned by metadata.
- Local byte/staging state is owned by each storage node.
- Node liveness is owned by cluster management.
- Replication/repair work is coordinated by background workers and recorded in metadata.
- Clients cannot directly mutate metadata.

## 5. Initial technology choices

- Runtime: .NET 10.
- External and internal RPC: ASP.NET Core gRPC.
- Contracts: Protocol Buffers.
- Metadata: PostgreSQL with Npgsql; EF Core may be used for ordinary transactional metadata access.
- Byte storage: local filesystem using streaming APIs; use `RandomAccess` where it provides a measurable benefit.
- Concurrency: bounded `Channel<T>`, cancellation tokens, and explicit per-object/per-node coordination.
- Telemetry: OpenTelemetry.
- Local deployment: Docker Compose.
- Tests: xUnit and Testcontainers.

## 6. Architectural constraints

- Do not use a distributed database or consensus library before M8 unless a documented requirement forces it.
- Do not make the coordinator a mandatory data-plane bottleneck without documenting the throughput and availability trade-off.
- Do not treat a heartbeat timeout as proof of permanent node failure.
- Do not assume filesystem rename or flush semantics are identical on every platform. Document supported filesystems and operating systems.
- Do not use unbounded in-memory queues.
- Do not hold database transactions open while transferring large object bodies.

## 7. Evolution path

- M1–M2: single-process/local engine.
- M3: separate node and coordinator processes.
- M4–M5: metadata and distributed operations.
- M6–M7: replication and repair.
- M8: stronger cluster coordination and consensus.
- M9–M12: performance, security, observability, deployment, and operational hardening.
