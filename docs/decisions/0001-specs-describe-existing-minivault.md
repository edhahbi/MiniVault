# ADR-0001: The specification pack describes the existing MiniVault system

- **Status:** Accepted
- **Date:** 2026-12-09
- **Milestone:** M1

## Context

The specification pack was written for a new object store: flat immutable objects, gRPC and
Protocol Buffers, PostgreSQL, and a `Storage.*` project layout. The repository already contains
MiniVault, a working system with a different design: per-user files and directories, 4 MiB
blocks, a REST/JSON API, a binary TCP node protocol, SQLite metadata, replication factor 2,
heartbeat failure detection, automatic repair, authentication and an admin dashboard.

Implementation rule 3 of the pack says to preserve established naming, style and architecture
unless a documented decision requires a change.

## Decision

The pack describes MiniVault as it is built, and treats each difference from the pack's original
target as either:

- a decision recorded in an ADR (the existing design stays), or
- a gap listed in [`BASELINE.md`](../BASELINE.md) and assigned to the milestone that closes it.

Project names stay `MiniVault.*`. The `Storage.*` layout in the original README is dropped.

## Consequences

- Later milestones close gaps in a working system; they do not rebuild it.
- Requirements that MiniVault does not meet yet stay in the pack as requirements, and
  `BASELINE.md` shows each one as unmet, so nothing is silently weakened.
- `skills/ARCHITECTURE.md` is the earlier MVP design note. Where it disagrees with `docs/`,
  `docs/` is authoritative.

## Alternatives considered

- **Keep the pack as the target and migrate the code to it.** Rejected: it means rewriting the
  node protocol, API, CLI, web app and tests (roughly M2–M5 again) without a user-facing gain.
- **Hybrid** (keep the structure, adopt the pack's object semantics and gRPC). Rejected for
  the same cost on the API and CLI. Individual semantics (idempotency keys, explicit states) are
  still adopted as gaps where the pack's requirement is sound.
