#!/usr/bin/env bash
# Checks Hopparr on an LG TV's layout in the Chromes that such TVs have, against the server that dev/test-server.sh started.
#   dev/tv-check.sh [version] [parts]     All parts without any. 53 is from 2018 (webOS 4), 68 from 2020 (5), 79 from 2021 (6), 87 from 2022 (22), 94 from 2023 (23)
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"
mkdir -p screenshots
failed=0
versions=${1:-53 68 79 87 94}; shift || true
start_chrome() {
  podman run -d --replace --pod hopparr-plugin-test --name "hopparr-plugin-test-chrome-$version" --tmpfs /dev/shm:rw,size=1g,mode=1777 --entrypoint bash \
    "docker.io/selenoid/chrome:$version.0" -c "Xvfb :$version -screen 0 1920x1080x24 -nolisten tcp & sleep 2
      DISPLAY=:$version HOME=/tmp exec google-chrome --no-sandbox --no-first-run --disable-gpu --disable-dev-shm-usage --disable-background-networking --disable-extensions --kiosk --window-position=0,0 --window-size=1920,1080 \
        --remote-debugging-port=92$version --user-data-dir=/tmp/profile '--user-agent=$agent' about:blank" > /dev/null
}
for version in $versions; do
  agent="Mozilla/5.0 (Web0S; Linux/SmartTV) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/$version.0.0.0 Safari/537.36 WebAppManager"
  echo "Chrome $version"
  # Each version requests the same seasons.
  podman restart -t 0 hopparr-plugin-test-stub > /dev/null
  for _ in 1 2 3 4; do
    start_chrome
    code=0
    podman run --rm --timeout 180 --pod hopparr-plugin-test --security-opt label=disable -v "$PWD:/d" \
      mcr.microsoft.com/playwright:v1.66.1-noble node /d/tv-check.mjs "92$version" "$version" "$@" || code=$?
    [ $code = 3 ] || break
  done
  [ $code = 0 ] || failed=1
  podman rm -f -t 0 "hopparr-plugin-test-chrome-$version" > /dev/null
done
exit $failed
