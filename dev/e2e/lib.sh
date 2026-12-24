# What test.sh and test-series.sh have in common. Sourced by both.
set -euo pipefail
server=http://127.0.0.1:18099
start=$(date +%s%N)
say() { local ms=$(( ($(date +%s%N) - start) / 1000000 )); printf "%4d.%01d s  %s\n" $((ms / 1000)) $((ms % 1000 / 100)) "$*"; }
fail() { say "FAILED: $*"; exit 1; }
expect() { [[ "$2" == "$3" ]] || fail "$1: expected '$3', got '$2'"; say "ok: $1"; }

login() {
  local header="MediaBrowser Client=\"e2e\", Device=\"e2e\", DeviceId=\"$1\", Version=\"1\""
  echo "$header, Token=\"$(curl -sSf -H "Authorization: $header" -H 'Content-Type: application/json' \
    -d "{\"Username\":\"$1\",\"Pw\":\"$2\"}" "$server/Users/AuthenticateByName" | jq -r .AccessToken)\""
}
administrator="$(login admin admin-test)"
anna="$(login anna anna-test)"
bela="$(login béla bela-test)"
get() { curl -sSf -H "Authorization: $1" "$server/$2"; }
# admin <method> <path> [json]
admin() { curl -sSf -X "$1" -H "Authorization: $administrator" -H 'Content-Type: application/json' -d "${3:-}" "$server/Hopparr/Admin/$2"; }
# limit <movies or series> <user's Jellyfin ID> <the rest of the limit as JSON>. The global limits stay "none".
limit() {
  local user="{\"userId\":\"${2:0:8}-${2:8:4}-${2:12:4}-${2:16:4}-${2:20}\",$3}"
  admin PUT users/limits "$(jq -nc --arg kind "$1" --argjson user "$user" '{movies: {global: null, users: []}, series: {global: null, users: []}} | .[$kind].users = [$user]')" > /dev/null
}
# discord: the messages since this script started, one per line
discord() { podman logs --since "$((start / 1000000000))" hopparr-e2e-hopparr 2>&1 | sed -n 's/^DISCORD //p' | jq -c .content; }
on_disk() { podman exec hopparr-e2e-jellyfin sh -c "$1"; }

qbt_key="$(podman exec hopparr-e2e-hopparr printenv HOPPARR_QBITTORRENT_API_KEY)"
qbt() { podman exec hopparr-e2e-qbittorrent curl -sSf -H "Authorization: Bearer $qbt_key" "http://127.0.0.1:8080/api/v2/torrents/$1" "${@:2}"; }
# speed <bytes per second>: how fast qBittorrent downloads
speed() {
  podman exec hopparr-e2e-qbittorrent curl -sSf -H "Authorization: Bearer $qbt_key" \
    http://127.0.0.1:8080/api/v2/app/setPreferences -d "json={\"dl_limit\":$1}"
}

admin PUT discord '{"webhookUrl":"https://discord.com/api/webhooks/1/e2e"}' > /dev/null
