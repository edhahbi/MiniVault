# Implementation Baseline and Gap Register

**As of:** 2026-12-09, Milestone 04 (all 143 automated tests passing).

This file records what MiniVault implements today against this specification pack
([ADR-0001](decisions/0001-specs-describe-existing-minivault.md)). Each requirement that is not
met is listed as a gap with the milestone that closes it. A milestone is not complete while one
of its gaps is open.

## 1. Existing system

| Area | Implementation |
|---|---|
| Processes | `MiniVault.Coordinator` (ASP.NET Core API, Blazor web app and admin dashboard, background workers), `MiniVault.StorageNode` (TCP block server), `MiniVault.Cli` (interactive client) |
| Shared contracts | `MiniVault.Protocol`: HTTP DTOs, enums, TCP framing and messages, `BlockLayout`, SHA-256 helpers |
| Metadata | EF Core on PostgreSQL 18 (Npgsql); migrations `InitialCreate` and `MetadataConstraints`; guarded state machines, check constraints, optimistic concurrency (ADR-0012) |
| Namespace | Per-user directory tree; files addressed by UUID or virtual path |
| Storage unit | 4 MiB blocks, SHA-256 per block and per file |
| Replication | `R = 2` on distinct healthy nodes; all-replicas acknowledgement |
| Data path | Client ↔ Coordinator over HTTP; Coordinator ↔ node and node ↔ node over binary TCP |
| Membership | Node registration and 2 s heartbeats over HTTP with a shared secret; `Healthy` → `Suspect` (6 s) → `Offline` (15 s) |
| Repair | Background worker copies under-replicated blocks node to node (`CopyBlock`), at most 2 concurrent |
| Cleanup | Stale uploads (`Pending` > 30 min) and pending replica deletions retried every 30 s |
| Security | Accounts, password hashing, JWT (API) and cookie (web) auth, admin role, owner-scoped queries, rate-limited login and registration, node host allow-list |
| Operations | `/health/live`, `/health/ready` (token protected), admin dashboard with SignalR, Prometheus/Grafana/blackbox overlay, Docker Compose with `.env` secrets |
| Tests | 97 unit (including 27 storage-engine, 4 transfer-client and 16 state-machine tests), 45 integration (in-process Coordinator + 3 nodes, and 14 schema/constraint/concurrency tests directly on PostgreSQL), 1 cluster test (node stop → repair → download). Integration and cluster tests need Docker (Testcontainers PostgreSQL) |

## 2. Milestone status

| Milestone | Status | Notes |
|---|---|---|
| M1 Foundation | This change | Pack aligned with the codebase; ADR-0001 to ADR-0011 |
| M2 Single-node engine | Done | fsync before acknowledgement (G-01 closed), storage I/O behind `IBlockFileSystem`, disk-full and I/O errors returned as results, engine tests including simulated power loss; one block in memory per operation (ADR-0003) |
| M3 Nodes and networking | Done | Separate processes, registration with block-size check (G-11 closed), heartbeats, deadline and shutdown tests, Compose cluster verified with three real node processes; protocol is TCP, not gRPC (ADR-0004) |
| M4 Metadata management | Done | PostgreSQL only (G-12 closed), M4 constraints and indexes, guarded transitions with tests, optimistic concurrency, idempotency keys stored and enforced in the service (G-04 storage part), restart and database-outage tests |
| M5 Distributed operations | Partial | Upload, download, delete work end to end; G-02, G-03, G-04, G-15, G-19, G-21, G-23, G-24 open |
| M6 Replication | Mostly done | R=2 distinct nodes, failover reads, repair; G-05 open |
| M7 Failure detection and recovery | Partial | Suspect/Offline detection, repair; G-06, G-07, G-08, G-17, G-18, G-22 open |
| M8 Membership and consensus | Not started | ADR-0008 |
| M9 Performance | Not started | G-16 open |
| M10 Security | Partial (built early) | ADR-0010; G-09, G-10 open; rate limiting covers login and registration only; no TLS, no audit events |
| M11 Observability | Partial (built early) | Health checks, dashboard, Prometheus overlay; G-13 open |
| M12 Production readiness | Not started | |

## 3. Gap register

| ID | Gap | Requirement source | Milestone |
|---|---|---|---|
| G-01 | ~~Nodes acknowledge `PutBlock` without fsyncing the block file or its directory~~ **Closed in M2:** block and directory are fsynced before `Ok` | PRODUCT_REQUIREMENTS §5, ADR-0007 | M2 ✅ |
| G-02 | A failed upload is never marked `Failed`: the file stays `Uploading` and keeps its name reserved until stale-upload cleanup (≥ 30 min), so an immediate retry gets `409 uploads.already-exists`. `UploadStatus.Committing`, `UploadStatus.Failed` and `FileStatus.Failed` are never set | DATA_MODEL §3 | M5 |
| G-03 | A Coordinator crash between "mark `Deleting`" and "remove rows" leaves the file `Deleting` forever; no worker sweeps it | ADR-0011 | M5 |
| G-04 | Mutating client requests carry no idempotency key; a retried upload after a lost response creates a name conflict instead of returning the original result. **M4 done:** keys stored per owner and enforced by `UploadService.InitiateAsync` (ADR-0012); the HTTP header is still missing | PROTOCOL §6 | M4 ✅ (storage), M5 (API) |
| G-05 | A checksum mismatch on read is skipped over but not recorded: there is no `Corrupt` replica state and no periodic verification (scrub) | FAILURE_MODEL §2 | M6 |
| G-06 | On registration a node's replicas are marked `Healthy` because the block ID is present on disk, without verifying size or checksum | DATA_MODEL invariant 3 | M7 |
| G-07 | Repair counts only replicas on `Healthy` nodes, so it starts copying as soon as a node is `Suspect` (6 s without heartbeat). An `Offline` node that resumes heartbeats becomes `Healthy` and eligible for placement immediately; its replicas marked `Missing` stay `Missing` even if the data is intact; the extra copies repair made are never trimmed | DATA_MODEL §5, ARCHITECTURE §6 | M7 |
| G-08 | Blocks on a node with no metadata record (orphans from crashes) are never garbage-collected | FAILURE_MODEL §2 | M7 |
| G-09 | TCP `PutBlock`, `GetBlock` and `Ping` are unauthenticated | PRODUCT_REQUIREMENTS §6, ADR-0004 | M10 |
| G-10 | Nodes share one cluster secret; there is no per-node identity and no TLS on HTTP or TCP | M10 scope | M10 |
| G-11 | ~~The Coordinator's `Cluster:BlockSizeBytes` is not checked against each node's `Node:MaxBlockSizeBytes`~~ **Closed in M3:** registration is rejected with `nodes.block-size-unsupported` | ADR-0003 | M3 ✅ |
| G-12 | ~~Metadata is in SQLite; PostgreSQL is required from M4~~ **Closed in M4:** PostgreSQL is the only store | ADR-0006 | M4 ✅ |
| G-13 | No OpenTelemetry traces or metrics; no correlation ID carried from Coordinator to nodes | M11 scope | M11 |
| G-14 | Nothing prevents two Coordinators from running against one metadata store | ADR-0008 | M8 |
| G-15 | Downloads verify each block but not the whole-file SHA-256, and a replica failure after the first byte is sent truncates the response with no error the client can detect other than a short body | PRODUCT_REQUIREMENTS §4 | M5 |
| G-16 | Concurrent uploads are not limited; each may spool up to `MaxFileSizeBytes` (10 GiB) to Coordinator disk | PRODUCT_REQUIREMENTS §6 (resource control) | M9 |
| G-17 | Node states have no `Joining` or `Recovering`; `Draining` exists but nothing can set it | DATA_MODEL §5 | M7 |
| G-18 | `PendingDeletion` rows for a node that never returns are retried forever | ADR-0011 | M7 |
| G-19 | No operation-status API; uploads are synchronous, so it may not be needed. M5 decides | PROTOCOL §3 | M5 |
| G-20 | No test for most required failure scenarios (see FAILURE_MODEL §5) | FAILURE_MODEL §5 | per scenario |
| G-21 | `PUT /api/files/upload` accepts no client-declared size or checksum, so corruption between client and Coordinator is not detected end to end | PROTOCOL §4 | M5 |
| G-22 | A Coordinator crash during `CopyBlock` leaves the `RepairOperation` in `Copying`; the scan skips blocks with an active operation, so that block is never repaired again. `Cluster:RepairRetryDelaySeconds` is defined but unused | FAILURE_MODEL §2 | M7 |
| G-23 | `GET /api/files/{id}/download-plan` and `POST /api/files/upload/initiate` return node hosts and TCP ports to clients, although clients never need them ([ADR-0005](decisions/0005-coordinator-mediated-data-path.md)) | PRODUCT_REQUIREMENTS §3, PROTOCOL §2 | M5 |
| G-24 | Unhandled exceptions (for example, the metadata database is down) return a ProblemDetails `500` without the `code` extension every other error carries | PROTOCOL §2 | M5 |
| G-25 | ~~A read that raced a write could evict the newly written block from the node's index, dropping it from `UsedBytes` and from the inventory sent at registration~~ **Closed in M2:** the index is only changed under the write lock | ARCHITECTURE §4.4 | M2 ✅ |

## 4. Open decisions

Each has an interim behaviour that stays in force until the named milestone decides.

| Decision | Interim behaviour | Decided in |
|---|---|---|
| Keep a tombstone for deleted files? | No tombstone; rows removed (ADR-0011) | M5 |
| ~~Migrate existing SQLite data to PostgreSQL, or require a fresh deployment?~~ | **Decided in M4:** fresh deployment, no import tool (ADR-0006) | M4 ✅ |
| Is an operation-status API needed? | Uploads and deletes are synchronous | M5 |
| Direct client-to-node transfer? | Coordinator relays all bytes (ADR-0005) | M9 |
| Stay on .NET 11 (STS) for v1.0 or move to the next LTS? | .NET 11 | M12 |
| Which document is authoritative where `skills/ARCHITECTURE.md` and `docs/` disagree? | `docs/` (ADR-0001) | — |
