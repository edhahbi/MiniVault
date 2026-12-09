# Distributed Storage — Specification Pack

This repository contains the implementation specifications for an incremental distributed object/file storage system.

## Product direction

Build a .NET-based distributed storage system that accepts objects from clients, stores their bytes on independent storage nodes, tracks object metadata and placement, replicates committed data, and recovers from node failures.

The system is developed in stages. Do not implement all milestones at once.

## Assumptions and non-goals

- The initial product is an object/file storage system, not a block device or distributed POSIX filesystem.
- Objects are immutable after commit in the first release. Replacing an object creates a new object version or a new object ID.
- Clients address objects by opaque IDs; physical node locations are hidden behind the coordinator/API.
- The initial deployment is a trusted private cluster. Authentication and TLS are added before production exposure.
- PostgreSQL is the initial metadata store. Metadata consensus is a later architectural decision, not an MVP requirement.
- Local filesystems provide the initial byte-storage backend.
- The first deployment target is Docker Compose. Kubernetes is optional and later.
- No claim of production readiness is made until the durability, recovery, security, and operational acceptance tests pass.

## Specification order

1. `PRODUCT_REQUIREMENTS.md`
2. `ARCHITECTURE.md`
3. `DATA_MODEL.md`
4. `PROTOCOL.md`
5. `FAILURE_MODEL.md`
6. `MILESTONE_01_FOUNDATION.md` through `MILESTONE_12_PRODUCTION_READINESS.md`

## Implementation rules for an AI coding agent

1. Read this entire specification pack before changing code.
2. Implement only the milestone explicitly assigned by the user.
3. Inspect the existing repository before proposing file changes. Preserve established naming, style, and architecture unless a documented decision requires change.
4. Do not invent protocol fields, state transitions, persistence semantics, or retry behavior. Update the relevant specification first when a decision is missing.
5. Keep interfaces small and explicit. Prefer built-in .NET APIs and mature libraries over custom infrastructure.
6. Add tests with each behavior. Tests must cover failure paths, not only happy paths.
7. Do not introduce distributed consensus, sharding, Kubernetes, or advanced caching before the milestone that requires it.
8. A milestone is complete only when every acceptance criterion is demonstrated by automated tests or a reproducible test procedure.
9. Update documentation and architecture decision records when behavior or contracts change.
10. Never silently weaken durability or consistency guarantees to make tests pass.

## Release gates

- **v0.1 — Single-node storage:** M1–M2
- **v0.2 — Functional distributed storage:** M3–M5
- **v0.3 — Replicated and recoverable cluster:** M6–M8
- **v1.0 — Production-oriented system:** M9–M12

## Suggested repository layout

```text
src/
  Storage.Contracts/
  Storage.Client/
  Storage.Coordinator/
  Storage.Node/
  Storage.Metadata/
  Storage.Engine/
  Storage.Observability/
tests/
  Storage.UnitTests/
  Storage.IntegrationTests/
  Storage.EndToEndTests/
  Storage.FailureTests/
docs/
  specs/
  decisions/
  operations/
```

This is a logical starting point, not a mandate to create every project immediately.
