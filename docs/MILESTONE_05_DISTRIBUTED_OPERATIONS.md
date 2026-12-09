# Milestone 05 — DISTRIBUTED — OPERATIONS: Distributed Object Operations

## Objective
Complete end-to-end upload, commit, download, and delete across coordinator and storage nodes.

## Scope
- Implement upload-session creation and target selection.
- Transfer data to selected nodes using streaming RPCs or documented direct-transfer flow.
- Verify size and checksum at each target.
- Implement commit protocol and explicit commit point.
- Implement object lookup and replica selection for downloads.
- Implement logical delete and retryable physical cleanup.
- Implement operation status and idempotent retries.
- Add reconciliation for coordinator crashes between node and metadata steps.

## Acceptance criteria
- [ ] Client can upload, commit, retrieve, and delete objects through stable APIs.
- [ ] Committed objects are never visible before the commit point.
- [ ] Retries after uncertain responses do not create duplicate objects.
- [ ] Coordinator restart does not permanently orphan valid staged data.
- [ ] Large transfers remain bounded in memory.
- [ ] End-to-end tests run against multiple real node processes or containers.

## Deliverable
Deliver v0.2: functional distributed storage without promising replica fault tolerance yet.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
