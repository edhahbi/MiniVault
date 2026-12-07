# MiniVault

MiniVault is a small distributed file-storage system built with .NET 11. A **Coordinator** keeps
metadata in SQLite, while **Storage Nodes** keep fixed-size, replicated block replicas on local
disk. Clients upload and download through the Coordinator's HTTP API and move block data directly
to and from nodes over a compact binary TCP protocol.

The repository also contains an admin dashboard, a command-line client, and unit, integration and
cluster test suites.

## Features

- Fixed **4 MiB** blocks with SHA-256 checksums for every block and every file.
- **Replication factor 2**, placed on distinct nodes.
- Direct client-to-node TCP block transfer (`VLT1` protocol).
- Heartbeats, suspect/offline detection, and automatic background repair.
- Idempotent upload completion and retrying replica deletion.
- Per-user directories and files; users cannot see or delete each other's data.
- JWT bearer authentication for the API and cookie authentication for the dashboard.
- Blazor Web App admin dashboard with live SignalR updates and Chart.js charts.
- CLI with persistent sessions for login, directories, upload, download, delete and status.

## Architecture

```
                       HTTP (JWT)                  HTTP + SignalR (cookie)
  +---------+  --------------------------->  +---------------------------+
  |   CLI   |                                |       Coordinator         |
  +---------+                                |  ASP.NET Core + Blazor    |
       |                                     |  SQLite metadata          |
       |  TCP PutBlock / GetBlock            |  JWT + cookie auth        |
       |                                     |  monitor / repair / GC    |
       |                                     +---------------------------+
       |                                        |          |          |
       |  direct block transfer                 | register | heartbeat| CopyBlock
       v                                        v          v          v
  +----------+   +----------+   +----------+
  |  node 1  |   |  node 2  |   |  node 3  |
  |  blocks  |   |  blocks  |   |  blocks  |
  +----------+   +----------+   +----------+
```

The Coordinator never stores file content. It plans replica placement, records metadata and
replica state, and coordinates repairs. Data flows directly between the CLI and the Storage Nodes,
and between nodes during repair.

## Repository layout

| Path | Purpose |
|---|---|
| `src/MiniVault.Protocol` | Binary protocol, shared HTTP DTOs and enums |
| `src/MiniVault.Coordinator` | Metadata API, dashboard, background services, SQLite/EF Core |
| `src/MiniVault.StorageNode` | TCP block server, local block store, heartbeats |
| `src/MiniVault.Cli` | Command-line client |
| `tests/MiniVault.UnitTests` | Protocol framing, checksums, placement and validation |
| `tests/MiniVault.IntegrationTests` | In-process Coordinator + 3 nodes, API and dashboard workflows |
| `tests/MiniVault.ClusterTests` | Failure detection, automatic repair and failover download |
| `tests/MiniVault.TestSupport` | Shared in-process cluster fixture |
| `scripts/demo.sh` | End-to-end local demo |
| `docker-compose.yml` | Coordinator, three nodes and a CLI container |

## Quick start with Docker Compose

Requires Docker with Compose v2.

```bash
docker compose up -d --build
```

The dashboard is available at <http://localhost:8080/login>. The default admin credentials in
Compose are `admin` / `minivault-admin`; override them with environment variables:

```bash
MINIVAULT_ADMIN_PASSWORD='change-me' \
MINIVAULT_JWT_SIGNING_KEY='a-random-signing-key-at-least-32-chars' \
MINIVAULT_CLUSTER_SECRET='a-random-cluster-secret' \
docker compose up -d --build
```

Run CLI commands inside the Compose network (the session is kept in a named volume):

```bash
docker compose run --rm cli register --username demo --password demo-password-123
docker compose run --rm cli mkdir /documents
docker compose run --rm cli upload /demo/hello.txt /documents/hello.txt
docker compose run --rm cli ls /documents
docker compose run --rm cli download /documents/hello.txt /demo/hello-out.txt
docker compose run --rm cli status
docker compose run --rm cli delete /documents/hello.txt
```

The `demo/` directory is mounted at `/demo` in the CLI container. Stop and remove the cluster with:

```bash
docker compose down -v
```

> The Compose file is intended for local development. It exposes the dashboard over plain HTTP and
> uses development-friendly defaults; put it behind TLS and real secrets before exposing it.

## Local development

Requirements: the .NET 11 SDK. The repository pins the SDK through `global.json` and uses central
package management.

```bash
dotnet build MiniVault.slnx
dotnet test MiniVault.slnx
```

Start a Coordinator in Development mode (this enables the development JWT key, admin password and
cluster secret from `appsettings.Development.json`):

```bash
ASPNETCORE_ENVIRONMENT=Development \
  dotnet run --project src/MiniVault.Coordinator --urls http://127.0.0.1:5099
```

Start three Storage Nodes in separate terminals:

```bash
ASPNETCORE_ENVIRONMENT=Development \
  Node__NodeId=00000000-0000-0000-0000-000000000001 \
  Node__AdvertisedHost=127.0.0.1 \
  Node__TcpPort=7101 \
  Node__DataDirectory=/tmp/minivault-node1 \
  Node__CoordinatorUrl=http://127.0.0.1:5099 \
  Node__ClusterSecret=minivault-dev-cluster-secret \
  Node__HeartbeatIntervalSeconds=1 \
  dotnet run --project src/MiniVault.StorageNode
```

Repeat with node id `...002` / port `7102` and `...003` / port `7103`, using distinct data
directories.

Then use the CLI:

```bash
dotnet run --project src/MiniVault.Cli -- \
  register --username demo --password demo-password-123 \
  --server http://127.0.0.1:5099

dotnet run --project src/MiniVault.Cli -- mkdir /documents
dotnet run --project src/MiniVault.Cli -- upload ./report.pdf /documents/report.pdf
dotnet run --project src/MiniVault.Cli -- download /documents/report.pdf ./report-downloaded.pdf
dotnet run --project src/MiniVault.Cli -- status
```

The CLI resolves the Coordinator in this order: `--server`, `MINIVAULT_COORDINATOR`, the saved
session, then `http://localhost:5000`. Sessions are stored in `~/.minivault/session.json`; set
`MINIVAULT_SESSION` to use a different file.

### One-command demo

```bash
./scripts/demo.sh
```

The script builds the solution, starts a Coordinator and three nodes on ports `5099` and
`7101`–`7103`, registers a user, uploads and verifies a 9 MiB file, deletes it, and shuts the
cluster down. Logs and generated files are kept in a temporary directory printed at the end.

## CLI commands

| Command | Description |
|---|---|
| `register -u <user> -p <password>` | Create an account and save a session token |
| `login -u <user> -p <password>` | Sign in and save a session token |
| `logout` | Forget the saved token |
| `mkdir <path>` | Create a directory; the parent directory must already exist |
| `ls [path]` | List a directory (default `/`) |
| `upload <localPath> [remotePath]` | Upload a file as replicated blocks |
| `download <remotePath> [localPath]` | Download from replicas, verifying checksums |
| `delete <path>` | Delete a file and enqueue replica deletion |
| `status` | Show the signed-in account and cluster health |

Global option: `-s, --server <url>` overrides the Coordinator URL.

## Dashboard

The dashboard is part of the Coordinator project and uses Blazor Web App with Interactive Server
rendering, Bootstrap 5, Lucide icons, SignalR and Chart.js.

| Page | Contents |
|---|---|
| `/` | Cluster health, capacity, files, blocks, replicas, recent repairs |
| `/nodes` | Node status, capacity, last heartbeat, stored blocks |
| `/files` | File browser with block and replica details |
| `/replication` | Under-replicated and lost blocks, repair history |

The dashboard is read-only and requires an **Admin** account. Log in at `/login`; the cookie is
valid for eight hours. The SignalR hub is exposed at `/hubs/dashboard`.

## HTTP API

All `/api` routes except node registration and heartbeats require a JWT bearer token. Admin-only
routes require the `Admin` role.

| Method | Route | Description |
|---|---|---|
| `POST` | `/api/auth/register` | Register a user and return a token |
| `POST` | `/api/auth/login` | Sign in and return a token |
| `GET` | `/api/auth/me` | Current user |
| `POST` | `/api/directories` | Create a directory |
| `GET` | `/api/directories/by-path?path=` | Resolve a directory by path |
| `GET` | `/api/directories/{id}/children` | List a directory |
| `GET` | `/api/files/by-path?path=` | File metadata by path |
| `GET` | `/api/files/{id}` | File metadata, blocks and replicas |
| `GET` | `/api/files/{id}/download-plan` | Replica read plan |
| `POST` | `/api/files/upload/initiate` | Plan block placement |
| `POST` | `/api/files/upload/{id}/complete` | Complete an upload with replica acknowledgements |
| `DELETE` | `/api/files/{id}` | Delete metadata and enqueue replica deletion |
| `POST` | `/api/cluster/nodes/register` | Node registration (cluster secret) |
| `POST` | `/api/cluster/nodes/heartbeat` | Node heartbeat (cluster secret) |
| `GET` | `/api/cluster/summary` | Authenticated cluster summary |
| `GET` | `/api/cluster/status` | Admin cluster status |
| `GET` | `/api/cluster/nodes` | Admin node list |
| `GET` | `/api/cluster/metrics` | Admin metrics and recent repairs |
| `GET` | `/api/cluster/repairs` | Admin repair history |
| `GET` | `/api/cluster/under-replicated` | Admin under-replicated blocks |

Node operations authenticate with the `X-Cluster-Secret` header. The OpenAPI document is mapped at
`/openapi/v1.json` in Development.

## Configuration

Coordinator settings live under `ConnectionStrings`, `Cluster`, `Jwt` and `Admin` in
`appsettings.json`. Empty secrets are rejected at startup. Configure them with environment
variables (double underscores separate sections) or user secrets:

| Setting | Meaning |
|---|---|
| `ConnectionStrings__Default` | SQLite connection string |
| `Cluster__SharedSecret` | Shared secret for node registration and heartbeats |
| `Cluster__ReplicationFactor` | Replica count per block (default `2`) |
| `Cluster__BlockSizeBytes` | Block size (default `4194304`) |
| `Cluster__HeartbeatIntervalSeconds` | Expected heartbeat period |
| `Cluster__SuspectAfterSeconds` | Silence before a node becomes suspect |
| `Cluster__OfflineAfterSeconds` | Silence before a node becomes offline |
| `Cluster__MaxFileSizeBytes` | Maximum accepted file size |
| `Jwt__SigningKey` | JWT HMAC key, at least 32 characters |
| `Admin__Username` / `Admin__Password` | Seeded dashboard administrator |

Storage node settings live under `Node`:

| Setting | Meaning |
|---|---|
| `Node__NodeId` | Stable node identity (GUID); generated if empty |
| `Node__AdvertisedHost` / `Node__TcpPort` | Address returned to clients and peers |
| `Node__DataDirectory` | Local block storage root |
| `Node__CoordinatorUrl` | Coordinator base URL |
| `Node__ClusterSecret` | Must match `Cluster__SharedSecret` |
| `Node__CapacityBytes` | Reported capacity |
| `Node__HeartbeatIntervalSeconds` | Heartbeat period |

## How it works

**Upload.** The CLI hashes the file and calls `POST /api/files/upload/initiate`. The Coordinator
validates the path and size, computes the fixed-size block count, chooses replicas on distinct
healthy nodes, and persists the plan with `Pending` replicas. The CLI splits the file and writes
each block directly to its assigned nodes with `PutBlock`, collecting acknowledgements.
`POST .../complete` marks the file `Available` only when every assigned replica has acknowledged.
Repeating `complete` on an already completed upload is idempotent; an incomplete upload returns
`409`.

**Download.** The Coordinator returns a download plan with ordered blocks and replica endpoints.
The CLI tries replicas until a block checksum matches, then verifies the whole-file SHA-256 before
reporting success.

**Failure detection and repair.** Nodes send heartbeats. `NodeMonitorService` marks nodes suspect
and offline after the configured thresholds. `RepairBackgroundService` finds blocks with fewer than
the replication factor healthy replicas and copies a block from a healthy source to a healthy
destination using the node-to-node `CopyBlock` command. Repairs are recorded and exposed through
the metrics API and dashboard.

**Deletion.** File and block metadata are removed immediately, while replica deletion work is
written to a pending-deletion queue. `CleanupBackgroundService` retries node deletions, so a
temporarily offline node cannot leave metadata behind.

**Storage layout.** Each node stores a block at
`<dataDirectory>/blocks/<first-two-hex>/<block-id:N>.blk`. Nodes scan this tree at startup, so a
restart recovers persisted blocks. Registration reconciles the reported block IDs with the
Coordinator's replica records.

## Protocol

The block protocol uses a 26-byte header with the `VLT1` magic, version, command, payload length
and request id. Integers are big-endian. Commands are `PutBlock`, `GetBlock`, `DeleteBlock`,
`CopyBlock`, `Ping` and `Response`. Payloads carry the block id, SHA-256 checksum and block bytes;
the default maximum payload is 8 MiB. See `src/MiniVault.Protocol` for the framing, message types
and shared contracts.

## Tests

```bash
dotnet test MiniVault.slnx
```

The suite currently contains 37 tests:

- **29 unit tests** for framing, checksums, placement, validation and protocol behavior.
- **7 integration tests** running a real Coordinator and three in-process nodes against temporary
  SQLite and block directories: single/multi-block upload, empty files, ownership isolation,
  deletion, restart recovery and dashboard login.
- **1 cluster test** that stops a node, waits for failure detection and automatic repair, and
  verifies a failover download still matches the original content.

## Limitations

MiniVault is an MVP and deliberately small:

- One Coordinator; there is no coordinator high-availability or consensus.
- Replication factor is fixed at 2 in the default configuration.
- No encryption at rest, per-block deduplication or erasure coding.
- The Compose setup terminates plain HTTP; production deployments need TLS and secret management.
- SQLite is suitable for a single Coordinator; a larger deployment would move metadata to a
  server database.
