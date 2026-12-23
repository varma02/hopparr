#!/usr/bin/env bash
# Tests the qBittorrent client against real ones in throwaway containers without internet access, which are removed at the end.
# The second one is the seeder; the tracker is in the test.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
engine="$(command -v podman || command -v docker)"
name=hopparr-dl-test

"$root/dev.sh" build tests/Hopparr.Tests

trap '"$engine" rm -f -v "$name-qbt" "$name-seeder" >/dev/null; "$engine" volume rm "$name-seed" >/dev/null; "$engine" network rm "$name" >/dev/null' EXIT
"$engine" network create --internal "$name" >/dev/null
"$engine" volume create "$name-seed" >/dev/null

# Starts a qBittorrent and prints its API key. No port is published: the test runs in the network of the first one.
qbittorrent() {
  local container=$1 volume=$2 log
  "$engine" run -d --name "$container" --network "$name" --security-opt label=disable -v "$volume" \
    -e QBT_LEGAL_NOTICE=confirm -e PUID=0 -e PGID=0 docker.io/qbittorrentofficial/qbittorrent-nox:5.2.4-1 >/dev/null
  until log="$("$engine" logs "$container" 2>&1)" && grep -q "temporary password" <<<"$log"; do sleep 1; done
  "$engine" exec -i "$container" sh -euc '
    api=http://127.0.0.1:8080/api/v2
    read -r password
    curl -sSf -c /tmp/cookies --data-urlencode username=admin --data-urlencode "password=$password" "$api/auth/login"
    echo "qBittorrent $(curl -sSf -b /tmp/cookies "$api/app/version"), WebAPI $(curl -sSf -b /tmp/cookies "$api/app/webapiVersion")" >&2
    curl -sSf -b /tmp/cookies -X POST "$api/app/rotateAPIKey" | sed "s/.*\"apiKey\":\"\([^\"]*\)\".*/\1/"' \
    <<<"$(sed -n 's/.*temporary password.*: //p' <<<"$log")"
}
key="$(qbittorrent "$name-qbt" /downloads)"
seeder_key="$(qbittorrent "$name-seeder" "$name-seed:/downloads")"

"$engine" run --rm --name "$name-run" --network "container:$name-qbt" --volumes-from "$name-qbt" -v "$name-seed:/seed" \
  --security-opt label=disable -v "$root:/src" -v hopparr-nuget:/root/.nuget -w /src \
  -e HOPPARR_TEST_QBITTORRENT_URL=http://127.0.0.1:8080 -e "HOPPARR_TEST_QBITTORRENT_KEY=$key" \
  -e "HOPPARR_TEST_SEEDER_URL=http://$name-seeder:8080" -e "HOPPARR_TEST_SEEDER_KEY=$seeder_key" \
  -e "HOPPARR_TEST_TRACKER_URL=http://$name-qbt:7000/announce" \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet test tests/Hopparr.Tests --no-build --filter QBittorrentLiveTests --logger "console;verbosity=detailed"
