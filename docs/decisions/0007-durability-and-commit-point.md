# ADR-0007: Write acknowledgement policy and commit point

- **Status:** Accepted
- **Date:** 2026-12-09
- **Milestones:** M2 (fsync), M6 (policy configuration)

## Context

The pack requires an explicit acknowledgement policy, a single commit point, and no
acknowledgement before bytes are durably persisted.

## Decision

- **Replication factor** `R` = `Cluster:ReplicationFactor`, default **2**. Replicas of one block
  are always on distinct nodes. There are no failure domains yet; every node is its own domain.
- **Acknowledgement policy: all-replicas.** An upload succeeds only when every one of the `R`
  planned replicas of every block has acknowledged `PutBlock` with `Ok`. There is no quorum mode.
- **Commit point:** the metadata transaction in `UploadService.CompleteAsync` that marks every
  block's replicas `Healthy`, the file `Available` and the upload `Completed`. Before it the
  file is listed with status `Uploading` but cannot be downloaded; after it the file is
  downloadable and immutable.
- **Node persistence boundary (target):** a node replies `Ok` to `PutBlock` only after the
  block file has been written to a temporary file, **fsynced**, atomically renamed to its final
  path, and the directory entry fsynced.

## Current gap

Today the node calls `FileStream.FlushAsync` and `File.Move` and does **not** fsync the file or
its directory. An acknowledged block can therefore be lost on power failure or a kernel crash.
Until M2 closes this, an upload success guarantees: "`R` nodes accepted and wrote the block, and
it survives a process crash", **not** "it survives power loss". M2 must fix this before any
durability claim is made.

## Consequences

- With R=2, an upload fails if fewer than two healthy nodes have enough free space.
- Losing one node after commit loses no data, provided the surviving replica is intact; repair
  restores R. Losing both replica nodes of a block before repair loses that block.
- Supported filesystems for the rename-then-fsync contract: Linux ext4 and xfs. Others are
  unsupported until tested (M2).
