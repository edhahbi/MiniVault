# ADR-0010: Features already built ahead of milestone order are kept

- **Status:** Accepted
- **Date:** 2026-12-09
- **Milestones:** M10, M11

## Context

The pack says not to introduce later-milestone features early. MiniVault already has:

- user accounts with password hashing, JWT bearer auth for the API, cookie auth for the web
  app, an admin role, and per-owner scoping of files and directories (M10 territory);
- a cluster shared secret and an allow-list of node hosts for node registration (M10);
- `/health/live` and `/health/ready` endpoints, a Blazor admin dashboard with SignalR updates,
  and a Prometheus/Grafana/blackbox monitoring overlay (M11).

## Decision

Keep them. Removing working security would weaken the system, which the pack forbids. M10 and
M11 **harden and verify** these features against their acceptance criteria instead of
introducing them.

## Consequences

- M10 starts from an existing auth model: it adds TLS, replaces the shared node secret with
  per-node identity, and adds audit events, rate limits and the security test suite.
- M11 starts from existing health checks and dashboards: it adds OpenTelemetry traces and
  metrics, request correlation across nodes, and runbooks.
- The "trusted private cluster" assumption still applies to the node network until M10.
