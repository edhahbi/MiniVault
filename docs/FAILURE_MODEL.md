# Failure Model and Recovery Requirements

Gap IDs refer to [`BASELINE.md`](BASELINE.md). Per-flow failure behaviour is in
[`ARCHITECTURE.md` §4](ARCHITECTURE.md).

## 1. Failure assumptions

The system must assume:
- A process can crash at any instruction.
- A host can lose power.
- A network can partition or become highly delayed.
- RPC requests and responses can be lost independently.
- A request can complete while its response is lost.
- Nodes can restart with stale local state.
- Disks can return I/O errors or corrupted data.
- Metadata database connections can fail.
- Clocks can drift. (Liveness uses only Coordinator timestamps, so node clock drift does not
  affect failure detection.)
- Two components can temporarily disagree about node health.

The first release does not protect against correlated loss of all replicas of a block,
malicious administrators, malicious hosts on the node network before M10, or loss of the whole
cluster including the metadata database.

## 2. Failure classes

### Client failure
- **Disconnect during upload:** the request is cancelled; the spool file is deleted; if
  planning already ran, the file stays `Uploading` until cleanup (G-02).
- **Retry after an uncertain response:** today gets `409 uploads.already-exists` (G-04).
- **Cancelled download:** no state change.

Required: sessions stay uncommitted until the commit point; retries with an idempotency key are
safe; abandoned uploads are cleaned up and free their name.

### Coordinator failure
- **Before planning:** nothing persisted.
- **After planning, before commit:** file `Uploading`, blocks possibly on nodes; stale-upload
  cleanup removes both after 30 min (G-02).
- **After commit, before the response:** file is `Available`; the client cannot learn this
  except by looking the file up (G-04).
- **During delete:** file left `Deleting` (G-03).
- **During repair:** repair operation stuck (G-22).

Required: durable metadata and idempotency keys let clients retry safely; reconciliation
resolves orphaned data.

### Storage-node failure
- **Crash during a write:** the block is in `temp/`; it is deleted at restart and never
  acknowledged.
- **Crash after writing, before acknowledging:** the block is on disk, the Coordinator saw a
  failure, the upload fails; the block becomes an orphan removed by stale-upload cleanup.
- **Power loss after acknowledging:** the block survives: it was fsynced and its directory
  entry synced before `Ok` (ADR-0007).
- **Power loss before acknowledging:** at most a temporary file remains; start-up deletes it.
- **Unreachable during a read:** the Coordinator tries the next replica.
- **Returns with local data:** re-registration matches block IDs (G-06, G-07).

Required: incomplete data is never treated as committed; reads fail over; returning nodes are
reconciled before they are trusted.

### Network partition
A node cut off from the Coordinator but still running becomes `Suspect`, then `Offline`. Its
replica records are kept (`Missing`), and its data is not deleted. Repair creates copies
elsewhere. When the partition heals the node's copies are not reused and the extra copies are
not trimmed (G-07). There is only one Coordinator, so there are no conflicting writers (until
two Coordinators are started by mistake, G-14).

### Disk failure and corruption
- **Write path:** a node rejects a block whose bytes do not match the checksum.
- **Read path:** the Coordinator verifies every block it reads; a corrupt replica is skipped.
- **Repair path:** the source node verifies its copy before sending.
- Required: a mismatch marks the replica `Corrupt`, schedules repair from a verified replica,
  and reports data loss explicitly when no verified replica remains (G-05). Periodic
  verification (scrubbing) finds corruption before a read does (M6).
- **Disk full:** a real `ENOSPC` (or `EDQUOT`) during a write is mapped to `InsufficientSpace`,
  the temporary file is removed, and `PutBlock` answers `InsufficientSpace`; the upload fails with
  `503 uploads.node-write-failed`. Placement already skips nodes without enough reported space.

### Metadata database failure
The Coordinator fails closed: API calls return a ProblemDetails `500` (without a `code`
extension today, G-24), background workers log and retry on their next tick, and nothing is
committed or placed without the database.

## 3. Recovery mechanisms

| Mechanism | Status |
|---|---|
| Idempotent node commands (`PutBlock`, `DeleteBlock`, `CopyBlock`) | ✅ |
| Idempotent upload completion per upload id | ✅ |
| Client idempotency keys | ⚠️ stored and enforced for upload initiation in the service (M4, ADR-0012); HTTP header M5 (G-04) |
| Optimistic concurrency on files and node status | ✅ M4 (ADR-0012) |
| Stale-upload expiry and cleanup | ✅ (30 min); failed-upload fast path ❌ G-02 |
| Node start-up scan and `temp/` cleanup | ✅ |
| Node re-registration with block inventory | ⚠️ trusts IDs without checksum (G-06) |
| Under-replication repair | ✅; stuck operations ❌ G-22 |
| Periodic replica verification | ❌ G-05 (M6) |
| Orphan reconciliation | ❌ G-08 (M7) |
| Bounded retry with backoff and jitter | ⚠️ bounded per tick, no backoff (M7) |
| Node drain and graceful shutdown | ⚠️ graceful shutdown drains TCP connections; drain state unreachable (G-17) |
| Metadata backup and restore | ❌ M12 |

## 4. Consistency and durability contract

The contract that holds **today** (v0.x):

| Question | Answer |
|---|---|
| What does an upload success guarantee? | Every block was checksum-verified and written by `R` distinct nodes, and the metadata transaction committed. It survives a process crash of any one component, and power loss on the nodes on a supported filesystem (ext4, xfs, btrfs). |
| How many copies are required? | `R` = `Cluster:ReplicationFactor`, default 2, all acknowledged before commit ([ADR-0007](decisions/0007-durability-and-commit-point.md)). |
| Are replicas on independent failure domains? | On distinct nodes only. There are no rack or host domains; two nodes on one host share its fate. |
| What if a node fails right after acknowledgement? | The other `R − 1` replicas serve reads; repair copies the block to another healthy node. With R=2, losing the second node before repair loses the block. |
| Are reads allowed from replicas that have not completed verification? | Yes, as a fallback: every read is checked against the block checksum before any byte is sent, so an unverified replica cannot return wrong data, only fail. |
| What guarantees are lost during a partition? | Uploads need `R` healthy nodes; with fewer reachable, uploads fail (`503`). Reads need one reachable replica per block. Repair may over-replicate (G-07). Metadata stays consistent because a single Coordinator serializes all changes. |

"Consistent" in MiniVault means: a single Coordinator serializes every metadata change through
one database, so a file is either `Available` with all its blocks committed or not downloadable
at all. No stronger claim is made.

## 5. Required failure tests

| Scenario | Covered today by | Milestone |
|---|---|---|
| Kill a node during upload | — | M5 |
| Kill a node after staging, before acknowledgement | — | M5 |
| Kill the Coordinator after staging, before the metadata commit | — | M5 |
| Kill the Coordinator after the commit, before the client response | — | M5 (with G-04) |
| Drop the response to a successful idempotent request and retry | — | M5 |
| Stop a node; repair and download still succeed | `StoppingNode_TriggersRepair_AndDownloadStillSucceeds` | M6 ✅ |
| Restart a node; persisted blocks recovered | `RestartNode_RecoversPersistedBlocks` | M2 ✅ |
| Readiness reflects a stopped node | `HealthReady_ReflectsStoppedStorageNode` | M11 ✅ |
| Another user cannot read or delete a file | `OtherUserCannotReadOrDeleteFile` | M10 ✅ |
| Partition one node from the Coordinator, then heal | — | M7 |
| Restart a node with temporary files present | `Restart_WithLeftoverTemporaryFiles_DeletesThemAndDoesNotExposeThem` | M2 ✅ |
| Power loss after and before a node acknowledges | `PutAsync_AcknowledgedBlock_SurvivesPowerLoss`, `PutAsync_PowerLossBeforeContentIsFlushed_ExposesNothingAfterRestart` (simulated filesystem) | M2 ✅ |
| Corrupt bytes on disk; detect on read and on repair | `GetAsync_BytesCorruptedOnDisk_ReturnsChecksumOfActualBytes` (node never masks corruption) | M2 ✅ (node), M6 (cluster) |
| Make the metadata database unavailable | `MetadataDatabaseUnavailable_ApiFailsClosedThenRecovers` (upload → `500`, liveness stays `200`, nothing half-created, recovers when the database returns) | M4 ✅ |
| Restart the Coordinator; metadata survives | `RestartCoordinator_KeepsUsersDirectoriesAndFiles`; Compose procedure in MILESTONE_04 | M4 ✅ |
| Fill a node disk; controlled rejection | `PutAsync_DiskFull_ReturnsInsufficientSpaceAndLeavesNoTemporaryFile`, `IsDiskFull_RealEnospcFromTheRuntime_IsRecognised` (`/dev/full`) | M2 ✅ |
| Two Coordinators against one database are refused | — | M8 |
