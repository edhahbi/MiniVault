# ADR-0004: REST/JSON public API and a binary TCP node protocol

- **Status:** Accepted
- **Date:** 2026-12-09
- **Milestone:** M3 (scope adjusted)

## Context

The original pack specifies gRPC and Protocol Buffers for the client API and for
Coordinator↔node traffic. MiniVault uses:

- a REST/JSON API over HTTP (minimal APIs, ProblemDetails errors) for browsers, the CLI and
  storage-node registration and heartbeats, and
- a length-prefixed binary TCP protocol (`VLT1`, version 1) for block transfer between the
  Coordinator and nodes, and between nodes during repair.

## Decision

Keep both. [`PROTOCOL.md`](../PROTOCOL.md) is the contract for both. gRPC is not adopted.

## Consequences

- Browsers use the API directly with cookies; no gRPC-Web proxy is needed.
- The TCP protocol carries its own version byte. Compatibility rules (reject unknown versions,
  never reuse command or result-code values) replace protobuf field-number rules.
- Deadlines and cancellation are implemented per call (connect timeout 5 s, operation timeout
  60 s, plus the caller's `CancellationToken`), not by gRPC deadlines.
- On the TCP channel, `DeleteBlock` and `CopyBlock` carry the cluster shared secret in their
  payload; `PutBlock`, `GetBlock` and `Ping` carry none, so any host that can reach a node port
  can read or write blocks (gap G-09). The node network must stay private until M10, which
  replaces the shared secret with mutual TLS or per-node credentials on every command.

## Alternatives considered

- **gRPC for everything.** Rejected: it rewrites the node, the Coordinator transfer client,
  the CLI and the protocol tests for no feature gain.
- **gRPC for the node channel only.** Deferred: worth revisiting in M9 if streaming blocks
  larger than one frame, or HTTP/2 multiplexing, proves necessary.
