#!/usr/bin/env bash
# End-to-end MiniVault demo: one Coordinator, three Storage Nodes, one CLI client.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WORK="${MINIVAULT_DEMO_DIR:-$(mktemp -d "${TMPDIR:-/tmp}/minivault-demo.XXXXXX")}"
COORDINATOR_URL="${MINIVAULT_DEMO_URL:-http://127.0.0.1:5099}"
CLUSTER_SECRET="${MINIVAULT_CLUSTER_SECRET:-minivault-dev-cluster-secret}"

export MINIVAULT_COORDINATOR="$COORDINATOR_URL"
export MINIVAULT_SESSION="$WORK/session.json"

PIDS=()

cleanup() {
  local exit_code=$?
  for ((index = ${#PIDS[@]} - 1; index >= 0; index--)); do
    kill -- "-${PIDS[$index]}" 2>/dev/null || true
  done
  wait 2>/dev/null || true
  if [[ $exit_code -ne 0 ]]; then
    echo
    echo "Demo failed. Logs are in $WORK" >&2
    [[ -f "$WORK/coordinator.log" ]] && tail -n 30 "$WORK/coordinator.log" >&2
    for log in "$WORK"/node-*.log; do
      [[ -f "$log" ]] && tail -n 10 "$log" >&2
    done
  fi
  exit "$exit_code"
}
trap cleanup EXIT

wait_for_http() {
  local url="$1" name="$2" attempts="${3:-120}"
  for ((attempt = 0; attempt < attempts; attempt++)); do
    if curl -fsS -o /dev/null "$url" 2>/dev/null; then
      return 0
    fi
    sleep 0.5
  done
  echo "Timed out waiting for $name at $url" >&2
  return 1
}

echo "== Building MiniVault =="
dotnet build "$ROOT/MiniVault.slnx" --nologo -v quiet

echo "== Starting Coordinator on $COORDINATOR_URL =="
ASPNETCORE_ENVIRONMENT=Development \
  ConnectionStrings__Default="Data Source=$WORK/coordinator.db" \
  setsid dotnet run \
  --project "$ROOT/src/MiniVault.Coordinator" \
  --no-build --no-launch-profile --urls "$COORDINATOR_URL" \
  > "$WORK/coordinator.log" 2>&1 &
PIDS+=($!)

wait_for_http "$COORDINATOR_URL/login" "Coordinator"
echo "   Coordinator is up."

echo "== Starting three Storage Nodes =="
start_node() {
  local number="$1" port="$2"
  local data_directory="$WORK/node$number"
  mkdir -p "$data_directory"

  ASPNETCORE_ENVIRONMENT=Development \
    Node__NodeId="00000000-0000-0000-0000-00000000000$number" \
    Node__AdvertisedHost=127.0.0.1 \
    Node__TcpPort="$port" \
    Node__DataDirectory="$data_directory" \
    Node__CoordinatorUrl="$COORDINATOR_URL" \
    Node__ClusterSecret="$CLUSTER_SECRET" \
    Node__HeartbeatIntervalSeconds=1 \
    setsid dotnet run \
      --project "$ROOT/src/MiniVault.StorageNode" \
      --no-build --no-launch-profile \
      > "$WORK/node-$number.log" 2>&1 &
  PIDS+=($!)
  echo "   node$number -> 127.0.0.1:$port"
}

start_node 1 7101
start_node 2 7102
start_node 3 7103

echo "== Registering demo user =="
username="demo$(date +%s)"
dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- \
  register --username "$username" --password "demo-password-123" \
  --server "$COORDINATOR_URL"

echo "== Waiting for all three nodes to become healthy =="
for ((attempt = 0; attempt < 120; attempt++)); do
  if dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- status 2>/dev/null \
    | grep -q "3 healthy"; then
    break
  fi
  sleep 0.5
done
dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- status

echo "== Creating directories =="
dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- mkdir /documents
dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- mkdir /documents/reports

echo "== Uploading a 9 MiB file (three 4 MiB blocks, two replicas each) =="
head -c 9437184 /dev/urandom > "$WORK/report.bin"
dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- \
  upload "$WORK/report.bin" /documents/reports/report.bin
dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- ls /documents/reports

echo "== Downloading and verifying content =="
dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- \
  download /documents/reports/report.bin "$WORK/report-downloaded.bin"
cmp "$WORK/report.bin" "$WORK/report-downloaded.bin"
echo "   Contents match."

echo "== Deleting the file and waiting for replica cleanup =="
dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- delete /documents/reports/report.bin
sleep 6
dotnet run --project "$ROOT/src/MiniVault.Cli" --no-build -- status

echo
echo "Demo complete."
echo "Dashboard: $COORDINATOR_URL/login  (admin / minivault-admin)"
echo "Workspace: $WORK"
