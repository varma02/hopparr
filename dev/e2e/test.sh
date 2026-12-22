#!/usr/bin/env bash
# The whole way of a movie, through the plugin's endpoints as normal Jellyfin users. Run dev/e2e/up.sh first; works once per up.
set -euo pipefail
server=http://127.0.0.1:18097
start=$(date +%s%N)
say() { local ms=$(( ($(date +%s%N) - start) / 1000000 )); printf "%4d.%01d s  %s\n" $((ms / 1000)) $((ms % 1000 / 100)) "$*"; }
fail() { say "FAILED: $*"; exit 1; }
expect() { [[ "$2" == "$3" ]] || fail "$1: expected '$3', got '$2'"; say "ok: $1"; }

login() {
  local header="MediaBrowser Client=\"e2e\", Device=\"e2e\", DeviceId=\"$1\", Version=\"1\""
  echo "$header, Token=\"$(curl -sSf -H "Authorization: $header" -H 'Content-Type: application/json' \
    -d "{\"Username\":\"$1\",\"Pw\":\"$2\"}" "$server/Users/AuthenticateByName" | jq -r .AccessToken)\""
}
anna="$(login anna anna-test)"
bela="$(login béla bela-test)"
get() { curl -sSf -H "Authorization: $1" "$server/$2"; }
request() { curl -sSf -H "Authorization: $1" -H 'Content-Type: application/json' -d "{\"TmdbId\":$2}" "$server/Hopparr/Requests"; }
# The admin endpoints are not in the plugin yet, so these go to Hopparr from Jellyfin's container: admin <method> <path> [json]
admin() {
  podman exec hopparr-e2e-jellyfin curl -sSf -X "$1" -H 'X-Hopparr-Secret: e2e-secret' -H 'X-Hopparr-Admin: true' \
    -H 'X-Hopparr-User: 7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11' -H 'Content-Type: application/json' -d "${3:-}" "http://hopparr-e2e-hopparr:8080/api/admin/$2"
}
discord() { podman logs hopparr-e2e-hopparr 2>&1 | sed -n 's/^DISCORD //p' | jq -r .content; }

# follow <user> <movie> <status> [progress]: prints every change until the status, and with it the progress in percent, is reached.
follow() {
  local last='' now status
  for _ in $(seq 900); do
    now="$(get "$1" "Hopparr/Requests?lang=hu" 2>/dev/null | jq -r ".[] | select(.TmdbId == $2) | \"\(.Status) \((.Progress // 0) * 100 | floor)% eta \(.EtaSeconds // \"?\")\"")" || now=''
    status="${now%% *}"
    if [[ -n "$now" && "$status" != "${last%% *}" ]]; then say "movie $2: $now"; last="$now"; fi
    [[ "$status" == Failed && "$3" != Failed ]] && fail "movie $2 failed"
    if [[ "$status" == "$3" ]] && (( $(sed 's/.* \([0-9]*\)%.*/\1/' <<< "$now") >= ${4:-0} )); then
      [[ "$now" == "$last" ]] || say "movie $2: $now"
      return
    fi
    sleep 0.5
  done
  fail "movie $2 did not reach $3"
}
in_jellyfin() { get "$anna" "Items?recursive=true&includeItemTypes=Movie&fields=ProviderIds,Path" | jq -c ".Items[] | select(.ProviderIds.Imdb == \"tt000000$1\")"; }

admin PUT discord '{"webhookUrl":"https://discord.com/api/webhooks/1/e2e"}' > /dev/null

say '== a. request, progress, import, ready'
expect 'the request starts downloading at once' "$(request "$anna" 1 | jq -r .Status)" Downloading
follow "$anna" 1 Downloading 20
expect 'someone else sees that it is requested' "$(get "$bela" 'Hopparr/Search?q=x&lang=hu' | jq -c '.[] | select(.TmdbId == 1).Request | [.Status, .IsMine]')" '["Downloading",false]'
id="$(get "$anna" 'Hopparr/Requests?lang=hu' | jq -r '.[0].Id')"
expect 'and can follow it without joining' "$(get "$bela" "Hopparr/Requests/$id?lang=hu" | jq -c '[.Title, .IsMine]')" '["Vasrét",false]'
expect 'and can join' "$(request "$bela" 1 | jq -c '[.TmdbId, .IsMine]')" '[1,true]'
follow "$bela" 1 Importing
follow "$anna" 1 Ready
item="$(in_jellyfin 1)"
name='Iron Meadow (2020) [imdbid-tt0000001]'
expect 'Jellyfin has it with the IMDb ID and an English name' "$(jq -r .Path <<< "$item")" "/media/movies/$name/$name.mkv"
expect 'it is a link into the downloads' "$(podman exec hopparr-e2e-jellyfin readlink "/media/movies/$name/$name.mkv")" /downloads/Iron.Meadow.2020.mkv
expect 'it streams the right bytes' "$(get "$anna" "Videos/$(jq -r .Id <<< "$item")/stream?static=true" | sha256sum | cut -d' ' -f1)" \
  "$(podman exec hopparr-e2e-seeder sha256sum /downloads/Iron.Meadow.2020.mkv | cut -d' ' -f1)"

say '== b. it is no longer offered'
expect 'search results' "$(get "$anna" 'Hopparr/Search?q=x&lang=hu' | jq -c '[.[].TmdbId]')" '[2,3,4]'

say '== c. not found, one alert, picked by hand'
expect 'nothing acceptable' "$(request "$anna" 2 | jq -r .Status)" NotFound
sleep 15
expect 'one Discord message' "$(discord | grep -c 'Elveszett hang')" 1
release="$(admin GET movies/2/releases | jq -c '.[0]')"
say "the admin sees: $release"
admin POST movies/2/download "$(jq -c '{torrentId, name}' <<< "$release")" > /dev/null
follow "$anna" 2 Ready

say '== d. over the limit'
bela_id="$(get "$bela" Users/Me | jq -r .Id)"
admin PUT users/limits "{\"userId\":\"${bela_id:0:8}-${bela_id:8:4}-${bela_id:12:4}-${bela_id:16:4}-${bela_id:20}\",\"mode\":\"Custom\",\"limit\":{\"movies\":0,\"days\":7}}" > /dev/null
expect 'the request waits' "$(request "$bela" 3 | jq -r .Status)" WaitingForApproval
sleep 7
expect 'Discord asks for approval' "$(discord | grep -c 'Harmadik part.*jóváhagyás')" 1
id="$(admin GET requests | jq -r '.[] | select(.request.tmdbId == 3).request.id')"
expect 'approval starts it' "$(admin POST "requests/$id/approve" | jq -r .request.status)" Downloading

say '== e. Hopparr restarts during the download'
follow "$bela" 3 Downloading 20
podman restart hopparr-e2e-hopparr > /dev/null
say restarted
follow "$bela" 3 Ready

say '== f. qBittorrent stops during the download'
request "$anna" 4 > /dev/null
follow "$anna" 4 Downloading 20
podman stop hopparr-e2e-qbittorrent > /dev/null
say stopped
expect 'the request is still shown, without progress' "$(get "$anna" "Hopparr/Requests?lang=hu" | jq -c '.[] | select(.TmdbId == 4) | [.Status, .Progress]')" '["Downloading",null]'
sleep 30
podman start hopparr-e2e-qbittorrent > /dev/null
say started
follow "$anna" 4 Ready

say '== Discord got'
discord
expect 'only the two messages that needed the admin' "$(discord | wc -l)" 2
say '== Jellyfin has'
get "$anna" 'Items?recursive=true&includeItemTypes=Movie&fields=ProviderIds,DateCreated' | jq -c '.Items[] | [.Name, .ProviderIds.Imdb]'
say 'All passed'
