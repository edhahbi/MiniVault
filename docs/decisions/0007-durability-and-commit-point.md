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

## Implementation (closed in M2)

Before M2 the node called `FileStream.FlushAsync` and `File.Move` without fsync, so an
acknowledged block could be lost on power failure (G-01). Since M2, `BlockStore` writes through
`IBlockFileSystem`: write to `temp/`, `FlushFile` (fsync), rename, `SyncDirectory` (fsync of the
block directory; new directories are synced into their parents), then `Ok`. Deletes sync the
directory before answering. `BlockStoreDurabilityTests` checks the ordering against a simulated
filesystem that drops unsynced writes on power loss; removing either fsync makes them fail.

## Consequences

- With R=2, an upload fails if fewer than two healthy nodes have enough free space.
- Losing one node after commit loses no data, provided the surviving replica is intact; repair
  restores R. Losing both replica nodes of a block before repair loses that block.
- Supported filesystems for the rename-then-fsync contract: Linux ext4, xfs and btrfs, which honour fsync on files and directories. Windows and other filesystems are unsupported for production. No real power-cut test is
  run; the guarantee rests on POSIX fsync semantics plus the simulated-filesystem tests.
