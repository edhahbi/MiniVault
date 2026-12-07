#!/usr/bin/env bash
# End-to-end MiniVault demo: one Coordinator, three Storage Nodes, HTTP API clients.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WORK="${MINIVAULT_DEMO_DIR:-$(mktemp -d "${TMPDIR:-/tmp}/minivault-demo.XXXXXX")}"
COORDINATOR_URL="${MINIVAULT_DEMO_URL:-http://127.0.0.1:5099}"
CLUSTER_SECRET="${MINIVAULT_CLUSTER_SECRET:-minivault-dev-cluster-secret}"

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

api() {
  local method="$1" path="$2" token="${3:-}" body="${4:-}"
  local args=(-fsS -X "$method" "$COORDINATOR_URL$path")
  [[ -n "$token" ]] && args+=(-H "Authorization: Bearer $token")
  [[ -n "$body" ]] && args+=(-H "Content-Type: application/json" -d "$body")
  curl "${args[@]}"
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
auth_json="$(api POST /api/auth/register "" \
  "{\"username\":\"$username\",\"password\":\"demo-password-123\"}")"
token="$(grep -o '"accessToken":"[^"]*"' <<<"$auth_json" | head -1 | cut -d'"' -f4)"
if [[ -z "$token" ]]; then
  echo "Registration did not return an access token: $auth_json" >&2
  exit 1
fi
echo "   Registered $username."

echo "== Waiting for all three nodes to become healthy =="
status_json=""
for ((attempt = 0; attempt < 120; attempt++)); do
  status_json="$(api GET /api/cluster/summary "$token")"
  if [[ "$(grep -o '"nodesHealthy":[0-9]*' <<<"$status_json" | cut -d: -f2)" == "3" ]]; then
    break
  fi
  sleep 0.5
done
echo "   $status_json"

echo "== Creating directories =="
api POST /api/directories "$token" '{"path":"/documents"}' > /dev/null
api POST /api/directories "$token" '{"path":"/documents/reports"}' > /dev/null
echo "   Created /documents/reports."

echo "== Uploading a 9 MiB file (three 4 MiB blocks, two replicas each) =="
head -c 9437184 /dev/urandom > "$WORK/report.bin"
upload_json="$(curl -fsS -X PUT \
  "$COORDINATOR_URL/api/files/upload?path=%2Fdocuments%2Freports%2Freport.bin" \
  -H "Authorization: Bearer $token" \
  -H "Content-Type: application/octet-stream" \
  --data-binary @"$WORK/report.bin")"
file_id="$(grep -o '"id":"[^"]*"' <<<"$upload_json" | head -1 | cut -d'"' -f4)"
if [[ -z "$file_id" ]]; then
  echo "Upload did not return a file id: $upload_json" >&2
  exit 1
fi
echo "   Uploaded report.bin ($file_id)."

directory_json="$(api GET "/api/directories/by-path?path=%2Fdocuments%2Freports" "$token")"
directory_id="$(grep -o '"id":"[^"]*"' <<<"$directory_json" | head -1 | cut -d'"' -f4)"
echo "   Listing /documents/reports:"
api GET "/api/directories/$directory_id/children" "$token"

echo
echo "== Downloading and verifying content =="
curl -fsS -H "Authorization: Bearer $token" \
  "$COORDINATOR_URL/api/files/$file_id/content" \
  -o "$WORK/report-downloaded.bin"
cmp "$WORK/report.bin" "$WORK/report-downloaded.bin"
echo "   Contents match."

echo "== Deleting the file and waiting for replica cleanup =="
api DELETE "/api/files/$file_id" "$token"
sleep 6
api GET /api/cluster/summary "$token"
echo

echo "Demo complete."
echo "User vault: $COORDINATOR_URL/vault"
echo "Admin console: $COORDINATOR_URL/admin  (admin / minivault-admin)"
echo "Workspace: $WORK"
