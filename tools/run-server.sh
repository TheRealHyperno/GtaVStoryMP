#!/usr/bin/env bash
#
# Convenience launcher. Uses a published single-file server when one exists for
# the current architecture, otherwise falls back to `dotnet run`.
#
# Usage:
#   ./tools/run-server.sh [config-path]
#   RID=linux-arm64 ./tools/run-server.sh
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

run_binary() {
    local binary="$1"
    shift
    if [[ $# -gt 0 ]]; then
        exec "$binary" "$@"
    else
        exec "$binary"
    fi
}

if [[ -n "${RID:-}" ]]; then
    if [[ -x "dist/server-$RID/GtaMp.Server" ]]; then
        run_binary "dist/server-$RID/GtaMp.Server" "$@"
    elif [[ -x "dist/server-$RID/GtaMp.Server.exe" ]]; then
        run_binary "dist/server-$RID/GtaMp.Server.exe" "$@"
    else
        echo "error: no published server at dist/server-$RID" >&2
        exit 1
    fi
fi

case "$(uname -m)" in
    aarch64|arm64)
        if [[ -x "dist/server-linux-arm64/GtaMp.Server" ]]; then
            run_binary "dist/server-linux-arm64/GtaMp.Server" "$@"
        fi
        ;;
    x86_64|amd64)
        if [[ -x "dist/server-linux-x64/GtaMp.Server" ]]; then
            run_binary "dist/server-linux-x64/GtaMp.Server" "$@"
        fi
        ;;
esac

echo "No published server found; running from source with dotnet."
exec dotnet run --project src/GtaMp.Server/GtaMp.Server.csproj -c Release -- "$@"
