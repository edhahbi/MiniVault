# MiniVault Monitoring Stack

A small, self-hosted monitoring stack that runs as an **overlay** on the application's
`docker-compose.yml`. It is deliberately independent of MiniVault itself: the Coordinator keeps
detecting and repairing replicas; this stack only observes and alerts.

| Component | Responsibility |
|---|---|
| **Prometheus** | Scrapes metrics and stores 15 days of history |
| **Grafana** | Dashboards **and alert rules** (built-in alerting); provisioned data source and a *MiniVault Health* dashboard |
| **node-exporter** | Host metrics: CPU, RAM, disk, disk I/O, network |
| **cAdvisor** | Per-container metrics for every container in the Compose project |
| **blackbox-exporter** | Probes MiniVault itself: Coordinator `/health/live` and node TCP port `7001` |

There is deliberately **no separate Alertmanager**: alert rules are evaluated by Grafana's
built-in alerting and delivered through Grafana contact points.

## Start it

From the repository root — the application and the monitoring stack in one command:

```bash
docker compose -f docker-compose.yml -f monitoring/docker-compose.monitoring.yml up -d
```

Both Compose files read a `.env` file from the repository root and require it — secrets and
the `MINIVAULT_SMTP_*` values have no built-in defaults. Create it before the first start
(application secrets in the root `README.md`, SMTP values in *Alert delivery* below).

The overlay only **adds** services; it does not change the Coordinator or Storage Nodes. It works
whether the application was started with the plain `docker-compose.yml` or with the overlay,
because the monitoring containers join both their own `monitoring` network and the application's
`default` network.

Then open:

| Service | URL | Credentials |
|---|---|---|
| Grafana | <http://127.0.0.1:3000> | `admin` / `minivault-grafana` |
| Prometheus | <http://127.0.0.1:9090> | none |

Override the Grafana password with `MINIVAULT_GRAFANA_PASSWORD` when starting:

```bash
MINIVAULT_GRAFANA_PASSWORD='change-me' \
  docker compose -f docker-compose.yml -f monitoring/docker-compose.monitoring.yml up -d
```

Stop everything with `docker compose down`; add `-v` to also delete the metrics, alert and
dashboard volumes.

## What is monitored

- **All scrape targets** — `up == 0` for 2 minutes raises `ScrapeTargetDown`.
- **Coordinator liveness** — blackbox HTTP probe of `/health/live` (anonymous by design;
  `/health/ready` needs the `X-MiniVault-Monitoring-Token` header — see the commented module in
  `blackbox/blackbox.yml` if you want to probe it too).
- **Storage Nodes** — blackbox TCP probe of each node's block-protocol port (`7001`).
- **Host** — CPU load, memory, filesystem usage (warning > 90%, critical > 95%), disk I/O,
  network traffic from `node-exporter`.
- **Containers** — CPU and memory per container from cAdvisor.

The seven alert rules live in `monitoring/grafana/provisioning/alerting/minivault.yaml`, are
provisioned into Grafana automatically and evaluated by Grafana's built-in alerting (rules →
**Alerting → Alert rules** in the UI, folder *MiniVault*). Grafana reads provisioning files at
startup, so restart it after editing:

```bash
docker compose -f docker-compose.yml -f monitoring/docker-compose.monitoring.yml restart grafana
```

## Verify

1. **Targets:** <http://127.0.0.1:9090/targets> — every target `UP`, including
   `minivault-coordinator` and the three `minivault-nodes` probes.
2. **Metrics:** query `node_filesystem_avail_bytes`, `node_memory_MemAvailable_bytes`,
   `node_network_receive_bytes_total` or `rate(container_cpu_usage_seconds_total[5m])`.
3. **Dashboard:** Grafana → *MiniVault Health* (set as the home dashboard).
4. **Alerts end-to-end:** stop a Storage Node and watch it fire:

   ```bash
   docker compose stop node3
   # after ~3 minutes — either open Grafana -> Alerting -> Alert rules, or:
   curl -s -u admin:minivault-grafana \
     http://127.0.0.1:3000/api/prometheus/grafana/api/v1/rules
   docker compose start node3
   ```

   `Storage Node TCP port unreachable` goes from *Normal* to *Alerting*; it resolves
   automatically when the node comes back. The Coordinator keeps repairing replicas meanwhile —
   monitoring never performs replication work.

## Alert delivery (email)

By default firing rules are visible in Grafana (**Alerting → Alert rules** and
**Alerting → Alert instances**). To deliver them by email:

1. **Configure SMTP.** Add these to the `.env` file in the repository root (the same file that
   holds the application secrets) and fill in your Gmail
   address and an [App Password](https://myaccount.google.com/apppasswords) (requires
   2-step verification; a normal password is rejected by Gmail):

   ```bash
   # .env in the repository root — Docker Compose reads it automatically
   MINIVAULT_SMTP_ENABLED=true
   MINIVAULT_SMTP_USER=you@gmail.com
   MINIVAULT_SMTP_PASSWORD=xxxx xxxx xxxx xxxx
   # optional transport overrides (defaults shown):
   # MINIVAULT_SMTP_STARTTLS_POLICY=OpportunisticStartTLS
   # MINIVAULT_SMTP_SKIP_VERIFY=false
   ```

   Restart Grafana so it picks up the environment:

   ```bash
   docker compose -f docker-compose.yml -f monitoring/docker-compose.monitoring.yml up -d grafana
   ```

   The SMTP settings live on the `grafana` service in
   `monitoring/docker-compose.monitoring.yml` (`GF_SMTP_*`, host `smtp.gmail.com:587`).
   STARTTLS policy defaults to `OpportunisticStartTLS` and certificate verification stays
   on — only set `MINIVAULT_SMTP_SKIP_VERIFY=true` for an internal relay with a self-signed
   certificate. Never put the password anywhere except `.env` — it is gitignored.

2. **Add the recipient.** In Grafana go to **Alerting → Contact points**, edit the built-in
   `grafana-default-email` (or create a new *Email* contact point), enter the address, click
   **Send test email** and **Save**.

3. **Routing.** **Alerting → Notification policies** — the default policy already sends every
   alert to that contact point. Optionally add a child policy to route by the `severity` label
   (warnings vs critical) to different addresses.

The contact point is deliberately UI-managed, so the recipient address stays out of the
repository; only the SMTP transport is file-provisioned. To make the recipient part of the
repo as well, provision a `contactPoints` file next to `alerting/minivault.yaml`.

## Layout

```text
monitoring/
├── docker-compose.monitoring.yml   # overlay: adds the five monitoring services + networks
├── prometheus/prometheus.yml       # scrape jobs, including the MiniVault probes
├── blackbox/blackbox.yml           # http_2xx and tcp_connect probe modules
├── grafana/provisioning/
│   ├── datasources/prometheus.yml  # Prometheus data source, auto-provisioned
│   ├── dashboards/                 # file provider + MiniVault Health dashboard JSON
│   └── alerting/minivault.yaml     # 7 Grafana-managed alert rules
└── README.md
```

## Security notes

- Grafana and Prometheus are published on `127.0.0.1` only; `node-exporter`, `cAdvisor` and the
  blackbox exporter are not published at all.
- Replace the default Grafana password before exposing anything beyond localhost.
- The stack is an MVP deployment: keep the Docker network private and do not expose these ports
  to the internet. Prometheus has no authentication of its own; Grafana alert rules and contact
  points live behind its login.
- Metrics and probes may reveal hostnames, paths and container names — treat the dashboards as
  operationally sensitive.

## Extending

- **Application metrics:** the Coordinator has no Prometheus `/metrics` endpoint yet. Adding
  `prometheus-net` (or OpenTelemetry) and a scrape job would expose counters such as
  under-replicated blocks and repairs in progress — see `GET /api/cluster/metrics` for the data
  that already exists behind admin auth.
- **Log aggregation** (Loki/Alloy) is intentionally out of scope for this stack.
- **Host metrics beyond Docker:** `node-exporter` and `cAdvisor` report the machine running
  Docker. To monitor additional machines, run `node-exporter` there and add scrape targets.
