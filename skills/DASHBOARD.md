# MiniVault Admin Dashboard — Implementation Stack

Implement the admin dashboard using the following stack:

- **Framework:** ASP.NET Core Blazor Web App
- **Render mode:** Interactive Server
- **Styling:** Bootstrap 5 with a small custom CSS file
- **Icons:** Lucide Icons
- **Real-time communication:** ASP.NET Core SignalR
- **Charts:** Chart.js
- **Persistence:** Existing EF Core + SQLite database

## Architectural constraints

1. Keep the dashboard inside `MiniVault.Coordinator`.
2. Do not create a separate frontend project.
3. Do not introduce React, Node.js, or another backend.
4. Reuse existing application services and domain models.
5. SignalR broadcasts events; the Coordinator remains the source of truth.
6. Fetch an initial dashboard snapshot when the page loads and reconnect.
7. Keep the first version read-only.
8. Protect all dashboard pages and SignalR connections with admin authorization.
9. Avoid unnecessary abstractions, state-management libraries, and frontend dependencies.

## UI requirements

Build four pages:

- Overview: cluster health, capacity, node count, recent activity.
- Storage Nodes: node status, heartbeat, capacity and stored blocks.
- Files: file metadata, blocks, checksums and replica locations.
- Replication: under-replicated blocks and live repair activity.

Prioritize a functional, minimal, responsive dashboard over visual complexity.

## Completion criteria

An administrator can open the dashboard, see the current cluster state, and observe a Storage Node transitioning from Healthy to Offline and the resulting replication repair activity without manually refreshing the page.
