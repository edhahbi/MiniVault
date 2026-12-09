# MiniVault — Specification Pack

This folder holds the specifications for MiniVault, a .NET distributed file-storage system. It
covers what the system must do, how it is built, and the milestones that take it from today's
working MVP to a production-oriented release.

The pack started as a specification for a new object store. Milestone 1 aligned it with the
existing MiniVault codebase ([ADR-0001](decisions/0001-specs-describe-existing-minivault.md)).
Where MiniVault does not meet a requirement yet, the requirement stays and the gap is tracked in
[`BASELINE.md`](BASELINE.md).

## Product direction

MiniVault accepts files from authenticated users, splits them into fixed-size blocks, stores
each block on several independent storage nodes, tracks file, block and replica metadata,
and repairs lost replicas after node failures.

The system is developed in stages. Do not implement all milestones at once.

## Assumptions and non-goals

- MiniVault stores whole files in a per-user directory tree. It is not a block device and not
  a POSIX filesystem ([ADR-0002](decisions/0002-files-and-directories-namespace.md)).
- Files are immutable once `Available`. Replacing a file means deleting it and uploading again.
- Every file, directory, block and node has a random UUID. Users may also look files up by
  virtual path; physical node locations and node-local paths are never exposed.
- Until M10, the storage-node network is a trusted private network
  ([ADR-0004](decisions/0004-rest-api-and-binary-tcp-protocol.md)). User authentication
  already exists ([ADR-0010](decisions/0010-features-ahead-of-milestone-order.md)).
- Metadata is in SQLite today and moves to PostgreSQL in M4
  ([ADR-0006](decisions/0006-sqlite-now-postgresql-in-m4.md)). Metadata consensus is M8.
- Local filesystems store block bytes.
- The deployment target is Docker Compose. Kubernetes is optional and later.
- No claim of production readiness is made until the durability, recovery, security and
  operational acceptance tests pass.

## Specification order

1. `PRODUCT_REQUIREMENTS.md` — what the system must do
2. `ARCHITECTURE.md` — components and request flows, each with its failure behaviour
3. `DATA_MODEL.md` — entities, invariants and state machines (current and target)
4. `PROTOCOL.md` — HTTP API, node control plane and TCP block protocol
5. `FAILURE_MODEL.md` — failure assumptions, recovery and the durability contract
6. `BASELINE.md` — what is implemented today, gaps and open decisions
7. `decisions/` — architecture decision records
8. `MILESTONE_01_FOUNDATION.md` through `MILESTONE_12_PRODUCTION_READINESS.md`

## Implementation rules for an AI coding agent

1. Read this entire specification pack before changing code.
2. Implement only the milestone explicitly assigned by the user.
3. Inspect the existing repository before proposing file changes. Preserve established naming,
   style and architecture unless a documented decision requires change.
4. Do not invent protocol fields, state transitions, persistence semantics or retry behaviour.
   Update the relevant specification first when a decision is missing.
5. Keep interfaces small and explicit. Prefer built-in .NET APIs and mature libraries over
   custom infrastructure.
6. Add tests with each behaviour. Tests must cover failure paths, not only happy paths.
7. Do not introduce distributed consensus, sharding, Kubernetes or advanced caching before the
   milestone that requires it.
8. A milestone is complete only when every acceptance criterion is demonstrated by automated
   tests or a reproducible test procedure, and every gap in `BASELINE.md` assigned to it is
   closed.
9. Update documentation, `BASELINE.md` and decision records when behaviour or contracts change.
10. Never silently weaken durability or consistency guarantees to make tests pass.

## Release gates

- **v0.1 — Single-node storage:** M1–M2
- **v0.2 — Functional distributed storage:** M3–M5
- **v0.3 — Replicated and recoverable cluster:** M6–M8
- **v1.0 — Production-oriented system:** M9–M12

MiniVault already runs features from several later milestones. A release gate is met only when
every milestone in it is complete, not when the features exist.

## Repository layout

```text
src/
  MiniVault.Protocol/      shared HTTP DTOs, enums, TCP framing, block layout, checksums
  MiniVault.Coordinator/   API, web app, admin dashboard, metadata (EF Core), background workers
  MiniVault.StorageNode/   TCP block server, local block store, registration and heartbeats
  MiniVault.Cli/           interactive command-line client
tests/
  MiniVault.UnitTests/         protocol, checksums, placement, validation
  MiniVault.IntegrationTests/  in-process Coordinator + 3 nodes over the real API
  MiniVault.ClusterTests/      failure detection, repair, failover download
  MiniVault.TestSupport/       shared cluster fixture and HTTP client
docs/
  decisions/                   ADRs
monitoring/                    Prometheus, Grafana and blackbox overlay
```

New projects are added only when a milestone needs them (for example, a `MiniVault.FailureTests`
project in M7).
