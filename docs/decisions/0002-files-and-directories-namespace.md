# ADR-0002: Per-user files and directories, addressed internally by ID

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

The original pack exposes only flat objects with opaque IDs and forbids filesystem paths in
public contracts. MiniVault gives every user a directory tree; the web app and CLI navigate it
by path (`/api/files/by-path`, `/api/directories/by-path`).

## Decision

- Every user owns one directory tree rooted at a root directory. A file belongs to exactly one
  directory. Names are unique per directory and owner.
- Every file, directory, block and node has a random UUID. Everything below the public API
  (metadata relations, the TCP node protocol, node-local storage) uses IDs only.
- The public API accepts virtual vault paths (`/docs/report.pdf`) as a convenience lookup that
  resolves to an ID. Mutations other than create/upload address files and directories by ID.
- The pack's rule "no filesystem paths in public contracts" is read as: **no physical or
  node-local paths** ever appear in a contract, error or log message sent to a client.
- This is not POSIX: there are no links, permissions bits, partial writes, appends or renames
  of open files. Files are immutable once `Available` (see ADR-0007).

## Consequences

- Name uniqueness is enforced per directory, so two uploads of the same name into one directory
  conflict (`uploads.already-exists`). Overwrite is out of scope for v1.0.
- Building paths for listings (`DirectoryPaths`) loads all of an owner's directories in one
  query, so its cost grows with the number of directories a user has. M9 measures this.

## Alternatives considered

- **Flat opaque objects.** Rejected: it breaks the web app, CLI and tests, and directory
  browsing is the main user workflow.
