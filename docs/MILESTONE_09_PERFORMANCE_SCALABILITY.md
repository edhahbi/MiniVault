# Milestone 09 — PERFORMANCE — SCALABILITY: Performance and Scalability

## Objective
Measure bottlenecks and improve throughput while preserving bounded resource usage and correctness.

## Scope
- Create repeatable benchmarks for upload, download, metadata, and repair workloads.
- Measure throughput, P50/P95/P99 latency, CPU, memory, disk, and network.
- Tune streaming buffer sizes and concurrency from measurements.
- Apply bounded queues and backpressure to every background pipeline.
- Evaluate parallel chunk transfers and connection reuse.
- Evaluate placement balancing and capacity-aware scheduling.
- Set performance regression thresholds for representative workloads.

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
