#!/usr/bin/env bash
# Tests the series library against a real Jellyfin in a throwaway container without internet access, which is removed at the end.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
engine="$(command -v podman || command -v docker)"
name=hopparr-jf-test
image=docker.io/jellyfin/jellyfin:12.4

"$root/dev.sh" build tests/Hopparr.Tests

trap '"$engine" rm -f -v "$name" >/dev/null; "$engine" network rm "$name" >/dev/null' EXIT
"$engine" network create --internal "$name" >/dev/null
# No port is published: the test runs in Jellyfin's network, with its volumes.
"$engine" run -d --name "$name" --network "$name" --security-opt label=disable -v /downloads -v /media "$image" >/dev/null
"$engine" exec "$name" bash -euc '
  video() {
    mkdir -p "$(dirname "/downloads/$1")"
    /usr/lib/jellyfin-ffmpeg/ffmpeg -loglevel error -f lavfi -i "testsrc2=size=$2:duration=10" -f lavfi -i "sine=duration=10" \
      -c:v libx264 -preset ultrafast -c:a aac -metadata:s:a:0 "language=$3" "/downloads/$1"
  }
  for number in 1 2; do video "Show.S01E0$number.720p.mkv" 1280x720 eng; done
  video Show.S01E03.720p.mp4 1280x720 eng
  for number in 1 2 3; do video "Show.S01.1080p/Show.S01E0$number.1080p.mkv" 1920x1080 hun; done
  mkdir -p /media/series'

"$engine" run --rm --name "$name-run" --network "container:$name" --volumes-from "$name" \
  --security-opt label=disable -v "$root:/src" -v hopparr-nuget:/root/.nuget -w /src \
  -e HOPPARR_TEST_JELLYFIN_URL=http://127.0.0.1:8096 \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet test tests/Hopparr.Tests --no-build --filter JellyfinLiveTests --logger "console;verbosity=detailed"
