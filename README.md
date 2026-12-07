# MiniVault

MiniVault is a small distributed file-storage system built with .NET 11. A **Coordinator** keeps
metadata in SQLite, while **Storage Nodes** keep fixed-size, replicated block replicas on local
disk. Users work in a browser: the Coordinator's web app streams uploads to the nodes and
downloads from their replicas over a compact binary TCP protocol.

The repository also contains an admin dashboard and unit, integration and cluster test suites.

## Features

- Fixed **4 MiB** blocks with SHA-256 checksums for every block and every file.
- **Replication factor 2**, placed on distinct nodes.
- Web app with account registration, sign-in and an admin dashboard.
- Server-side block streaming: the browser only talks to the Coordinator; Storage Nodes stay on
  the private TCP network.
- Heartbeats, suspect/offline detection, and automatic background repair.
- Idempotent upload completion and retrying replica deletion.
- Per-user directories and files; users cannot see or delete each other's data.
- JWT bearer authentication for the API and cookie authentication for the web app.
- Blazor Web App admin dashboard with live SignalR updates and Chart.js charts.

## Architecture

```
                       HTTP + SignalR (cookie)
  +-----------+  ----------------------------->  +---------------------------+
  |  Browser  |                                  |       Coordinator         |
  |  user app |  <-----------------------------  |  ASP.NET Core + Blazor    |
  +-----------+   streamed uploads/downloads     |  SQLite metadata          |
                                                 |  JWT + cookie auth        |
                                                 |  monitor / repair / GC    |
                                                 +---------------------------+
                                                    |          |          |
                                                    | register | heartbeat| CopyBlock
                                                    v          v          v
                                                 +----------+ +----------+ +----------+
                                                 |  node 1  | |  node 2  | |  node 3  |
                                                 |  blocks  | |  blocks  | |  blocks  |
                                                 +----------+ +----------+ +----------+
```

The Coordinator never keeps file content. An upload is spooled to a temporary file only long
enough to hash and split it, then each block is written to its assigned nodes. Downloads read
blocks from the replicas and verify their checksums before streaming them to the browser. Repair
traffic flows directly between nodes.

## Repository layout

| Path | Purpose |
|---|---|
| `src/MiniVault.Protocol` | Binary protocol, shared HTTP DTOs and enums |
| `src/MiniVault.Cli` | Interactive command-line client for the Coordinator API |
| `src/MiniVault.Coordinator` | Web app, admin dashboard, metadata API, background services, SQLite/EF Core |
| `src/MiniVault.StorageNode` | TCP block server, local block store, heartbeats |
| `tests/MiniVault.UnitTests` | Protocol framing, checksums, placement and validation |
| `tests/MiniVault.IntegrationTests` | In-process Coordinator + 3 nodes, API, web app and dashboard workflows |
| `tests/MiniVault.ClusterTests` | Failure detection, automatic repair and failover download |
| `tests/MiniVault.TestSupport` | Shared in-process cluster fixture and HTTP test client |
| `scripts/demo.sh` | End-to-end local demo over the HTTP API |
| `docker-compose.yml` | Coordinator and three Storage Nodes |
| `minivault-monitoring/` | Self-hosted monitoring stack (Prometheus, Loki, Grafana, Alloy) |

## Quick start with Docker Compose

Requires Docker with Compose v2.

```bash
docker compose up -d --build
```

Then open:

- **Admin console:** <http://localhost:8080/admin> — the default Compose admin is
  `admin` / `minivault-admin`.
- **Create an account:** <http://localhost:8080/register>.

Override the development defaults with environment variables:

```bash
MINIVAULT_ADMIN_PASSWORD='change-me' \
MINIVAULT_JWT_SIGNING_KEY='a-random-signing-key-at-least-32-chars' \
MINIVAULT_CLUSTER_SECRET='a-random-cluster-secret' \
docker compose up -d --build
```

Stop and remove the cluster with:

```bash
docker compose down -v
```

> The Compose file is intended for local development. It exposes the web app over plain HTTP and
> uses development-friendly defaults; put it behind TLS and real secrets before exposing it.

## Monitoring

MiniVault ships a small self-hosted monitoring stack for the Coordinator and Storage Nodes:
**Prometheus** stores metrics, **Loki** stores logs, **Grafana** provides dashboards and alerting,
and a **Grafana Alloy** collector agent runs on each monitored Linux machine.

The monitoring stack is its own Compose project:

```bash
cd minivault-monitoring
cp .env.example .env   # then set GRAFANA_ADMIN_PASSWORD
docker compose up -d
```

Then open:

- Grafana: <http://localhost:3000> — admin / password from `.env`
- Prometheus: <http://localhost:9090>
- Loki readiness: <http://localhost:3100/ready>

Prometheus runs with `--web.enable-remote-write-receiver` so Alloy agents can push host metrics to
it. Loki keeps logs for seven days (compactor-managed retention). Grafana is provisioned with the
Prometheus and Loki data sources automatically, plus the MiniVault host metrics dashboard from
`minivault-monitoring/grafana/provisioning/dashboards/`.

### Collect host metrics and logs with Alloy

Install Grafana Alloy as a native service on each monitored Linux machine (the Coordinator host and
every Storage Node) and point it at the monitoring host:

```bash
sudo cp minivault-monitoring/alloy/config.alloy /etc/alloy/config.alloy
sudo systemctl restart alloy
sudo systemctl enable alloy
```

Replace `MONITORING_HOST` and `HOST_LABEL` in the Alloy config. Alloy pushes scraped host metrics
via the Prometheus remote write receiver and forwards system and application logs to Loki. Keep the
agents on a private network; do not expose ports 9090 / 3100 publicly.

### Verify and alert

- In Prometheus, check the `up` query, then verify host metrics such as
  `node_cpu_seconds_total`, `node_memory_MemAvailable_bytes`, `node_filesystem_size_bytes`,
  `node_disk_read_bytes_total` and `node_network_receive_bytes_total`.
- In Grafana **Explore**, query Loki with `{job="minivault"}` for application logs or
  `{job="system"}` for syslog/auth logs, and filter with `|= "error"`.

Create a disk usage alert from the Prometheus data source, e.g. the `HostRootDiskUsageHigh` rule
(based on `node_filesystem_avail_bytes` / `node_filesystem_size_bytes` for the root filesystem,
firing above 90% with a 5m pending period and 1m evaluation interval).

### Retention and limits

- Prometheus: 15 days of metrics (`--storage.tsdb.retention.time=15d`).
- Loki: 7 days of logs (`retention_period: 168h`).

See `minivault-monitoring/` for the Compose file, Prometheus/Loki/Grafana configurations and the
Alloy agent config.

> The monitoring stack is a learning/MVP deployment, not a hardened production deployment. Keep the
> monitoring network private; Loki and Prometheus do not provide a complete authentication boundary
> by default.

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

Then open the admin console at <http://127.0.0.1:5099/admin> with `admin` / `minivault-admin`
in Development, or create an account at <http://127.0.0.1:5099/register>.

### One-command demo

```bash
./scripts/demo.sh
```

The script builds the solution, starts a Coordinator and three nodes on ports `5099` and
`7101`–`7103`, registers a user through the HTTP API, uploads and verifies a 9 MiB file, deletes
it, and shuts the cluster down. Logs and generated files are kept in a temporary directory printed
at the end.

## Using MiniVault

| Page | Contents |
|---|---|
| `/register` | Create a new account |
| `/login` | Sign in to the web app |
| `/admin` | Admin cluster overview |
| `/admin/nodes` | Node status, capacity, last heartbeat, stored blocks |
| `/admin/files` | File browser with block and replica details |
| `/admin/replication` | Under-replicated and lost blocks, repair history |

Admin pages require the **Admin** role; a signed-in non-admin who opens one is sent to
`/access-denied`. The cookie is valid for eight hours, and the dashboard hub is exposed at
`/hubs/dashboard`.

## Interactive CLI

`src/MiniVault.Cli` is an interactive shell over the Coordinator API. It keeps a session, a
current vault directory and a prompt, and it can also run a single command from the arguments.

```bash
dotnet run --project src/MiniVault.Cli -- --server http://127.0.0.1:5099
```

```text
MiniVault interactive CLI
Server:    http://127.0.0.1:5099
Signed in: not signed in
Type 'help' for commands, 'exit' to quit.
minivault:/> register demo
Password:
Created account and signed in as demo at http://127.0.0.1:5099.
demo@minivault:/> mkdir /documents
demo@minivault:/> cd /documents
demo@minivault:/documents> put ./report.pdf
Uploading report.pdf (2.5 MiB) to /documents/report.pdf
Uploaded /documents/report.pdf (2.5 MiB, 1 block(s), 2 replica(s)) in 0.4s.
demo@minivault:/documents> ls
demo@minivault:/documents> get report.pdf ./report-downloaded.pdf
demo@minivault:/documents> rm report.pdf
demo@minivault:/documents> status
demo@minivault:/documents> exit
```

| Command | Description |
|---|---|
| `register <user> [password]` | Create an account and sign in |
| `login <user> [password]` | Sign in and save the session |
| `logout` | Forget the saved session |
| `whoami` / `status` | Show the account and cluster health |
| `cd [path]` / `pwd` | Change or print the working directory |
| `ls [path]` / `mkdir <path>` | List or create directories |
| `put <local> [remote]` | Upload a file (`upload` is an alias) |
| `get <remote> [local]` | Download a file (`download` is an alias) |
| `rm <path>` | Delete a file (`delete` is an alias) |
| `info <path>` | Show file or directory metadata |
| `connect [url]` | Show or change the Coordinator URL |
| `help` / `exit` | Show help or leave the shell |

A command passed as arguments runs once and exits:

```bash
dotnet run --project src/MiniVault.Cli -- --server http://127.0.0.1:5099 ls /documents
```

The Coordinator URL is resolved from `--server`, `MINIVAULT_COORDINATOR`, the saved session, then
`http://localhost:5000`. The session is stored in `~/.minivault/session.json`; set
`MINIVAULT_SESSION` to use another file.

## HTTP API

All `/api` routes except node registration and heartbeats require a JWT bearer token. Admin-only
routes require the `Admin` role. The web app uses the same routes with its authentication cookie.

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
| `PUT` | `/api/files/upload?path=` | Stream a request body into blocks and complete the upload |
| `POST` | `/api/files/upload/initiate` | Plan block placement |
| `POST` | `/api/files/upload/{id}/complete` | Complete an upload with replica acknowledgements |
| `GET` | `/api/files/{id}/content` | Stream a file from its replicas |
| `DELETE` | `/api/files/{id}` | Delete metadata and enqueue replica deletion |
| `POST` | `/api/cluster/nodes/register` | Node registration (cluster secret) |
| `POST` | `/api/cluster/nodes/heartbeat` | Node heartbeat (cluster secret) |
| `GET` | `/api/cluster/summary` | Authenticated cluster summary |
| `GET` | `/api/cluster/status` | Admin cluster status |
| `GET` | `/api/cluster/nodes` | Admin node list |
| `GET` | `/api/cluster/metrics` | Admin metrics and recent repairs |
| `GET` | `/api/cluster/repairs` | Admin repair history |
| `GET` | `/api/cluster/under-replicated` | Admin under-replicated blocks |

Upload from a shell without the browser:

```bash
TOKEN=$(curl -sS -X POST http://127.0.0.1:5099/api/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"username":"demo","password":"demo-password-123"}' \
  | grep -o '"accessToken":"[^"]*"' | cut -d'"' -f4)

curl -X PUT "http://127.0.0.1:5099/api/files/upload?path=%2Freport.bin" \
  -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/octet-stream" \
  --data-binary @./report.pdf
```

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
| `Admin__Username` / `Admin__Password` | Seeded administrator |

Storage node settings live under `Node`:

| Setting | Meaning |
|---|---|
| `Node__NodeId` | Stable node identity (GUID); generated if empty |
| `Node__AdvertisedHost` / `Node__TcpPort` | Address returned to the Coordinator and peers |
| `Node__DataDirectory` | Local block storage root |
| `Node__CoordinatorUrl` | Coordinator base URL |
| `Node__ClusterSecret` | Must match `Cluster__SharedSecret` |
| `Node__CapacityBytes` | Reported capacity |
| `Node__HeartbeatIntervalSeconds` | Heartbeat period |

## How it works

**Upload.** The browser posts the file to `PUT /api/files/upload?path=`. The Coordinator spools the
request body to a temporary file while computing its SHA-256, then calls
`POST /api/files/upload/initiate`. It writes each planned block to its assigned nodes with
`PutBlock`, collects acknowledgements and calls `POST .../complete`. The file becomes `Available`
only when every assigned replica has acknowledged. Repeating `complete` on an already completed
upload is idempotent; an incomplete upload returns `409`.

**Download.** The Coordinator resolves a download plan with ordered blocks and replica endpoints,
tries replicas until a block checksum matches, and streams the verified bytes to the response.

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

The suite currently contains 38 tests:

- **29 unit tests** for framing, checksums, placement, validation and protocol behavior.
- **8 integration tests** running a real Coordinator and three in-process nodes against temporary
  SQLite and block directories: single/multi-block upload, empty files, ownership isolation,
  deletion, restart recovery, dashboard login and admin access control.
- **1 cluster test** that stops a node, waits for failure detection and automatic repair, and
  verifies a failover download still matches the original content.

## Limitations

MiniVault is an MVP and deliberately small:

- One Coordinator; there is no coordinator high-availability or consensus.
- Replication factor is fixed at 2 in the default configuration.
- Browser uploads and downloads pass through the Coordinator, which bounds throughput.
- No encryption at rest, per-block deduplication or erasure coding.
- The Compose setup terminates plain HTTP; production deployments need TLS and secret management.
- SQLite is suitable for a single Coordinator; a larger deployment would move metadata to a
  server database.
