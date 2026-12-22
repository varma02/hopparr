#!/usr/bin/env bash
# Tests the qBittorrent client against a real one in a throwaway container, which is removed at the end.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
engine="$(command -v podman || command -v docker)"
name=hopparr-dl-test-qbt

# No port is published: the helpers below share its network and its throwaway /downloads volume.
"$engine" run -d --rm --name "$name" --security-opt label=disable -v /downloads \
  -e QBT_LEGAL_NOTICE=confirm -e PUID=0 -e PGID=0 \
  docker.io/qbittorrentofficial/qbittorrent-nox:5.2.4-1 >/dev/null
trap '"$engine" stop "$name" >/dev/null' EXIT

inside() { "$engine" run --rm --name "$name-run" --network "container:$name" --volumes-from "$name" --security-opt label=disable \
  -v "$root:/src" -v hopparr-nuget:/root/.nuget -w /src "$@"; }

until log="$("$engine" logs "$name" 2>&1)" && grep -q "temporary password" <<<"$log"; do sleep 1; done
inside -e QBT_LOG="$log" mcr.microsoft.com/dotnet/sdk:10.0 bash -euo pipefail -c '
  api=http://127.0.0.1:8080/api/v2
  password="$(sed -n "s/.*temporary password.*: //p" <<<"$QBT_LOG")"
  cookies="$(mktemp)"
  curl -sSf -c "$cookies" --data-urlencode username=admin --data-urlencode "password=$password" "$api/auth/login"
  echo "qBittorrent $(curl -sSf -b "$cookies" "$api/app/version"), WebAPI $(curl -sSf -b "$cookies" "$api/app/webapiVersion")"
  key="$(curl -sSf -b "$cookies" -X POST "$api/app/rotateAPIKey" | sed "s/.*\"apiKey\":\"\([^\"]*\)\".*/\1/")"
  HOPPARR_TEST_QBITTORRENT_URL=http://127.0.0.1:8080 HOPPARR_TEST_QBITTORRENT_KEY="$key" \
    dotnet test tests/Hopparr.Tests --filter QBittorrentLiveTests --logger "console;verbosity=detailed"'
