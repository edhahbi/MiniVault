# Protocol Specification

## 1. Transport

Use gRPC over HTTP/2 for internal control and data operations initially. The public client API may also use gRPC. A REST facade can be added without changing storage semantics.

All RPCs must support deadlines and cancellation. Production deployments must use TLS and authenticated identities.

## 2. Contract principles

- Use opaque IDs, not filesystem paths, in public contracts.
- Use explicit status enums and stable error codes.
- Keep messages bounded.
- Stream large bodies.
- Include request/operation IDs for correlation and idempotency.
- Never expose internal filesystem paths or secrets.
- Add fields compatibly; do not reuse removed field numbers in Protocol Buffers.

## 3. Logical operations

### Client-to-coordinator
- `CreateUpload`: create or retrieve an upload session.
- `CommitUpload`: request finalization of an upload.
- `GetObject`: retrieve committed object metadata and download route.
- `DeleteObject`: begin logical deletion.
- `GetOperation`: retrieve asynchronous operation state.

### Coordinator-to-node
- `StageObject`: receive object bytes into temporary storage.
- `CommitStagedObject`: promote verified staged bytes to the node's committed local state.
- `ReadObject`: stream object bytes.
- `DeleteReplica`: idempotently delete a local replica.
- `GetReplicaStatus`: inspect local object state and checksum.
- `ListLocalObjects`: reconciliation support.
- `GetNodeHealth`: health and capacity information.

### Node-to-coordinator
- `RegisterNode`.
- `Heartbeat`.
- `ReportCapacity`.
- `ReportLocalState` (if push-based reconciliation is adopted).

## 4. Upload protocol

1. `CreateUpload` carries expected size, optional checksum, metadata, and idempotency key.
2. Coordinator returns upload session ID, object ID, selected targets, expiry, and upload instructions.
3. Client streams bytes to targets. A chunked protocol must include chunk index/offset and support bounded retries.
4. Node writes to a temporary path unique to the upload session.
5. Node verifies final size and checksum.
6. Node acknowledges staged durability only after the documented persistence boundary.
7. Coordinator checks the configured replica acknowledgement policy.
8. Coordinator records object and replicas as committed in a metadata transaction.
9. Client receives a committed result.

The commit point is the successful metadata transaction after required replica acknowledgements. The exact ordering of local node promotion and metadata commit must be documented and recoverable. A reconciliation process must handle crashes between these steps.

## 5. Retry and idempotency

- Mutating client operations require an idempotency key.
- A repeated request with the same key and same payload returns the existing operation/session result.
- Reuse of a key with a different payload returns an explicit conflict.
- Node-side stage, commit, and delete commands must be idempotent.
- Retry policies must use bounded exponential backoff with jitter.
- Do not automatically retry non-idempotent operations.

## 6. Error model

Use stable machine-readable codes, for example:
- `INVALID_ARGUMENT`
- `UNAUTHENTICATED`
- `PERMISSION_DENIED`
- `NOT_FOUND`
- `ALREADY_EXISTS`
- `CONFLICT`
- `RESOURCE_EXHAUSTED`
- `DEADLINE_EXCEEDED`
- `UNAVAILABLE`
- `DATA_CORRUPTION`
- `FAILED_PRECONDITION`
- `INTERNAL`

Error details must not leak credentials, host filesystem paths, or sensitive metadata.

## 7. Versioning

- Version protobuf contracts and public APIs deliberately.
- Add fields compatibly.
- Maintain compatibility tests between supported coordinator and node versions.
- Define minimum/maximum supported protocol versions during M12.
