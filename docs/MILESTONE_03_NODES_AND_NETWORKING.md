# Milestone 03 — NODES — AND — NETWORKING: Storage Nodes and Networking

## Objective
Separate the storage engine into independently running storage-node processes and add coordinator-to-node communication.

## Scope
- Create node host and coordinator host projects or equivalent deployable processes.
- Keep the versioned `VLT1` TCP block protocol and the HTTP control-plane contracts (ADR-0004); gRPC is not adopted.
- Implement node identity, registration, heartbeat, and graceful shutdown.
- Expose node health and capacity information.
- Add deadlines, cancellation, bounded message sizes, and structured RPC errors.
- Add Docker Compose development topology with one coordinator and at least three nodes.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists: separate Coordinator and node processes, registration and heartbeats over HTTP, `VLT1` TCP protocol with frame tests, Docker Compose with one Coordinator and three nodes, graceful TCP shutdown.

Must close: **G-11** (block-size compatibility at registration). Protocol is TCP + HTTP, not gRPC (ADR-0004).

## Acceptance criteria
- [x] Three independent node processes can register with the coordinator.
- [x] Coordinator can call node health and storage operations.
- [x] Node restart and graceful shutdown are handled.
- [x] RPC deadlines and cancellation are tested.
- [x] No client-facing operation depends on hard-coded node addresses.

## Outcome (2026-12-09)

| Criterion | Evidence |
|---|---|
| Three independent node processes register | Compose procedure below: three containers, `healthyNodes: 3`. In-process: `ThreeNodes_RegisterAndReportHealthAndCapacity`. |
| Coordinator calls node health and storage operations | Health and capacity arrive with every heartbeat (`ThreeNodes_…` checks status, capacity and port); `Coordinator_PingsEveryRegisteredNodeOverTcp`; storage operations by every upload, download and delete test. |
| Restart and graceful shutdown | `RestartNode_RecoversPersistedBlocks`; `StopNode_WithPartialRequestInFlight_ShutsDownPromptlyAndStoresNothing`; Compose procedure: `docker compose restart node2` exits 0, reloads its blocks, re-registers, and the file still downloads identically. |
| Deadlines and cancellation | Client: `PingAsync_NodeNeverResponds_FailsAtTheOperationDeadline`, `PingAsync_CallerCancels_…`, `PingAsync_NothingListening_…`, `PutBlockAsync_PayloadAboveClientLimit_…`. Server: `IdleConnection_IsClosedByTheNodeAfterItsIdleTimeout`. |
| No hard-coded node addresses | Clients only know the Coordinator URL. Node addresses come from registration and every heartbeat; test nodes listen on random ports, so restart tests exercise a changed address. (Clients can still *see* addresses through two endpoints: G-23, M5.) |

G-11 is closed: nodes send `MaxBlockSizeBytes` at registration and are rejected with
`nodes.block-size-unsupported` when it is below the cluster block size
(`Register_NodeBlockLimitBelowClusterBlockSize_…`, `StartNode_WithBlockLimitBelowClusterBlockSize_NeverJoinsTheCluster`;
both fail when the check is removed).

### Reproducible cluster procedure

Uses a separate Compose project and port, so it does not disturb a running `minivault` cluster.
Requires the `.env` described in the repository README.

```bash
cat > /tmp/minivault-m3.override.yml <<'YAML'
services:
  coordinator:
    ports: !override
      - "127.0.0.1:18080:8080"
YAML
docker compose -p minivault-m3 -f docker-compose.yml -f /tmp/minivault-m3.override.yml up -d --build
TOKEN=$(grep -m1 '^MINIVAULT_MONITORING_TOKEN=' .env | cut -d= -f2-)
curl -s -H "X-MiniVault-Monitoring-Token: $TOKEN" http://127.0.0.1:18080/health/ready   # healthyNodes: 3
# register a user, PUT /api/files/upload?path=/f.bin, GET /api/files/{id}/content, compare
docker compose -p minivault-m3 restart node2        # graceful SIGTERM, exit code 0
# download again and compare; node2 logs "Loaded N local blocks" and "Registered"
docker compose -p minivault-m3 -f docker-compose.yml -f /tmp/minivault-m3.override.yml down -v --rmi local
```

Run on 2026-12-09: three nodes healthy; a 10 MiB file uploaded (`201`), downloaded identically,
node2 restarted (exit 0, reloaded 2 blocks / 6 MiB, re-registered), downloaded identically again.

**Known limitations.**
- The Coordinator learns node health only from heartbeats; it never probes nodes actively. A node
  that heartbeats but whose TCP port is unreachable stays `Healthy` until a transfer fails.
  Whether to add active probing is an M7 decision.
- `Ping` is unauthenticated, like `PutBlock` and `GetBlock` (G-09, M10).
- A node stopping gracefully aborts in-flight requests rather than finishing them; nothing partial
  is stored, and the Coordinator retries or fails the operation. It does not announce its
  departure (drain is G-17, M7).

## Deliverable
Deliver a reproducible local cluster with three storage nodes.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
