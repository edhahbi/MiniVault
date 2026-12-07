## 1. Goal

Add a small, independent monitoring and log-management stack to MiniVault without building a custom monitoring application.

The stack must cover:

- Centralized collection of CPU, RAM, disk, disk I/O, and network metrics.
- A central dashboard for multiple machines.
- Alerts when critical thresholds are exceeded (for example, disk usage above 90%).
- Centralized system and application log collection.
- Automatic compression, archival, and cleanup of old logs.

## 2. Recommended stack

| Component | Responsibility |
|---|---|
| **Zabbix Server** | Receives metrics, evaluates triggers, and manages monitoring |
| **Zabbix Agent** | Collects metrics from each monitored machine |
| **Zabbix Web UI** | Dashboards, graphs, host management, and alert configuration |
| **PostgreSQL or MariaDB** | Stores Zabbix configuration and monitoring history |
| **rsyslog** | Forwards logs from machines to a central log server |
| **logrotate** | Rotates, compresses, archives, and deletes old log files |
| **Docker Compose** | Runs the central Zabbix services |

Use the official Zabbix Docker Compose repository as the starting point:
<https://github.com/zabbix/zabbix-docker>

Use the official documentation:
- Zabbix: <https://www.zabbix.com/documentation/current/>
- rsyslog: <https://www.rsyslog.com/doc/>
- logrotate: <https://linux.die.net/man/8/logrotate>

## 3. Deployment architecture

### Central monitoring machine

Run these services on one dedicated machine or VM:

- Zabbix Server
- Zabbix Web Frontend
- Zabbix database
- rsyslog receiver
- Central log directory

### MiniVault machines

Install and configure the following on each machine:

| Machine | Components |
|---|---|
| Coordinator | Zabbix Agent + rsyslog forwarding |
| Storage Node 1 | Zabbix Agent + rsyslog forwarding |
| Storage Node 2 | Zabbix Agent + rsyslog forwarding |
| Additional Storage Nodes | Zabbix Agent + rsyslog forwarding |

The agents collect local metrics and send them to Zabbix Server. rsyslog forwards selected logs to the central log receiver.

```text
                  CENTRAL MONITORING MACHINE
       +-----------------------------------------------+
       |                                               |
       |   +----------------+    +------------------+   |
       |   | Zabbix Web UI  |    | Zabbix Server    |   |
       |   +----------------+    +--------+---------+   |
       |                                  |             |
       |                         +--------v---------+   |
       |                         | Zabbix Database  |   |
       |                         +------------------+   |
       |                                               |
       |   +---------------------------------------+   |
       |   | rsyslog receiver                      |   |
       |   | /var/log/centralized/<host>/          |   |
       |   +-------------------+-------------------+   |
       |                       |                       |
       |                 +-----v------+                |
       |                 | logrotate  |                |
       |                 +------------+                |
       +-----------------------^-----------------------+
                               |
                  Metrics and forwarded logs
                               |
          +--------------------+--------------------+
          |                    |                    |
   +------v------+      +------v------+      +------v------+
   | Coordinator |      | Storage 1    |      | Storage 2   |
   | Zabbix Agent|      | Zabbix Agent |      | Zabbix Agent|
   | rsyslog     |      | rsyslog      |      | rsyslog     |
   +-------------+      +-------------+      +-------------+
```

## 4. Metrics to monitor

Start with the standard Zabbix Linux monitoring template. Avoid writing custom collection scripts for ordinary machine metrics.

Monitor:

- CPU utilization and load.
- Total, used, and available RAM.
- Disk capacity and filesystem usage.
- Disk read/write activity.
- Network traffic and interface availability.
- Host availability and agent availability.

Configure a trigger for critical disk usage. For example:

- Warning: disk usage above 80%.
- High: disk usage above 90%.
- Critical: disk usage above 95%.

Use a short evaluation window to avoid alerts caused by temporary spikes. The exact trigger expression should match the Zabbix template and version being used.

## 5. Centralized logging with rsyslog

Use rsyslog to forward selected system and MiniVault logs to the central server.

### Example client configuration

Create `/etc/rsyslog.d/60-minivault-forward.conf` on each MiniVault machine:

```conf
# Forward logs to the central monitoring server over TCP.
*.* action(
    type="omfwd"
    target="MONITORING_SERVER_IP"
    port="514"
    protocol="tcp"
    action.resumeRetryCount="-1"
    queue.type="LinkedList"
    queue.filename="minivault-forward"
    action.queue.saveOnShutdown="on"
)
```

Replace `MONITORING_SERVER_IP` with the actual address of the central server.

Restart rsyslog after validating the configuration:

```bash
sudo rsyslogd -N1
sudo systemctl restart rsyslog
sudo systemctl status rsyslog
```

### Example central receiver configuration

Create `/etc/rsyslog.d/10-central-receiver.conf` on the monitoring server:

```conf
module(load="imtcp")
input(type="imtcp" port="514")

template(
    name="RemoteHostLog"
    type="string"
    string="/var/log/centralized/%HOSTNAME%/system.log"
)

*.* action(
    type="omfile"
    dynaFile="RemoteHostLog"
    createDirs="on"
)
```

Validate and restart:

```bash
sudo rsyslogd -N1
sudo systemctl restart rsyslog
```

Restrict port 514/TCP to trusted MiniVault machines using the host firewall. For networks that are not trusted, configure encrypted transport and authentication rather than forwarding logs in plaintext.

### MiniVault application logs

Configure the Coordinator and Storage Nodes to write structured logs to files or the system journal. Forward the relevant log source through rsyslog.

For a first MVP, forwarding system logs and the main MiniVault application logs is sufficient. Do not attempt to collect every debug-level message.

## 6. Log rotation, compression, and cleanup

Use logrotate on the central monitoring server to manage the received log files.

Create `/etc/logrotate.d/minivault-central`:

```conf
/var/log/centralized/*/*.log {
    daily
    rotate 14
    missingok
    notifempty
    compress
    delaycompress
    dateext
    sharedscripts
    postrotate
        systemctl reload rsyslog >/dev/null 2>&1 || true
    endscript
}
```

This example keeps approximately 14 rotated daily files per host, compresses older files, and removes files beyond the configured rotation count.

Test the configuration:

```bash
sudo logrotate --debug /etc/logrotate.d/minivault-central
```

Force a rotation only when testing:

```bash
sudo logrotate --force /etc/logrotate.d/minivault-central
```

The `rotate 14` setting is count-based, not a strict time-based retention guarantee. Monitor disk usage on the central log server and choose retention based on available storage and assignment requirements.

## 7. Alerts and notifications

Create Zabbix triggers for at least:

| Alert | Example condition |
|---|---|
| Host unavailable | Agent or host unavailable for a defined period |
| Disk usage high | Filesystem usage above 90% |
| RAM pressure | Available memory below a chosen threshold |
| CPU load high | Sustained high CPU load |
| Disk space critical | Filesystem usage above 95% |

Configure one notification channel first, preferably email. Add Telegram or Slack only after the basic alert works.

For each alert, include:

- Host name.
- Metric or trigger name.
- Current value.
- Threshold.
- Time detected.
- Dashboard link or operational instructions.

## 8. MiniVault-specific monitoring

Once infrastructure monitoring works, add a small number of MiniVault-specific checks.

Useful checks include:

- Coordinator HTTP health endpoint.
- Storage Node process availability.
- Storage Node TCP port availability.
- Number of healthy Storage Nodes.
- Number of under-replicated blocks.
- Number of active repair operations.
- Failed upload or repair counts, if exposed safely.

Prefer simple HTTP checks or small Zabbix agent checks. Do not duplicate MiniVault's replication logic in Zabbix. MiniVault remains responsible for detecting missing replicas and repairing them; Zabbix observes and alerts on the system.

If the Coordinator exposes a health endpoint, configure Zabbix to check it. Keep infrastructure health (machine and process status) distinct from application health (whether MiniVault can perform its expected operations).

## 9. Security and operational requirements

- Do not expose the Zabbix frontend, database, or agent ports to the public internet.
- Restrict agent and rsyslog traffic to the monitoring network.
- Use strong credentials and change default passwords.
- Give the Zabbix database persistent storage.
- Back up the Zabbix database and central logs if they are important.
- Protect logs because they may contain usernames, file paths, IP addresses, or other sensitive operational information.
- Avoid logging passwords, access tokens, or file contents.
- Use encrypted transport for monitoring and log forwarding across untrusted networks.
- Configure firewall rules explicitly.
- Synchronize machine clocks using NTP or chrony so timestamps are comparable.

## 10. Implementation milestones

### Milestone 1 — Central Zabbix deployment

- Deploy Zabbix Server, frontend, and database using the official Docker Compose repository.
- Log in to the web interface.
- Confirm that the server and database are healthy.
- Persist database data across container restarts.

**Acceptance test:** The Zabbix frontend is accessible and the server reports a healthy state.

### Milestone 2 — Monitor MiniVault machines

- Install Zabbix Agent on the Coordinator.
- Install Zabbix Agent on each Storage Node.
- Register or configure hosts in Zabbix.
- Apply the standard Linux monitoring template.
- Verify CPU, memory, disk, and network data.

**Acceptance test:** The dashboard displays current metrics for every MiniVault machine.

### Milestone 3 — Configure alerts

- Create a disk usage trigger above 90%.
- Create a host-unavailable trigger.
- Configure email notifications.
- Temporarily create a test condition and verify delivery.

**Acceptance test:** A test threshold breach produces a notification.

### Milestone 4 — Centralize logs

- Configure rsyslog forwarding on each MiniVault machine.
- Configure the central rsyslog receiver.
- Verify that logs from different hosts are stored separately.
- Forward the relevant MiniVault application logs.

**Acceptance test:** A test log message from each machine appears in the correct central log file.

### Milestone 5 — Archive and clean old logs

- Configure logrotate on the central server.
- Verify daily rotation.
- Verify compression.
- Verify deletion beyond the configured retention count.

**Acceptance test:** Old logs are rotated, compressed, and eventually deleted automatically.

### Milestone 6 — MiniVault-specific checks

- Monitor the Coordinator health endpoint.
- Monitor Storage Node availability.
- Add checks for under-replicated blocks if the Coordinator exposes that information.
- Add a dashboard section for MiniVault application health.

**Acceptance test:** Stopping a Storage Node causes an availability alert, while MiniVault's own Coordinator continues to handle replica repair.

## 11. Definition of Done

The monitoring extension is complete when:

- [ ] A central Zabbix dashboard monitors the Coordinator and all Storage Nodes.
- [ ] CPU, RAM, disk, disk I/O, and network metrics are visible.
- [ ] A disk usage threshold breach generates a notification.
- [ ] A machine becoming unavailable generates an alert.
- [ ] System and selected application logs from all machines reach the central server.
- [ ] Central logs are separated by host.
- [ ] Old logs are rotated and compressed automatically.
- [ ] Logs older than the configured retention policy are deleted.
- [ ] MiniVault-specific health checks are visible.
- [ ] Monitoring remains independent of MiniVault's storage and replication logic.

## 12. Scope boundaries

Keep the first implementation deliberately small.

Do not build:

- A custom metrics database.
- A custom monitoring dashboard.
- A custom alerting engine.
- A custom log aggregation service.
- Kubernetes or a container orchestration platform.
- A second monitoring backend in the MiniVault Coordinator.

Use Zabbix for infrastructure monitoring, rsyslog for centralized log forwarding, and logrotate for log retention. MiniVault should expose only the small health checks needed to make its own operational state observable.
