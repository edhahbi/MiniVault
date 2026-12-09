# Milestone 12 — PRODUCTION — READINESS: Testing, Deployment, and Production Readiness

## Objective
Prove the system can be deployed, upgraded, operated, backed up, restored, and tested under failure.

## Scope
- Build repeatable unit, integration, contract, end-to-end, load, and failure test suites.
- Run chaos scenarios for node loss, coordinator loss, network partition, disk full, and corruption.
- Build versioned container images and reproducible deployment manifests.
- Define configuration, secrets, persistent volumes, and resource limits.
- Implement graceful shutdown and rolling upgrade compatibility checks.
- Document backup/restore for metadata and consensus state.
- Perform restore drills and verify file and block checksums.
- Publish SLOs, capacity assumptions, supported versions, and operational runbooks.
- Complete a production readiness review against explicit release gates.

## Starting point
See [`BASELINE.md`](BASELINE.md).

Exists: unit, integration and cluster test suites; Docker Compose deployment with `.env` secrets.

Must decide: stay on .NET 11 (STS) or move to the next LTS release (ADR-0009). Must add metadata backup and restore.

## Acceptance criteria
- [ ] A clean environment can be deployed from documented instructions.
- [ ] A backup can be restored and file integrity verified.
- [ ] Supported rolling upgrade paths pass compatibility tests.
- [ ] Failure and load tests meet documented thresholds.
- [ ] All known data-loss and split-brain risks are documented with mitigations.
- [ ] Operators have runbooks for node replacement, disk exhaustion, repair, restore, and incident response.

## Deliverable
v1.0 is a release candidate only after all durability, security, recovery, and operational gates pass.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
