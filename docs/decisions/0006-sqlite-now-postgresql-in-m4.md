# ADR-0006: SQLite now, PostgreSQL in M4

- **Status:** Accepted; implemented in M4 (see Outcome)
- **Date:** 2026-12-09
- **Milestone:** M4

## Context

The original pack names PostgreSQL as the metadata authority. MiniVault stores metadata in
SQLite through EF Core (`Microsoft.EntityFrameworkCore.Sqlite`), with a single migration,
`InitialCreate`.

## Decision

- Until M4, SQLite remains the metadata store for development, tests and the Compose deployment.
- **M4 migrates the metadata store to PostgreSQL** (Npgsql EF Core provider) and makes it the
  only supported production store. M4 also moves metadata tests to Testcontainers PostgreSQL.
- The logical model in [`DATA_MODEL.md`](../DATA_MODEL.md) is provider-independent. Constraints
  must be expressed as database constraints (unique indexes, check constraints, foreign keys),
  not only in application code, so they carry over.

## Consequences

- Until M4, metadata writes are serialized by SQLite's single writer, so concurrency criteria
  (M4: "concurrent updates cannot create contradictory state") are only met on PostgreSQL.
- M4 must provide a documented one-time migration path for existing SQLite deployments, or
  state that v0.2 requires a fresh deployment. This is an open decision (see `BASELINE.md`).
- EF Core migrations restart for the PostgreSQL provider; the SQLite migration history is not
  reused.

## Alternatives considered

- **Stay on SQLite through v0.x.** Rejected: the pack's concurrency and migration criteria and
  the integration-test rule (test against the real production engine) both point to PostgreSQL.

## Outcome (M4, 2026-12-09)

- PostgreSQL (Npgsql EF Core provider) is the only supported metadata store. The SQLite provider
  and its migration were removed. Timestamps are `timestamp with time zone`; the Unix-millisecond
  converter that SQLite needed is gone.
- **Existing SQLite deployments are not migrated.** v0.2 requires a fresh deployment (decided
  2026-12-09; no production deployments existed). The README gives the reset steps.
- Migrations restart for PostgreSQL: `InitialCreate` (the pre-M4 model) and `MetadataConstraints`
  (M4). Tests cover both an empty database and an upgrade from `InitialCreate` with data.
- Tests run against PostgreSQL 18 in a Testcontainers container, so running them needs Docker.
