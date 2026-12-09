# Milestone 10 — SECURITY: Security and Access Control

## Objective
Establish trust boundaries and protect client, node, and operator interfaces.

## Scope
- Require TLS for production RPC.
- Authenticate nodes and clients using a documented identity mechanism.
- Implement authorization for object operations and administrative actions.
- Store secrets outside source control and redact them from logs.
- Validate request sizes, metadata limits, and object identifiers.
- Add rate limits and resource quotas where appropriate.
- Define encryption-at-rest requirements and key-management approach if in scope.
- Add audit events for sensitive administrative and object operations.

## Acceptance criteria
- [ ] Unauthenticated requests are rejected.
- [ ] A client cannot read, overwrite, or delete objects outside its authorization scope.
- [ ] A rogue node cannot register as a trusted storage node.
- [ ] TLS and certificate/credential rotation are documented and tested.
- [ ] Secrets and sensitive metadata do not appear in logs.
- [ ] Security tests cover authentication, authorization, and malformed requests.

## Deliverable
Deliver a threat model, secure configuration guide, and automated security tests.

## Agent instructions
- Inspect the current repository and report relevant existing code before editing.
- Implement only this milestone; do not start later milestones.
- Add or update automated tests for every behavior introduced.
- Keep public contracts and persistence semantics aligned with the specification pack.
- Report changed files, design decisions, test commands, test results, and known limitations.
- If a requirement conflicts with the existing codebase or another spec, stop and explain the conflict instead of silently choosing.
