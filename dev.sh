#!/usr/bin/env bash
# Runs dotnet in a container, so no SDK is needed on the host. Usage: ./dev.sh test | ./dev.sh build ...
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
engine="$(command -v docker || command -v podman)"
exec "$engine" run --rm --security-opt label=disable \
  -v "$root:/src" -v hopparr-nuget:/root/.nuget -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet "$@"
