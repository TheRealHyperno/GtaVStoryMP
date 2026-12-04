#!/usr/bin/env bash
#
# Runs the xUnit suite through the reflection runner. This works on hosts where
# `dotnet test` cannot start VSTest (for example Android/proot), and it runs the
# exact same [Fact]/[Theory] methods used by CI.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

if ! command -v dotnet >/dev/null 2>&1; then
    echo "error: dotnet was not found in PATH" >&2
    echo "Install the .NET 8 SDK and try again." >&2
    exit 1
fi

exec dotnet run \
    --project tools/GtaMp.TestRunner/GtaMp.TestRunner.csproj \
    -c Release \
    --nologo
