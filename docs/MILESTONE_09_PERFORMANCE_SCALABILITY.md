# Milestone 09 — PERFORMANCE — SCALABILITY: Performance and Scalability

## Objective
Measure bottlenecks and improve throughput while preserving bounded resource usage and correctness.

## Scope
- Create repeatable benchmarks for upload, download, metadata, and repair workloads.
- Measure throughput, P50/P95/P99 latency, CPU, memory, disk, and network.
- Tune streaming buffer sizes and concurrency from measurements.
- Apply bounded queues and backpressure to every background pipeline.
- Evaluate parallel block transfers, direct client-to-node transfer (ADR-0005), and connection reuse.
- Evaluate placement balancing and capacity-aware scheduling.
- Set performance regression thresholds for representative workloads.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists: bounded per-tick background scans, bounded TCP connections, one block in memory per transfer.

Must close: **G-16** (limit concurrent uploads and Coordinator spool space). Revisit ADR-0005 (Coordinator-relayed data path) with measurements.

## Acceptance criteria
- [ ] Benchmarks are reproducible and documented.
- [ ] No unbounded queue or unbounded per-request buffering remains.
- [ ] Performance changes preserve all correctness tests.
- [ ] The system rejects or throttles work safely under resource exhaustion.
- [ ] Measured bottlenecks and trade-offs are documented.

## Deliverable
Deliver a benchmark report and evidence-backed performance improvements.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
