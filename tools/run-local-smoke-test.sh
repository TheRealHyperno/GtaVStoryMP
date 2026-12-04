#!/usr/bin/env bash
#
# Starts a real GtaMp.Server and two headless clients (one Legacy, one Enhanced)
# on localhost, then verifies that each client receives remote state from the
# other. This exercises the real UDP transport, handshake, relay and codec
# without needing GTA V.
#
# Usage:
#   ./tools/run-local-smoke-test.sh [--no-build]
#
# Environment:
#   PORT=27015              UDP port to use
#   SECONDS_TO_RUN=8        client run time
#   CONFIG=Release          build configuration
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

NO_BUILD=0
if [[ "${1:-}" == "--no-build" ]]; then
    NO_BUILD=1
fi

PORT="${PORT:-27015}"
SECONDS_TO_RUN="${SECONDS_TO_RUN:-8}"
CONFIG="${CONFIG:-Release}"

SERVER_DLL="src/GtaMp.Server/bin/$CONFIG/net8.0/GtaMp.Server.dll"
CLIENT_DLL="src/GtaMp.HeadlessClient/bin/$CONFIG/net8.0/GtaMp.HeadlessClient.dll"

if ! command -v dotnet >/dev/null 2>&1; then
    echo "error: dotnet was not found in PATH" >&2
    exit 1
fi

if [[ "$NO_BUILD" -eq 0 ]]; then
    echo "Building server and headless client ($CONFIG)..."
    dotnet build src/GtaMp.Server/GtaMp.Server.csproj -c "$CONFIG" --nologo -v q
    dotnet build src/GtaMp.HeadlessClient/GtaMp.HeadlessClient.csproj -c "$CONFIG" --nologo -v q
fi

if [[ ! -f "$SERVER_DLL" || ! -f "$CLIENT_DLL" ]]; then
    echo "error: build output missing; run without --no-build" >&2
    exit 1
fi

WORK="$(mktemp -d "${TMPDIR:-/tmp}/gtamp-smoke.XXXXXX")"
SERVER_PID=""
CLIENT_A_PID=""
CLIENT_B_PID=""
SUCCESS=0

cleanup() {
    for pid in "$CLIENT_A_PID" "$CLIENT_B_PID" "$SERVER_PID"; do
        if [[ -n "$pid" ]]; then
            kill "$pid" 2>/dev/null || true
        fi
    done
    wait 2>/dev/null || true

    if [[ "$SUCCESS" -eq 1 ]]; then
        rm -rf "$WORK"
    else
        echo
        echo "Logs kept in: $WORK"
    fi
}
trap cleanup EXIT

cat > "$WORK/server.ini" <<EOF
Port=$PORT
MaxPlayers=32
StateTimeoutSeconds=10
HandshakeTimeoutSeconds=5
EOF

echo "Starting server on UDP $PORT..."
dotnet "$SERVER_DLL" "$WORK/server.ini" > "$WORK/server.log" 2>&1 &
SERVER_PID=$!

READY=0
for _ in {1..100}; do
    if grep -q "Listening on UDP port" "$WORK/server.log" 2>/dev/null; then
        READY=1
        break
    fi

    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
        echo "error: server exited during startup" >&2
        cat "$WORK/server.log" >&2
        exit 1
    fi

    sleep 0.1
done

if [[ "$READY" -ne 1 ]]; then
    echo "error: server did not become ready" >&2
    cat "$WORK/server.log" >&2
    exit 1
fi

echo "Starting Alpha (Enhanced) and Beta (Legacy) for ${SECONDS_TO_RUN}s..."
dotnet "$CLIENT_DLL" \
    --port "$PORT" --name Alpha --seconds "$SECONDS_TO_RUN" \
    --expect-remote > "$WORK/alpha.log" 2>&1 &
CLIENT_A_PID=$!

dotnet "$CLIENT_DLL" \
    --port "$PORT" --name Beta --seconds "$SECONDS_TO_RUN" \
    --game legacy --expect-remote > "$WORK/beta.log" 2>&1 &
CLIENT_B_PID=$!

set +e
wait "$CLIENT_A_PID"
ALPHA_EXIT=$?
wait "$CLIENT_B_PID"
BETA_EXIT=$?
set -e

CLIENT_A_PID=""
CLIENT_B_PID=""

echo
echo "===== Alpha ====="
cat "$WORK/alpha.log"
echo
echo "===== Beta ====="
cat "$WORK/beta.log"
echo
echo "===== Server ====="
cat "$WORK/server.log"
echo

if [[ "$ALPHA_EXIT" -ne 0 || "$BETA_EXIT" -ne 0 ]]; then
    echo "FAIL: client exit codes alpha=$ALPHA_EXIT beta=$BETA_EXIT" >&2
    exit 1
fi

for log in "$WORK/alpha.log" "$WORK/beta.log"; do
    if ! grep -Eq "remoteStates=[1-9][0-9]*" "$log"; then
        echo "FAIL: $log did not report any remote state" >&2
        exit 1
    fi
done

echo "PASS: both clients received remote state through the real server."
SUCCESS=1
