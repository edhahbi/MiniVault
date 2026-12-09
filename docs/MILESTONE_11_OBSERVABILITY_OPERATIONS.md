# Milestone 11 — OBSERVABILITY — OPERATIONS: Observability and Operations

## Objective
Make cluster behavior diagnosable and provide actionable operator visibility.

## Scope
- Instrument API, coordinator, metadata, node, transfer, and repair paths with OpenTelemetry.
- Export metrics for node health, capacity, operation counts, failures, latency, replication, and repair backlog.
- Emit structured logs with trace and operation IDs.
- Add distributed traces for end-to-end requests.
- Create dashboards and actionable alerts.
- Add readiness/liveness checks with distinct semantics.
- Document log retention, metric labels, and cardinality limits.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists (ADR-0010): structured logs, `/health/live` and `/health/ready`, Blazor admin dashboard with live updates, Prometheus/Grafana/blackbox overlay with alert rules.

Must close: **G-13** (OpenTelemetry traces and metrics, correlation IDs carried to nodes), plus runbooks.

## Acceptance criteria
- [ ] An operator can trace a request across coordinator and storage nodes.
- [ ] Dashboards show node state, capacity, request latency, failures, and replication health.
- [ ] Alerts detect loss of required replicas, low disk capacity, and sustained node unavailability.
- [ ] Telemetry does not leak secrets or create unbounded-cardinality labels.
- [ ] A failure diagnosis runbook is available.

## Deliverable
Suggested stack: OpenTelemetry SDK/Collector, Prometheus, Grafana, and Tempo; choose a log backend appropriate to deployment.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
