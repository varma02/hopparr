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
administrator="$(login admin admin-test)"
anna="$(login anna anna-test)"
bela="$(login béla bela-test)"
get() { curl -sSf -H "Authorization: $1" "$server/$2"; }
request() { curl -sSf -H "Authorization: $1" -H 'Content-Type: application/json' -d "{\"TmdbId\":$2}" "$server/Hopparr/Requests"; }
# admin <method> <path> [json]
admin() { curl -sSf -X "$1" -H "Authorization: $administrator" -H 'Content-Type: application/json' -d "${3:-}" "$server/Hopparr/Admin/$2"; }
discord() { podman logs hopparr-e2e-hopparr 2>&1 | sed -n 's/^DISCORD //p' | jq -r .content; }

# follow <user> <movie> <status> [progress]: takes the newest request for the movie, prints every change until the status, and with it the progress in percent, is reached.
follow() {
  local last='' now status
  for _ in $(seq 900); do
    now="$(get "$1" "Hopparr/Requests?lang=hu" 2>/dev/null | jq -r "first(.[] | select(.tmdbId == $2)) | \"\(.status) \((.progress // 0) * 100 | floor)% eta \(.etaSeconds // \"?\")\"")" || now=''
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
expect 'the request starts downloading at once' "$(request "$anna" 1 | jq -r .status)" Downloading
follow "$anna" 1 Downloading 20
expect 'someone else sees that it is requested' "$(get "$bela" 'Hopparr/Search?q=x&lang=hu' | jq -c '.[] | select(.tmdbId == 1).request | [.status, .isMine]')" '["Downloading",false]'
id="$(get "$anna" 'Hopparr/Requests?lang=hu' | jq -r '.[0].id')"
expect 'and can follow it without joining' "$(get "$bela" "Hopparr/Requests/$id?lang=hu" | jq -c '[.title, .isMine]')" '["Vasrét",false]'
expect 'and can join' "$(request "$bela" 1 | jq -c '[.tmdbId, .isMine]')" '[1,true]'
follow "$bela" 1 Importing
follow "$anna" 1 Ready
item="$(in_jellyfin 1)"
name='Iron Meadow (2020) [imdbid-tt0000001]'
expect 'Jellyfin has it with the IMDb ID and an English name' "$(jq -r .Path <<< "$item")" "/media/movies/$name/$name.mkv"
expect 'it is a link into the downloads' "$(podman exec hopparr-e2e-jellyfin readlink "/media/movies/$name/$name.mkv")" /downloads/Iron.Meadow.2020.mkv
expect 'it streams the right bytes' "$(get "$anna" "Videos/$(jq -r .Id <<< "$item")/stream?static=true" | sha256sum | cut -d' ' -f1)" \
  "$(podman exec hopparr-e2e-seeder sha256sum /downloads/Iron.Meadow.2020.mkv | cut -d' ' -f1)"

say '== b. it is no longer offered'
expect 'search results' "$(get "$anna" 'Hopparr/Search?q=x&lang=hu' | jq -c '[.[].tmdbId]')" '[2,3,4]'

say '== c. not found, one alert, picked by hand'
expect 'nothing acceptable' "$(request "$anna" 2 | jq -r .status)" NotFound
sleep 15
expect 'one Discord message' "$(discord | grep -c 'Elveszett hang')" 1
release="$(admin GET movies/2/releases | jq -c '.[0]')"
say "the admin sees: $release"
admin POST movies/2/download "$(jq -c '{torrentId, name}' <<< "$release")" > /dev/null
follow "$anna" 2 Ready

say '== d. over the limit'
bela_id="$(get "$bela" Users/Me | jq -r .Id)"
admin PUT users/limits "{\"userId\":\"${bela_id:0:8}-${bela_id:8:4}-${bela_id:12:4}-${bela_id:16:4}-${bela_id:20}\",\"mode\":\"Custom\",\"limit\":{\"movies\":0,\"days\":7}}" > /dev/null
expect 'the request waits' "$(request "$bela" 3 | jq -r .status)" WaitingForApproval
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
expect 'the request is still shown, without progress' "$(get "$anna" "Hopparr/Requests?lang=hu" | jq -c '.[] | select(.tmdbId == 4) | [.status, .progress]')" '["Downloading",null]'
sleep 30
podman start hopparr-e2e-qbittorrent > /dev/null
say started
follow "$anna" 4 Ready

say '== g. the library, with movies from before Hopparr'
until [[ "$(admin GET library/movies | jq .total)" == 7 ]]; do sleep 1; done
admin GET library/movies | jq -c '.movies[] | [.title, .imdbId, .tmdbId, (.versions[] | .kind, .sizeBytes, .height, .path)]'
expect 'a page holds what Jellyfin knows' "$(admin GET 'library/movies?q=fifth' | jq -c '[.total, (.movies[0] | .imdbId, .year, (.versions[0] | .kind, .height))]')" '[1,"tt0000005",2020,"Link",360]'
expect 'the second page is empty' "$(admin GET 'library/movies?start=50' | jq -c .movies)" '[]'
# version <title>: the endpoint of a movie's only version
version() { admin GET library/movies | jq -r --arg title "$1" '.movies[] | select(.title | startswith($title)) | "library/movies/\(.itemId)/versions/\(.versions[0].versionId)"'; }
on_disk() { podman exec hopparr-e2e-jellyfin sh -c "$1"; }
# streams <title> <file in the seeder>
streams() {
  local item; item="$(admin GET library/movies | jq -r --arg title "$1" '.movies[] | select(.title | startswith($title)).itemId')"
  expect "$1 plays $2" "$(get "$anna" "Videos/$item/stream?static=true" | sha256sum | cut -d' ' -f1)" \
    "$(podman exec hopparr-e2e-seeder sha256sum "/downloads/$2" | cut -d' ' -f1)"
}
# replace <title> <release>, then follows it as the admin
replace() {
  local path release id now last=''
  path="$(version "$1")"
  release="$(admin GET "${path%/versions/*}/releases" | jq -c ".[] | select(.torrentId == \"$2\") | {torrentId, name}")"
  id="$(admin POST "$path/replace" "$release" | jq -r .request.id)"
  for _ in $(seq 300); do
    now="$(admin GET requests | jq -r ".[] | select(.request.id == \"$id\") | .request.status")"
    [[ "$now" == "$last" ]] || say "$1: $now"
    if [[ "$now" == Downloading && "$last" != Downloading ]]; then streams "$1" "$3"; fi
    last="$now"
    [[ "$now" != Failed ]] || fail "$1: $(admin GET requests | jq -c '.[0]')"
    [[ "$now" != Ready ]] || return 0
    sleep 0.5
  done
  fail "$1 was not replaced"
}

say '== h. replace a movie of the old library'
old_item="$(version 'Fifth Road')"; old_item="${old_item#library/movies/}"; old_item="${old_item%%/*}"
curl -sSf -X POST -H "Authorization: $anna" "$server/UserPlayedItems/$old_item" > /dev/null
replace 'Fifth Road' 5-0 Old.Pack/Fifth.Road.mkv
streams 'Fifth Road' Fifth.Road.2020.mkv
expect 'the new file is listed' "$(admin GET 'library/movies?q=fifth' | jq -c '[.total, .movies[0].versions[0].height]')" '[1,720]'
expect 'the old link and its folder are gone' "$(on_disk 'ls /media/movies | grep Fifth; ls /media/movies/Fifth*')" $'Fifth Road (2020) [imdbid-tt0000005]\nFifth Road (2020) [imdbid-tt0000005].mkv'
expect 'the old torrent keeps its file' "$(on_disk 'ls /downloads/Old.Pack')" $'Fifth.Road.mkv\nSeventh.Lake.mkv\nSixth.Moon.mkv'
say "anna had seen it; seen now: $(get "$anna" 'Items?recursive=true&includeItemTypes=Movie&searchTerm=fifth' | jq -c '.Items[0].UserData.Played')"

say '== i. replace a movie that Hopparr imported, under the same name'
replace 'Iron Meadow' 1-1 Iron.Meadow.2020.mkv
for _ in $(seq 20); do [[ "$(admin GET 'library/movies?q=iron' | jq '.movies[0].versions[0].height')" == 1080 ]] && break; sleep 1; done
expect 'Jellyfin noticed the new file' "$(admin GET 'library/movies?q=iron' | jq '.movies[0].versions[0].height')" 1080
streams 'Iron Meadow' Iron.Meadow.2020.1080p.mkv

# gone <movie>: waits until Jellyfin no longer lists it
gone() { for _ in $(seq 60); do [[ -n "$(in_jellyfin "$1")" ]] || { say "ok: Jellyfin no longer lists movie $1"; return; }; sleep 0.5; done; fail "movie $1 is still listed"; }

say '== j. delete the link only, and request the movie again'
path="$(version 'Third Shore')"
preview="$(admin GET "$path/deletion")"; say "$preview"
expect 'the preview' "$(jq -c '[.linkTarget, .torrents[0].name, .torrents[0].requiredSeedSeconds > 170000, .otherLinks]' <<< "$preview")" '["/downloads/Third.Shore.2020.mkv","Third.Shore.2020.mkv",true,[]]'
say "$(admin POST "$path/deletion" "$(jq -c '{linkTarget, torrents: [], otherLinks: []}' <<< "$preview")")"
gone 3
expect 'the download is still there' "$(on_disk 'ls /downloads | grep Third')" Third.Shore.2020.mkv
sleep 5 # Hopparr remembers the library for that long.
request "$anna" 3 > /dev/null
follow "$anna" 3 Ready

say '== k. delete with the torrent, and request the movie again'
path="$(version 'Fourth Gate')"
preview="$(admin GET "$path/deletion")"
admin POST "$path/deletion" "$(jq -c '{linkTarget, torrents: [.torrents[].hash], otherLinks}' <<< "$preview")" > /dev/null
gone 4
sleep 5
expect 'the download is gone' "$(on_disk 'ls /downloads | grep -c Fourth || true')" 0
expect 'it starts from nothing' "$(request "$anna" 4 | jq -r .status)" Downloading
follow "$anna" 4 Ready

say '== l. delete a torrent with several movies'
path="$(version 'Sixth Moon')"
preview="$(admin GET "$path/deletion")"; say "$preview"
seventh='/media/movies/Seventh Lake (2020) [imdbid-tt0000007]/Seventh Lake (2020) [imdbid-tt0000007].mkv'
expect 'the preview names the other movie' "$(jq -r '.otherLinks[]' <<< "$preview")" "$seventh"
if admin POST "$path/deletion" "$(jq -c '{linkTarget, torrents: [.torrents[].hash], otherLinks: []}' <<< "$preview")" 2> /dev/null; then fail 'it was deleted without accepting the other movie'; fi
say 'ok: refused without accepting the other movie'
expect 'nothing was deleted by that' "$(on_disk 'ls /downloads/Old.Pack | wc -l; ls /media/movies/S*/*.mkv | wc -l')" $'3\n2'
result="$(admin POST "$path/deletion" "$(jq -c '{linkTarget, torrents: [.torrents[].hash], otherLinks}' <<< "$preview")")"; say "$result"
expect 'both links are gone, the unknown file is not' "$(jq -c '[(.deleted | length), .leftBehind]' <<< "$result")" '[2,["/media/movies/Sixth Moon (2020) [imdbid-tt0000006]/notes.txt"]]'
gone 6
gone 7
sleep 2
expect 'the files of the torrent are gone' "$(on_disk 'ls -d /downloads/Old.Pack 2> /dev/null || true')" ''

say '== Discord got'
discord
expect 'only the two messages that needed the admin' "$(discord | wc -l)" 2
say '== Jellyfin has'
get "$anna" 'Items?recursive=true&includeItemTypes=Movie&fields=ProviderIds,DateCreated' | jq -c '.Items[] | [.Name, .ProviderIds.Imdb]'
say 'All passed'
