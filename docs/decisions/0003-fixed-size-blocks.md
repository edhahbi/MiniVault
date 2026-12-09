# ADR-0003: Fixed-size blocks are the unit of storage and replication

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

The original pack replicates whole objects. MiniVault splits each file into fixed-size blocks
and replicates each block independently.

## Decision

- A file is split by `BlockLayout.Split` into blocks of `Cluster:BlockSizeBytes` (default
  **4 MiB**); the last block may be shorter. An empty file has no blocks.
- Each block has its own UUID and SHA-256 checksum. The file has a whole-content SHA-256.
- Placement, replica state, repair and deletion all operate per block.
- The block size is fixed per file at upload time; changing the setting affects new uploads only.

## Consequences

- A storage node never holds a partial block: a block is written whole or not at all.
- Repair copies only the blocks that lost a replica, not whole files.
- Metadata grows with the number of blocks (a 10 GiB file has 2,560 blocks and 5,120 replica
  rows at R=2). M9 measures this.
- A TCP frame carries one whole block. Each node validates at start-up that
  `Node:MaxPayloadBytes` (default 8 MiB) is at least `Node:MaxBlockSizeBytes` (default 4 MiB)
  plus 1,024 bytes. Since M3, a node sends its `Node:MaxBlockSizeBytes` when it registers, and
  the Coordinator rejects it with `nodes.block-size-unsupported` if that is below
  `Cluster:BlockSizeBytes` (closed G-11). Rejecting, rather than accepting and warning, keeps a
  node that would fail every `PutBlock` out of placement.
