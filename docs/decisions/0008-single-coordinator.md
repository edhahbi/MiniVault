# ADR-0008: One Coordinator; no consensus before M8

- **Status:** Accepted
- **Date:** 2026-12-09
- **Milestone:** M8

## Context

The pack defers consensus to M8 and asks that the first release stay operationally simple.

## Decision

- Exactly one Coordinator process runs per cluster. It owns metadata, membership, placement,
  repair, cleanup and the client data path.
- Running two Coordinators against one metadata store is **unsupported**. Nothing prevents it
  today; M8 adds leadership and fencing.
- When the Coordinator is down, the cluster cannot accept uploads, serve downloads or repair.
  Storage nodes keep their data and re-register when the Coordinator returns.

## Consequences

- The Coordinator is a single point of failure for availability, not for durability: block
  data lives on the nodes, and metadata lives in the database (which needs its own backup; M12).
- M8 chooses between an existing Raft library and an external service such as etcd.
