# Protocol Specification

MiniVault has three channels ([ADR-0004](decisions/0004-rest-api-and-binary-tcp-protocol.md)):

| Channel | Between | Transport | Auth |
|---|---|---|---|
| Public API | browser / CLI ↔ Coordinator | HTTP, JSON | cookie (web app) or JWT bearer (API) |
| Node control plane | node → Coordinator | HTTP, JSON | `X-Cluster-Secret` header + host allow-list |
| Block transfer | Coordinator → node, node → node | TCP, binary `VLT1` | shared secret on `DeleteBlock` and `CopyBlock` only (G-09) |

Shared DTOs and enums live in `MiniVault.Protocol/Contracts`; TCP messages in
`MiniVault.Protocol/Messages` and `MiniVault.Protocol/Tcp`. Gap IDs refer to
[`BASELINE.md`](BASELINE.md).

## 1. Contract principles

- Contracts use UUIDs and virtual vault paths. Node-local filesystem paths, secrets and stack
  traces never appear in any response or error ([ADR-0002](decisions/0002-files-and-directories-namespace.md)).
- Node hosts and ports are internal and must not be returned to clients (G-23).
- Every error has a stable machine-readable code.
- Messages are bounded: request bodies, names (255), usernames (32), error text (1024),
  TCP payloads (`MaxPayloadBytes`, 8 MiB).
- Large bodies are streamed over HTTP; over TCP, one frame carries at most one block.
- Every call has a timeout and honours cancellation.
- Contracts change compatibly: new JSON fields are optional; TCP command and result-code values
  are never reused.

## 2. Public HTTP API

All routes except auth and health require an authenticated user. Every query on files and
directories is scoped to the caller; another user's item is answered with `404`.

| Method and route | Purpose | Success |
|---|---|---|
| `POST /api/auth/register` · `POST /api/auth/login` | create account / get JWT (rate-limited) | `201` / `200` |
| `GET /api/auth/me` | current user | `200` |
| `POST /api/directories` | create directory by path | `201` |
| `GET /api/directories/by-path?path=` | directory metadata | `200` |
| `GET /api/directories/{id}/children` | list files and subdirectories, with file status | `200` |
| `GET /api/files/by-path?path=` · `GET /api/files/{id}` | file metadata | `200` |
| `PUT /api/files/upload?path=` | stream-upload a file (body = content) | `201` |
| `GET /api/files/{id}/content` | stream-download a file | `200` |
| `DELETE /api/files/{id}` | logical delete ([ADR-0011](decisions/0011-file-deletion-semantics.md)) | `204` |
| `GET /api/files/{id}/download-plan` | block and replica plan (internal; G-23) | `200` |
| `POST /api/files/upload/initiate` · `POST /api/files/upload/{id}/complete` | two-phase upload used internally by the streaming upload (G-23) | `201` / `200` |
| `GET /api/cluster/summary` | capacity summary for any user | `200` |
| `GET /api/cluster/{status,nodes,metrics,repairs,under-replicated}` | admin only | `200` |
| `GET /health/live` | liveness, anonymous | `200` |
| `GET /health/ready` | aggregate cluster state in the body; requires `X-MiniVault-Monitoring-Token` when one is configured | `200` (`401` on a bad token) |

The web app also uses cookie routes `POST /auth/login`, `/auth/register`, `/auth/logout`.

### Errors

Errors are ProblemDetails (RFC 9457) with a `code` extension:

- **general codes:** `validation-failed` (400), `unauthorized` (401), `not-found` (404),
  `internal-error` (500);
- **domain codes** `<area>.<reason>`, for example `files.not-found` (404),
  `files.not-available` (409), `files.block-unavailable` (503), `uploads.already-exists` (409),
  `uploads.file-too-large`, `uploads.node-write-failed` (503), `uploads.failed` (409),
  `uploads.file-not-uploading` (409, completing an upload whose file is being deleted),
  `files.concurrent-change` (409, a delete raced a commit; retry),
  `cluster.insufficient-nodes` (503), `cluster.insufficient-capacity`, `directories.not-found`,
  `auth.invalid-credentials`, `auth.username-taken`.

The full list is the set of codes in `MiniVault.Coordinator`; a code, once published, is never
reused with a different meaning. The original pack's upper-case gRPC-style codes are not used.

## 3. Node control plane (HTTP)

| Route | Body | Response |
|---|---|---|
| `POST /api/cluster/nodes/register` | `NodeId`, `Host`, `TcpPort`, `CapacityBytes`, `UsedBytes`, `BlockIds[]`, `MaxBlockSizeBytes` | `ReplicationFactor`, `BlockSizeBytes`, heartbeat interval, suspect and offline thresholds |
| `POST /api/cluster/nodes/heartbeat` | `NodeId`, `Host`, `TcpPort`, `Timestamp`, `CapacityBytes`, `UsedBytes`, `BlockCount` | `Accepted`, `ServerTime`, `RegistrationRequired` |

Both require `X-Cluster-Secret` (else `401`). Registration is rejected with
`400 nodes.block-size-unsupported` when `MaxBlockSizeBytes` is below the cluster's
`BlockSizeBytes`; the node keeps retrying and never heartbeats, so it is never used for placement.
The node sends `Node:MaxBlockSizeBytes`. Other registration errors: `400 nodes.invalid-id`,
`400 nodes.invalid-endpoint`. Behaviour is in
[`ARCHITECTURE.md` §4.4](ARCHITECTURE.md).

## 4. Block transfer protocol (TCP, `VLT1`)

### Frame

```text
offset size  field
0      4     magic "VLT1" (ASCII)
4      1     version = 1
5      1     command
6      16    request id (UUID, .NET Guid byte order)
22     4     payload length, unsigned big-endian
26     n     payload
```

A frame with a bad magic, unknown version, truncated header or payload, or a payload larger than
`MaxPayloadBytes` is rejected before the payload is allocated. Several frames may be sent on one
connection.

### Field encoding

Integers are big-endian. UUIDs are 16 bytes in .NET `Guid` byte order. Strings are an `int32`
length followed by UTF-8 bytes. A trailing `bytes` field takes the rest of the payload.

### Commands

| Code | Command | Request payload | Success response data |
|---|---|---|---|
| 1 | `PutBlock` | `BlockId`, `int64 Size`, `string Checksum`, `bytes Data` | — |
| 2 | `GetBlock` | `BlockId` | `int64 Size`, `string Checksum`, `bytes Data` |
| 3 | `DeleteBlock` | `BlockId`, `string ClusterSecret` | — |
| 4 | `CopyBlock` | `BlockId`, `string DestinationHost`, `int32 DestinationPort`, `string Checksum`, `string ClusterSecret` | — |
| 5 | `Ping` | empty | — |
| 6 | `Response` | `byte ResultCode`, `string Message`, `bytes Data` | (the response frame itself) |

Each request gets exactly one `Response` frame with the same request id.

### Result codes

| Code | Name | Meaning |
|---|---|---|
| 0 | `Ok` | done; for `DeleteBlock`, also when the block was already absent |
| 1 | `NotFound` | block not on this node |
| 2 | `AlreadyExists` | a **different** block with this id exists (same bytes → `Ok`) |
| 3 | `ChecksumMismatch` | payload does not match the checksum, or the checksum is malformed |
| 4 | `InvalidRequest` | malformed frame or payload, or block larger than `MaxBlockSizeBytes` |
| 5 | `InsufficientSpace` | node is full |
| 6 | `InternalError` | unexpected failure; message is safe for logs |
| 7 | `Unauthorized` | wrong cluster secret |

### Semantics

- **`PutBlock`** is idempotent: storing the same id with the same bytes again answers `Ok`. The
  node verifies the checksum before writing and answers `Ok` only after the persistence
  boundary in [ADR-0007](decisions/0007-durability-and-commit-point.md): block fsynced, renamed,
  directory fsynced. A full disk answers `InsufficientSpace`; any other local I/O failure answers
  `InternalError` with the fixed message "Storage I/O error.", never a path.
- **`GetBlock`** returns the stored bytes and their checksum, computed on read. The caller
  verifies them against metadata.
- **`DeleteBlock`** is idempotent.
- **`CopyBlock`** asks the source node to read the block, check it against the `Checksum` sent
  by the Coordinator (`ChecksumMismatch` if its copy is corrupt), and `PutBlock` it to the
  destination. The source answers with the destination's result. It is idempotent because `PutBlock` is.
- Timeouts: connect 5 s, operation 60 s, plus the caller's cancellation token.

## 5. Upload protocol and commit point

1. Client streams the file to `PUT /api/files/upload?path=`.
2. Coordinator spools and hashes it, then plans blocks and destinations in one transaction.
3. Coordinator sends `PutBlock` to each destination of each block.
4. Coordinator verifies an acknowledgement exists for every planned replica.
5. **Commit point:** one transaction marks replicas `Healthy`, the file `Available` and the upload
   `Completed` ([ADR-0007](decisions/0007-durability-and-commit-point.md)).
6. Client receives `201` with file metadata.

Node-side promotion (rename) happens before the node's `Ok`, so there is no separate "commit
staged block" step: a block on a node without a committed file is an orphan, removed by
stale-upload cleanup if metadata knows it, or by reconciliation (G-08) if not.

## 6. Retry and idempotency

| Operation | Idempotent today | Target |
|---|---|---|
| `PutBlock`, `DeleteBlock`, `CopyBlock` | yes | same |
| `POST /upload/{id}/complete` | yes, per upload id | same |
| `PUT /api/files/upload` | no: a retry after a lost response gets `409 uploads.already-exists` | `Idempotency-Key` header; same key + same request → original result; same key + different request → `409 idempotency.conflict` (G-04, M5). The storage and service behaviour exist since M4 (ADR-0012): keys of 1–128 visible ASCII characters, else `400 idempotency.invalid-key` |
| `DELETE /api/files/{id}` | no: a retry gets `404` | decided in M5 (ADR-0011) |
| `POST /api/directories` | no: a retry gets `409 directories.already-exists` | `Idempotency-Key` (M5) |

Retries inside the Coordinator (download failover across replicas, cleanup and repair loops)
are bounded per request or per tick. Target (M7): exponential backoff with jitter for repair
and pending deletions (G-18, G-22). Non-idempotent operations are never retried automatically.

## 7. Versioning

- TCP: the version byte is `1`. A node rejects any other version with `InvalidRequest`. A new
  incompatible frame layout uses version `2`; supported version ranges are defined in M12.
- HTTP: unversioned today; breaking changes require a versioned route group, decided when the
  first breaking change is proposed.
- Coordinator and node must be the same release until M12 defines compatibility tests.
