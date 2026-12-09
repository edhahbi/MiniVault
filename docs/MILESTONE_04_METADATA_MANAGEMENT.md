# Milestone 04 — METADATA — MANAGEMENT: Metadata Management

## Objective
Make metadata for files, directories, blocks, uploads, nodes, and replicas durable and transactional on PostgreSQL.

## Scope
- Implement the logical entities and invariants in DATA_MODEL.md.
- Use PostgreSQL as the initial metadata authority.
- Add migrations, unique constraints, and indexes.
- Implement transactional state transitions.
- Persist idempotency keys and operation status.
- Keep large byte transfers outside database transactions.
- Add metadata repository tests against a real PostgreSQL test container.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists: EF Core model with unique indexes on SQLite (DATA_MODEL §8), domain methods guarding some transitions.

Must close: **G-12** (PostgreSQL, ADR-0006), storage for **G-04** (idempotency keys), the target constraints in DATA_MODEL §8, tests for every rejected transition, the "metadata database unavailable" failure test, and the open decision on migrating existing SQLite data (BASELINE §4).

## Acceptance criteria
- [x] Metadata survives coordinator restart.
- [x] Illegal file, upload, replica, and node state transitions are rejected.
- [x] Idempotency key reuse returns the original operation when payload matches and conflicts when it differs.
- [x] Concurrent updates cannot create duplicate replica records or contradictory file state.
- [x] Migrations work from an empty database and from the previous schema version.

## Outcome (2026-12-09)

Decisions (asked 2026-12-09): fresh deployment instead of importing SQLite data; PostgreSQL is
the only provider; idempotency is stored and enforced in the service now, with the HTTP header in M5.

| Criterion | Evidence |
|---|---|
| Metadata survives Coordinator restart | `RestartCoordinator_KeepsUsersDirectoriesAndFiles` (same URL and database, re-login, download). Compose procedure below with a real container restart. |
| Illegal transitions rejected | Private status setters plus guarded methods. `StateTransitionTests` (16) cover every allowed path and each rejection for file, upload, replica, node and repair. Check constraints reject unknown status values in the database (`UpdateStatus_ValueOutsideTheStateMachine_…`, 5 tables). |
| Idempotency key reuse | `UploadMetadataTests`: same key and request → same plan, one row; different path or size → `409 idempotency.conflict`; 8 concurrent repeats → one upload; keys are per owner; invalid keys → `400 idempotency.invalid-key`. Disabling the replay fails 3 of these tests. |
| No duplicate replicas or contradictory file state | `SaveReplica_SameBlockAndNodeFromTwoContextsConcurrently_StoresOneRow`; `SaveFile_ChangedByAnotherContextSinceRead_…` (commit versus delete); `SaveNode_MonitorDecisionAfterAConcurrentHeartbeat_…`; `Initiate_SameNameConcurrentlyWithoutKey_OneWinsAndTheRestConflict` (409, not 500); `Complete_FileAlreadyDeleting_ReturnsFileNotUploadingInsteadOfFailing`. |
| Migrations from empty and from the previous version | `Migrate_EmptyDatabase_…` (all applied, model matches); `Migrate_FromPreviousSchema_…` (rows written at `InitialCreate`, then upgraded: upload owners filled in, duplicate pending deletions reduced to the oldest). |

Also closed: the "metadata database unavailable" failure test
(`MetadataDatabaseUnavailable_ApiFailsClosedThenRecovers`), the DATA_MODEL §8 target constraints,
G-12, and the storage half of G-04.

**Bugs found and fixed on the way.**
- A `Missing` replica could become `Suspected` when its node went `Suspect`, and then `Healthy` on the
  next heartbeat although the node did not hold the block. Now rejected; the monitor only suspects
  `Healthy` replicas.
- Registration marked `Copying` replicas `Healthy` if the block ID was on disk, before the upload
  committed. Registration now leaves `Copying` replicas to their upload or repair.
- Concurrent uploads to one name returned an unhandled `500`; they now get `409 uploads.already-exists`.
- Completing an upload whose file was being deleted threw inside the domain (`500`); it now returns
  `409 uploads.file-not-uploading`.
- Repair's node-usage update would have conflicted with heartbeats; it is now an atomic increment.

### Reproducible procedure (Compose)

Uses a separate project and port, so a running `minivault` stack is untouched.

```bash
cat > /tmp/minivault-m4.override.yml <<'YAML'
services:
  coordinator:
    ports: !override
      - "127.0.0.1:18080:8080"
YAML
export MINIVAULT_POSTGRES_PASSWORD=$(openssl rand -hex 16)
docker compose -p minivault-m4 -f docker-compose.yml -f /tmp/minivault-m4.override.yml up -d --build
# wait for /health/ready to show healthyNodes: 3, register a user, upload a file
docker restart minivault-m4-coordinator-1
# log in again and download: the file is identical
docker exec minivault-m4-postgres-1 psql -U minivault -d minivault -tAc 'SELECT "MigrationId" FROM "__EFMigrationsHistory"'
docker compose -p minivault-m4 -f docker-compose.yml -f /tmp/minivault-m4.override.yml down -v --rmi local
```

Run on 2026-12-09: three healthy nodes; a 10 MiB file uploaded (`201`); after the Coordinator
container restarted ("No migrations were applied"), a new login downloaded it identically. Both
migrations are recorded. Without `MINIVAULT_POSTGRES_PASSWORD`, Compose refuses to start with a
message naming the variable.

**Known limitations.**
- The HTTP `Idempotency-Key` header is M5. An idempotency key is forgotten when its upload record is
  removed (file deleted, stale upload cleaned up).
- `Failed` file and upload states are still never set (G-02, M5); the file state machine therefore has
  no `Failed` paths to guard yet.
- A database outage returns `500` without a `code` (G-24, M5).
- Migrations run at Coordinator startup. A production deployment may want a separate migration
  step (M12).
- Two concurrent registrations or heartbeats of the same node can still make one fail on the
  `LastHeartbeatAt` token; the node retries on its next interval. A node sends them one at a time, so
  this needs two processes using one node ID.

## Deliverable
Deliver durable metadata with migration and integration-test coverage.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
