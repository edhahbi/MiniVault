# Mini Distributed File Vault — MVP Architecture

> **Goal:** Build a small distributed file-storage system inspired by HDFS, with a central Coordinator, multiple independent Storage Nodes, block-level replication, and automatic recovery when a node becomes unavailable.
>
> **Scope:** A testable, demonstrable MVP built with C# and .NET 11. The design prioritizes understandable distributed-systems concepts and verifiable behavior. It does not attempt to reproduce Hadoop or provide complete production-grade availability.

---

## 1. Goals and Success Criteria

The system must allow a client to:

1. Create directories and browse a file hierarchy.
2. Upload, download, and delete files.
3. Store file data across multiple Storage Nodes.
4. Locate file blocks using metadata maintained by the Coordinator.
5. Download a file when one Storage Node is unavailable, provided another healthy replica exists.
6. Detect unavailable nodes and automatically recreate missing replicas.
7. Enforce basic file and directory permissions.

### What “high availability” means in this MVP

- **File data** is replicated across multiple Storage Nodes.
- Losing one Storage Node does not make a block unavailable if another healthy replica exists.
- The Coordinator is a centralized control-plane component. If it stops, metadata-dependent operations (such as new uploads and path resolution) are temporarily unavailable.
- The MVP does not promise Coordinator failover, consensus, or multi-region availability.

This is intentional. The primary demonstration is data replication and self-healing, not control-plane fault tolerance.

---

## 2. Scope

### Included

- One Coordinator instance.
- Multiple independently running Storage Nodes.
- A browser-based user vault and an admin dashboard.
- An HTTP API for metadata and control operations.
- TCP sockets for block transfers.
- Fixed-size file block splitting.
- Configurable replication factor, defaulting to `2`.
- Heartbeats and node failure detection.
- Automatic repair of under-replicated blocks.
- File and directory hierarchy.
- Basic authentication and owner-based permissions.
- Persistent metadata and block data.

### Out of scope

- Raft, Paxos, or any other consensus protocol.
- Multiple active Coordinators or automatic Coordinator failover.
- Erasure coding.
- Geographic replication.
- Deduplication, compression, and server-side encryption.
- Versioning, snapshots, and public sharing.
- Advanced load balancing and rack-aware placement.
- General distributed transactions.
- Native desktop or mobile clients.

---

## 3. High-Level Architecture

The system separates the **control plane** from the **data plane**.

- **Control plane:** The Coordinator manages the file hierarchy, users, permissions, block metadata, and replica locations.
- **Data plane:** The Coordinator streams file bytes between the browser and Storage Nodes over TCP. Browsers never connect to node ports directly, and file contents are not persisted by the Coordinator.

```mermaid
flowchart TB
    C[Browser / HTTP client]
    CO[Coordinator<br/>HTTP API + Blazor + Metadata]
    DB[(Metadata Database)]
    R[Replication Manager]
    S1[Storage Node 1]
    S2[Storage Node 2]
    S3[Storage Node 3]

    C -->|HTTP: metadata, upload, download| CO
    CO <--> DB
    CO --> R
    CO <-->|TCP: put/get blocks| S1
    CO <-->|TCP: put/get blocks| S2
    CO <-->|TCP: put/get blocks| S3
    S1 <-->|TCP: repair copy| S2
    S1 <-->|TCP: repair copy| S3
    S2 <-->|TCP: repair copy| S3
    S1 -->|heartbeat| CO
    S2 -->|heartbeat| CO
    S3 -->|heartbeat| CO
```

### Important architectural rule

The Coordinator must never receive or proxy the complete contents of a file. It orchestrates operations and provides clients with the information needed to communicate with Storage Nodes.

---

## 4. Main Components

### 4.1 Coordinator

An ASP.NET Core service hosting the HTTP API and metadata-management logic.

Responsibilities:

- Manage users and permissions.
- Manage files and directories.
- Represent file blocks in metadata.
- Select Storage Nodes for new replicas.
- Track block locations.
- Receive node heartbeats.
- Track Storage Node health.
- Detect under-replicated blocks.
- Schedule and track repair operations.
- Return Storage Node endpoints to clients.

The Coordinator does not handle file bytes.

### 4.2 Metadata Store

A relational database used exclusively by the Coordinator.

**MVP choice: SQLite**, to simplify local development and testing. Use EF Core for data access so the database can later be migrated to PostgreSQL.

Persist the following:

- Users.
- Files and directories.
- Blocks.
- Known Storage Nodes.
- Block replica locations.
- Upload and repair operations.
- Permissions.

Information that exists only in memory must never be treated as durable metadata.

### 4.3 Storage Node

An independent .NET process that can run on another machine or in a container.

Responsibilities:

- Listen for TCP connections.
- Receive and persist blocks.
- Send blocks to clients.
- Copy blocks to other Storage Nodes.
- Delete blocks when instructed by an authorized caller.
- Calculate and expose block checksums.
- Periodically send heartbeats to the Coordinator.
- Report its identity, endpoint, and available capacity.

Each node owns a local data directory:

```text
data/
  node-id
  blocks/
    0a/
      0a7f...blk
    3c/
      3c21...blk
  temp/
```

A block is identified by a globally unique `BlockId`. Its physical filename is derived from that identifier, not from the user's original filename.

### 4.4 Web Client and HTTP API

The Coordinator hosts the first official client: a Blazor Web App with a user vault and an admin
dashboard. Users register, browse folders, create folders, upload, download and delete files from
the browser.

The browser uses cookie-authenticated HTTP endpoints. The Coordinator exposes JWT-authenticated
`/api` routes for automation and tests. Uploads stream the request body to the Coordinator, which
spools it briefly, plans the blocks, writes them to the assigned nodes over TCP and completes the
upload. Downloads stream verified blocks from replicas back to the response.

---

## 5. Data Model

Use UUIDs for identifiers and UTC timestamps.

### User

| Field | Description |
|---|---|
| `Id` | User identifier |
| `Username` | Unique login name |
| `PasswordHash` | Password hash |
| `CreatedAt` | Creation timestamp |

### FileEntry

Represents a file in the virtual directory hierarchy.

| Field | Description |
|---|---|
| `Id` | File identifier |
| `OwnerId` | Owner |
| `ParentDirectoryId` | Parent directory |
| `Name` | Name in the directory hierarchy |
| `Size` | Original file size in bytes |
| `ContentHash` | SHA-256 hash of the complete file |
| `Status` | `Uploading`, `Available`, `Deleting`, or `Failed` |
| `CreatedAt` | Creation timestamp |

Constraint: a name must be unique within a directory for a given owner.

### DirectoryEntry

| Field | Description |
|---|---|
| `Id` | Directory identifier |
| `OwnerId` | Owner |
| `ParentDirectoryId` | Parent directory; nullable for the root |
| `Name` | Directory name |
| `CreatedAt` | Creation timestamp |

### Block

Represents a logical chunk of a file.

| Field | Description |
|---|---|
| `Id` | `BlockId` |
| `FileId` | Parent file |
| `Index` | Block position within the file |
| `Size` | Block size |
| `Checksum` | SHA-256 hash of the block contents |

Constraint: `(FileId, Index)` must be unique.

### BlockReplica

Represents a block stored on a Storage Node.

| Field | Description |
|---|---|
| `BlockId` | Block identifier |
| `StorageNodeId` | Node containing the replica |
| `State` | `Healthy`, `Suspected`, `Missing`, or `Copying` |
| `VerifiedAt` | Last successful verification timestamp |

Constraint: `(BlockId, StorageNodeId)` must be unique.

### StorageNode

| Field | Description |
|---|---|
| `Id` | Stable node identifier |
| `Host` | Advertised host/address |
| `TcpPort` | Transfer port |
| `Status` | `Healthy`, `Suspect`, `Offline`, or `Draining` |
| `LastHeartbeatAt` | Last received heartbeat |
| `CapacityBytes` | Reported total capacity |
| `UsedBytes` | Reported used capacity |

### UploadOperation

Tracks incomplete uploads and allows their state to be recovered.

| Field | Description |
|---|---|
| `Id` | Operation identifier |
| `FileId` | File being uploaded |
| `Status` | `Pending`, `Committing`, `Completed`, or `Failed` |
| `CreatedAt` | Creation timestamp |

---

## 6. Blocks and Replication

### Block size

Initial value: **4 MiB per block**, configurable.

A 10 MiB file produces three blocks:

- Block 0: 4 MiB.
- Block 1: 4 MiB.
- Block 2: 2 MiB.

The final block may be smaller. An empty file is represented by a file entry with no blocks.

### Replication factor

Default:

```text
ReplicationFactor = 2
```

Each block should have two copies on two distinct Storage Nodes. The same block must never have two replicas on the same node.

If the cluster does not have enough eligible nodes, the upload must not be marked `Available`. It may remain pending or fail with an explicit error.

### MVP placement strategy

The Coordinator selects nodes that:

1. Are in the `Healthy` state.
2. Have enough free space.
3. Do not already contain a replica of the block.
4. Have relatively low storage utilization.

No rack awareness or topology-aware placement is required in the MVP.

---

## 7. Communication Protocols

The system uses two protocols.

### 7.1 HTTP — Coordinator API

Used for metadata, authentication, allocation, and file lookup.

Indicative endpoints:

| Method | Endpoint | Description |
|---|---|---|
| `POST` | `/api/auth/register` | Create an account |
| `POST` | `/api/auth/login` | Obtain an access token |
| `POST` | `/api/directories` | Create a directory |
| `GET` | `/api/directories/{id}/children` | List directory contents |
| `POST` | `/api/files/upload/initiate` | Start an upload |
| `POST` | `/api/files/upload/{id}/complete` | Finalize an upload |
| `GET` | `/api/files/{id}` | Get file metadata |
| `GET` | `/api/files/{id}/download-plan` | Get blocks and replica locations |
| `DELETE` | `/api/files/{id}` | Delete a file |
| `GET` | `/api/cluster/nodes` | Get node status |

Cluster administration endpoints should be protected separately from regular user endpoints.

### 7.2 TCP — Storage Transfer Protocol

TCP carries block bytes. The protocol should be binary, versioned, and independent of the HTTP API.

Each message begins with a fixed-size header:

| Field | Size | Description |
|---|---:|---|
| `Magic` | 4 bytes | Protocol signature, e.g. `VLT1` |
| `Version` | 1 byte | Protocol version |
| `Command` | 1 byte | Command type |
| `RequestId` | 16 bytes | Correlation UUID |
| `PayloadLength` | 4 bytes | Payload length, unsigned big-endian |

The payload depends on the command. Implementations must read exactly the announced number of bytes: a TCP read is not guaranteed to return one complete message.

MVP commands:

| Command | Direction | Conceptual payload |
|---|---|---|
| `PUT_BLOCK` | Client → Node | BlockId, size, checksum, bytes |
| `GET_BLOCK` | Client → Node | BlockId |
| `DELETE_BLOCK` | Coordinator → Node | BlockId |
| `COPY_BLOCK` | Node → Node | BlockId, destination, checksum |
| `PING` | Client/Coordinator → Node | Empty |
| `RESPONSE` | Node → Caller | Result code, message, optional data |

The server must enforce a maximum payload size and validate lengths before allocating memory.

### Responses and errors

Minimum result codes:

- `OK`
- `NOT_FOUND`
- `ALREADY_EXISTS`
- `CHECKSUM_MISMATCH`
- `INVALID_REQUEST`
- `INSUFFICIENT_SPACE`
- `INTERNAL_ERROR`

The protocol must let clients distinguish an application-level error from an unexpected connection closure.

---

## 8. Core Workflows

### 8.1 File Upload

The Coordinator spools the request body only long enough to hash and split it, then relays each block to the assigned nodes.

```mermaid
sequenceDiagram
    participant Browser
    participant Coordinator
    participant NodeA as Storage Node A
    participant NodeB as Storage Node B
    participant DB as Metadata DB

    Browser->>Coordinator: PUT /api/files/upload (body)
    Coordinator->>Coordinator: Spool, hash and split into blocks
    Coordinator->>DB: Create FileEntry + UploadOperation + block metadata
    Coordinator->>Coordinator: Select replicas
    Coordinator->>DB: Persist the upload plan

    loop For each block
        Coordinator->>NodeA: PUT_BLOCK (bytes, checksum)
        NodeA-->>Coordinator: ACK
        Coordinator->>NodeB: PUT_BLOCK (bytes, checksum)
        NodeB-->>Coordinator: ACK
    end

    Coordinator->>DB: Verify ACKs and record replicas
    Coordinator->>DB: Mark file Available
    Coordinator-->>Browser: File metadata
```

Detailed steps:

1. The browser streams the file to `PUT /api/files/upload?path=`.
2. The Coordinator spools the body to a temporary file while computing the whole-file SHA-256, then validates the path and size.
3. The Coordinator creates an `Uploading` file entry, calculates the number of blocks, selects destinations and persists the plan.
4. The Coordinator reads each block from the temporary file and verifies its SHA-256 checksum.
5. The Coordinator sends each block to every assigned destination over TCP.
6. A Storage Node responds with `OK` only after the block has been persisted and its checksum validated.
7. The Coordinator submits the received acknowledgements to itself through `upload/complete`.
8. The Coordinator verifies that every block has the required number of replicas, then marks the file `Available`.

**Consistency rule:** a file must not become available until all required replicas have been acknowledged. If an upload partially fails, the file remains `Uploading` or becomes `Failed`; incomplete data can be cleaned up by a maintenance task.

For the MVP, the entire upload may fail if any required replica cannot be created. Fine-grained upload resumption can be added later.

### 8.2 File Download

1. The browser requests `GET /api/files/{id}/content`.
2. The Coordinator checks permissions and resolves the ordered block list and known replica locations.
3. For each block, the Coordinator tries a `Healthy` replica.
4. If the connection fails or the checksum is invalid, the Coordinator tries another replica.
5. The Coordinator streams the blocks to the response in index order.
6. The Coordinator verifies the complete file checksum against the stored metadata.

A download must not depend on a single Storage Node when multiple healthy replicas exist.

### 8.3 File Deletion

1. The Coordinator checks ownership and marks the file `Deleting`.
2. It sends a delete command to every node that stores a replica.
3. Nodes delete their local blocks and respond.
4. The Coordinator removes metadata after cleanup is complete.

If a node is offline, the Coordinator keeps a pending deletion task. It must not forget about blocks that still need to be removed.

---

## 9. Heartbeats and Failure Detection

Each Storage Node sends an HTTP heartbeat to the Coordinator every **2 seconds**.

A heartbeat contains at least:

- `NodeId`.
- Timestamp.
- Total capacity.
- Used capacity.
- Process status.

Initial policy:

| Time since last heartbeat | State |
|---|---|
| Less than 6 seconds | `Healthy` |
| 6–15 seconds | `Suspect` |
| More than 15 seconds | `Offline` |

These values must be configurable.

A suspect node is excluded from new uploads. An offline node is excluded from reads and placement. Heartbeat timeouts indicate suspicion; they do not prove that a machine has permanently failed.

When a node restarts, it registers with the same `NodeId`. The Coordinator can then compare the node's locally stored blocks with its metadata and reconcile their states.

---

## 10. Self-Healing — Automatic Replica Repair

Self-healing is the central feature of the demonstration.

### Principle

A periodic Coordinator background task examines available blocks and evaluates:

```text
HealthyReplicaCount(block) < ReplicationFactor
```

When a block has fewer healthy replicas than required, the Coordinator schedules a repair operation.

### MVP repair algorithm

1. Detect that a Storage Node is `Offline`.
2. Find all `BlockReplica` records associated with that node.
3. For each affected block, count its remaining healthy replicas.
4. If the count is below the configured replication factor:
   - Select a healthy source replica.
   - Select a healthy destination node that does not already contain the block.
   - Mark the repair operation as `Copying`.
   - Ask the source node to copy the block to the destination node.
   - The destination validates the checksum and persists the block.
   - The destination acknowledges the copy.
   - The Coordinator records the new replica as `Healthy`.
5. Retry later if no suitable source or destination is available.

```mermaid
flowchart TD
    A[Heartbeat timeout] --> B[Mark node Offline]
    B --> C[Find affected blocks]
    C --> D{Enough healthy replicas?}
    D -->|Yes| E[No repair required]
    D -->|No| F[Choose healthy source]
    F --> G{Source available?}
    G -->|No| H[Retry later]
    G -->|Yes| I[Choose destination node]
    I --> J{Destination available?}
    J -->|No| H
    J -->|Yes| K[Copy block over TCP]
    K --> L[Verify checksum]
    L --> M{Checksum valid?}
    M -->|No| H
    M -->|Yes| N[Persist new replica metadata]
    N --> O[Replication factor restored]
```

### Consistency and safety rules

- Never copy a block from an unhealthy source.
- Never count a copy as healthy before its acknowledgement and checksum validation.
- Never place two replicas of the same block on one node.
- Repair operations must be idempotent: retrying an operation must not create inconsistent copies.
- Limit concurrent repairs to avoid saturating the cluster.
- Do not immediately delete the metadata for a node merely because it becomes suspect.
- If no source replica survives, mark the block as lost and expose that state clearly.

### Expected behavior

With three Storage Nodes and a replication factor of two:

- Block A is stored on Node 1 and Node 2.
- Node 1 becomes unavailable.
- The Coordinator detects that Block A has only one healthy replica.
- The Coordinator asks Node 2 to copy Block A to Node 3.
- Node 3 validates and persists the block.
- The replication factor of two is restored.

The system cannot repair a block if all of its replicas have been lost.

---

## 11. Minimum Security Requirements

The MVP should include basic protections, even though it is not intended to be production-ready.

- User authentication using JWT.
- Passwords must be hashed with an appropriate password-hashing algorithm, never stored in plaintext.
- Every file and directory belongs to a user.
- Users may only read, modify, or delete their own resources.
- Administrative node commands must not be accessible to regular users.
- Storage Nodes must reject arbitrary commands; only defined protocol commands are allowed.
- The Coordinator must authenticate internal node operations using a cluster-specific shared secret.
- Enforce limits on block size, message size, connection count, and paths.
- Never accept a client-supplied local filesystem path. Clients provide a `BlockId`; the Storage Node constructs the physical path itself.
- Validate endpoints advertised by nodes to prevent misconfigured nodes from directing clients to unexpected destinations.

For demonstrations on an untrusted network, add TLS to HTTP and TCP communications before storing real documents.

---

## 12. .NET Solution Structure

Keep the solution organized around responsibilities:

```text
MiniVault.sln
│
├── src/
│   ├── MiniVault.Coordinator/
│   │   ├── Api/
│   │   │   ├── Auth/
│   │   │   ├── Files/
│   │   │   ├── Directories/
│   │   │   └── Cluster/
│   │   ├── Application/
│   │   │   ├── Uploads/
│   │   │   ├── Downloads/
│   │   │   ├── Replication/
│   │   │   └── NodeMonitoring/
│   │   ├── Components/
│   │   │   ├── Layout/
│   │   │   └── Pages/
│   │   ├── Domain/
│   │   │   ├── Files/
│   │   │   ├── Blocks/
│   │   │   ├── Nodes/
│   │   │   └── Users/
│   │   └── Infrastructure/
│   │       ├── Persistence/
│   │       └── StorageNodeClients/
│   │
│   ├── MiniVault.StorageNode/
│   │   ├── Tcp/
│   │   ├── Blocks/
│   │   ├── Heartbeat/
│   │   └── Configuration/
│   │
│   └── MiniVault.Protocol/
│       ├── Tcp/
│       ├── Messages/
│       └── Serialization/
│
└── tests/
    ├── MiniVault.UnitTests/
    ├── MiniVault.IntegrationTests/
    └── MiniVault.ClusterTests/
```

### Project responsibilities

- `MiniVault.Coordinator`: API, web app, business rules, persistence, and orchestration.
- `MiniVault.StorageNode`: local block storage and TCP server.
- `MiniVault.Protocol`: shared protocol types and serialization. It must not contain Coordinator business logic.
- `MiniVault.*Tests`: unit, integration, and multi-process cluster tests.

Do not create a project or abstraction for every class. This structure is a starting point, not a reason to multiply layers unnecessarily.

---

## 13. Recommended Technologies

| Concern | MVP choice |
|---|---|
| Runtime | .NET 11 |
| Language | C# |
| Coordinator API | ASP.NET Core Minimal APIs or Controllers |
| Metadata database | SQLite + EF Core |
| Data transfer | `System.Net.Sockets` |
| File I/O | `FileStream` with asynchronous operations |
| Hashing | `System.Security.Cryptography` — SHA-256 |
| Authentication | JWT Bearer |
| Configuration | `Microsoft.Extensions.Configuration` |
| Background workers | `BackgroundService` |
| Logging | `Microsoft.Extensions.Logging` |
| Unit tests | xUnit |
| Integration tests | `Microsoft.AspNetCore.Mvc.Testing` and Storage Node processes |
| Local environment | Docker Compose |

Prefer built-in .NET APIs before adding specialized libraries. Understanding TCP framing, block placement, and replica repair is part of the project's learning objectives.

---

## 14. Configuration

Example Coordinator configuration:

```json
{
  "Cluster": {
    "ReplicationFactor": 2,
    "BlockSizeBytes": 4194304,
    "HeartbeatIntervalSeconds": 2,
    "SuspectAfterSeconds": 6,
    "OfflineAfterSeconds": 15,
    "MaxConcurrentRepairs": 2
  }
}
```

Example Storage Node configuration:

```json
{
  "Node": {
    "NodeId": "stable-node-id",
    "AdvertisedHost": "storage-1",
    "TcpPort": 7001,
    "DataDirectory": "./data",
    "CoordinatorUrl": "http://coordinator:5000"
  }
}
```

Secrets must be supplied through environment variables or a secret manager. Never commit them to source control.

---

## 15. Testing and Demonstration Strategy

The project is considered a functional MVP when the following scenarios pass.

### Unit tests

- Split files into blocks, including files smaller than one block.
- Calculate and validate checksums.
- Select distinct nodes for replicas.
- Calculate healthy replica counts.
- Validate node state transitions.
- Validate upload state transitions.
- Enforce permissions.

### TCP protocol tests

- A complete message received across multiple TCP reads.
- Multiple messages received over one connection.
- Truncated payload.
- Invalid or excessively large payload length.
- Unknown command.
- Invalid checksum.
- Missing block.

### Integration tests

- Upload a single-block file.
- Upload a multi-block file.
- Download and verify the reconstructed file hash.
- Reject access to another user's file.
- Delete a file and clean up replicas.
- Restart a Storage Node and recover its local blocks.

### Essential cluster test

Environment: one Coordinator, three Storage Nodes, and one client.

1. Start the Coordinator and all three nodes.
2. Upload a file with a replication factor of two.
3. Verify that every block exists on two distinct nodes.
4. Abruptly stop one node that stores replicas.
5. Wait for failure detection.
6. Verify that the Coordinator identifies under-replicated blocks.
7. Verify that a surviving node copies those blocks to the third node.
8. Verify that the healthy replica count returns to two.
9. Download the file and compare its SHA-256 hash with the original.

Automate this test as much as possible. It is the project's primary demonstration.

### Metrics to expose during the demonstration

- Number of Storage Nodes by state.
- Total and used storage capacity.
- Number of files and blocks.
- Number of healthy replicas.
- Number of under-replicated blocks.
- Repairs in progress and completed.
- Failure detection time and repair duration.

---

## 16. Recommended Implementation Milestones

Build the system in executable increments. Do not start self-healing before basic block transfer and retrieval work.

### Milestone 1 — Single-node storage

- Define `BlockId`, commands, and TCP framing.
- Implement a Storage Node with `PUT_BLOCK`, `GET_BLOCK`, and `PING`.
- Persist blocks to disk.
- Add checksums and protocol tests.

**Result:** A client can upload and retrieve a block from one Storage Node.

### Milestone 2 — Coordinator and metadata

- Create the API and SQLite database.
- Add users, directories, files, blocks, and nodes.
- Implement Storage Node registration and heartbeats.
- Add block allocation to a Storage Node.

**Result:** The Coordinator knows where a block should be stored.

### Milestone 3 — Distributed upload and download

- Implement the upload plan.
- Transfer blocks directly from the client to Storage Nodes.
- Record replicas after acknowledgement.
- Implement download plans and fallback to another replica.
- Add the complete-file hash.

**Result:** A multi-block file can be uploaded and downloaded across multiple nodes.

### Milestone 4 — Replication and self-healing

- Add the replication factor.
- Add `COPY_BLOCK` between Storage Nodes.
- Implement `Healthy` / `Suspect` / `Offline` detection.
- Detect under-replicated blocks.
- Automatically repair blocks from healthy replicas.

**Result:** The essential cluster test passes after abruptly stopping a node.

### Milestone 5 — Directory hierarchy, permissions, and polish

- Complete `mkdir`, `ls`, and `delete`.
- Enforce owner-based permissions.
- Add cleanup for incomplete uploads.
- Add useful metrics and logs.
- Document startup with Docker Compose.

**Result:** A repeatable end-to-end demonstration.

---

## 17. Technical Decisions and Known Limitations

1. **Single Coordinator:** A deliberate simplification that avoids consensus and keeps the project achievable. It is a control-plane single point of failure.
2. **SQLite initially:** Suitable for a local MVP. PostgreSQL can be adopted later without changing the domain model.
3. **Full block replication:** Every block is copied in full to multiple nodes. There is no erasure coding.
4. **Coordinator-mediated upload:** The browser uploads to the Coordinator, which streams each block to every assigned destination. This keeps node ports private and lets the web app reuse cookie authentication, at the cost of routing upload and download bandwidth through the Coordinator.
5. **Node-to-node repair:** Repair traffic does not pass through the Coordinator.
6. **Heartbeat timeouts:** A network partition can look like a machine failure. `Suspect` and `Offline` states make this uncertainty explicit.
7. **No absolute durability guarantee:** A replication factor of two protects against one node failure under the expected conditions, not simultaneous loss of every copy.
8. **Simplified upload commit:** Node acknowledgements and Coordinator finalization are sufficient for the MVP. Distributed transactions and advanced commit protocols are out of scope.

---

## 18. MVP Definition of Done

The MVP is complete when the following workflow can be demonstrated from the web interface:

- Create an account and a directory hierarchy.
- Upload a file split into blocks.
- Verify that every block has two replicas on distinct Storage Nodes.
- Download the file and verify its integrity.
- Abruptly stop a Storage Node.
- Detect that the node is unavailable.
- Automatically replicate the affected blocks to another node.
- Download the file again and verify that it is identical to the original.

**Highest priority:** Keep this workflow reliable with three Storage Nodes before adding optimizations or more advanced distributed-systems mechanisms.
