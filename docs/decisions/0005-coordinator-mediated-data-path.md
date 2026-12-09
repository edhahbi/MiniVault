# ADR-0005: The Coordinator relays all client bytes

- **Status:** Accepted
- **Date:** 2026-12-09
- **Milestone:** revisit in M9

## Context

The original architecture says the Coordinator should not proxy object bytes by default, but
allows it for the first implementation if the choice is documented.

## Decision

- Clients (browser and CLI) only talk to the Coordinator. Storage-node TCP ports stay on the
  private cluster network.
- **Upload:** `PUT /api/files/upload?path=` streams the request body to a temporary spool file
  on the Coordinator while hashing it, then reads one block at a time from the spool and sends
  it to each assigned node. The spool file is deleted when the request ends.
- **Download:** `GET /api/files/{id}/content` reads blocks from replicas one at a time,
  verifies each block checksum, and streams them to the response.
- **Repair** is node to node (`CopyBlock`); it never passes through the Coordinator.

## Consequences

- Coordinator memory use is bounded to roughly one block per in-flight transfer; Coordinator
  **disk** must hold the spool of every concurrent upload (up to `MaxFileSizeBytes`, 10 GiB, each).
- All client bandwidth passes through one process. This is the main throughput limit and a
  single point of failure for the data path (see ADR-0008).
- Node ports need no public exposure, and cookie authentication covers every transfer.

## Alternatives considered

- **Direct client-to-node transfer with short-lived tokens.** Deferred to M9/M10: it needs
  node-side authorization and public node endpoints.
