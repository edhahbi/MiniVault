# Architecture Decision Records

Each record states one decision, why it was made, and what it costs. A record is never edited
to reverse its decision: a later record supersedes it and both stay in this folder.

Status values: `Accepted`, `Proposed`, `Superseded by ADR-NNNN`.

| ADR | Title | Status | Milestone that acts on it |
|---|---|---|---|
| [0001](0001-specs-describe-existing-minivault.md) | The specification pack describes the existing MiniVault system | Accepted | M1 |
| [0002](0002-files-and-directories-namespace.md) | Per-user files and directories, addressed internally by ID | Accepted | — |
| [0003](0003-fixed-size-blocks.md) | Fixed-size blocks are the unit of storage and replication | Accepted | — |
| [0004](0004-rest-api-and-binary-tcp-protocol.md) | REST/JSON public API and a binary TCP node protocol | Accepted | M3 |
| [0005](0005-coordinator-mediated-data-path.md) | The Coordinator relays all client bytes | Accepted | M9 (revisit) |
| [0006](0006-sqlite-now-postgresql-in-m4.md) | SQLite now, PostgreSQL in M4 | Accepted | M4 |
| [0007](0007-durability-and-commit-point.md) | Write acknowledgement policy and commit point | Accepted | M2, M6 |
| [0008](0008-single-coordinator.md) | One Coordinator; no consensus before M8 | Accepted | M8 |
| [0009](0009-runtime-dotnet-11.md) | Runtime is .NET 11 | Accepted | — |
| [0010](0010-features-ahead-of-milestone-order.md) | Features already built ahead of milestone order are kept | Accepted | M10, M11 |
| [0011](0011-file-deletion-semantics.md) | File deletion removes metadata; physical cleanup is tracked | Accepted (interim) | M5 |
| [0012](0012-metadata-concurrency-and-idempotency.md) | Metadata concurrency control and idempotency keys | Accepted | M4, M5 |
