#!/usr/bin/env bash
# The whole way of a movie, through the plugin's endpoints as normal Jellyfin users. Run dev/e2e/up.sh first; works once per up.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
speed 2300000 # Slow enough to watch a download.
request() { curl -sSf -H "Authorization: $1" -H 'Content-Type: application/json' -d "{\"TmdbId\":$2}" "$server/Hopparr/Requests"; }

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
expect 'Jellyfin has it with the IMDb ID and an English name' "$(jq -r .Path <<< "$item")" "/media/movies/$name/$name - BluRay-720p.mkv"
expect 'it is a link into the downloads' "$(podman exec hopparr-e2e-jellyfin readlink "/media/movies/$name/$name - BluRay-720p.mkv")" /downloads/Iron.Meadow.2020.mkv
expect 'it streams the right bytes' "$(get "$anna" "Videos/$(jq -r .Id <<< "$item")/stream?static=true" | sha256sum | cut -d' ' -f1)" \
  "$(podman exec hopparr-e2e-seeder sha256sum /downloads/Iron.Meadow.2020.mkv | cut -d' ' -f1)"

say '== b. it is no longer offered'
expect 'search results' "$(get "$anna" 'Hopparr/Search?q=x&lang=hu' | jq -c '[.[].tmdbId]')" '[2,3,4,8,9]'

say '== c. not found, one alert, picked by hand'
expect 'nothing acceptable' "$(request "$anna" 2 | jq -r .status)" NotFound
sleep 15
expect 'one Discord message' "$(discord | grep -c 'Elveszett hang')" 1
release="$(admin GET movies/2/releases | jq -c '.[0]')"
say "the admin sees: $release"
admin POST movies/2/download "$(jq -c '.release | {torrentId, name}' <<< "$release")" > /dev/null
follow "$anna" 2 Ready

say '== d. over the limit'
limit movies "$(get "$bela" Users/Me | jq -r .Id)" '"mode":"Custom","limit":{"count":0,"days":7}'
expect 'the request waits' "$(request "$bela" 3 | jq -r .status)" WaitingForApproval
sleep 7
expect 'Discord asks for approval' "$(discord | grep -c 'Harmadik part.*jóváhagyás')" 1
id="$(admin GET 'requests?finished=50' | jq -r '.requests[] | select(.request.tmdbId == 3).request.id')"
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
admin GET library/movies | jq -c '.movies[] | [.title, .imdbId, .tmdbId, (.versions[] | .kind, .sizeBytes, .resolution, .path)]'
expect 'a page holds what Jellyfin knows' "$(admin GET 'library/movies?q=fifth' | jq -c '[.total, (.movies[0] | .imdbId, .year, (.versions[0] | .kind, .resolution))]')" '[1,"tt0000005",2020,"Link",480]'
expect 'the second page is empty' "$(admin GET 'library/movies?start=50' | jq -c .movies)" '[]'
# version <title>: the endpoint of a movie's only version
version() { admin GET library/movies | jq -r --arg title "$1" '.movies[] | select(.title | startswith($title)) | "library/movies/\(.itemId)/versions/\(.versions[0].versionId)"'; }
# streams <title> <file in the seeder>
streams() {
  local item; item="$(admin GET library/movies | jq -r --arg title "$1" '.movies[] | select(.title | startswith($title)).itemId')"
  expect "$1 plays $2" "$(get "$anna" "Videos/$item/stream?static=true" | sha256sum | cut -d' ' -f1)" \
    "$(podman exec hopparr-e2e-seeder sha256sum "/downloads/$2" | cut -d' ' -f1)"
}
# plays <version ID> <file in the seeder>
plays() {
  expect "version $1 plays $2" "$(get "$anna" "Videos/$1/stream?static=true" | sha256sum | cut -d' ' -f1)" \
    "$(podman exec hopparr-e2e-seeder sha256sum "/downloads/$2" | cut -d' ' -f1)"
}
# as_admin <request ID>: how the admin sees it
as_admin() { admin GET 'requests?finished=50' | jq -c ".requests[] | select(.request.id == \"$1\")"; }
# reach <request ID> <jq condition on it>
reach() {
  local now last=''
  for _ in $(seq 300); do
    now="$(as_admin "$1")"
    status="$(jq -r '.request | "\(.status) watchable: \(.isWatchable)"' <<< "$now")"
    [[ "$status" == "$last" ]] || say "$(jq -r .torrentName <<< "$now"): $status, $(jq -c '.request | [.progress, .etaSeconds, .waitSeconds]' <<< "$now")"
    last="$status"
    if jq -e "$2" <<< "$now" > /dev/null; then return; fi
    sleep 0.5
  done
  fail "$now is not: $2"
}
# download <movie> <release>: prints the ID of the request that has it
download() {
  local release; release="$(admin GET "movies/$1/releases" | jq -c ".[] | select(.release.torrentId == \"$2\").release | {torrentId, name}")"
  admin POST "movies/$1/download" "$release" | jq -r .request.id
}
# versions <title>: resolution and path of each
versions() { admin GET library/movies | jq -c --arg title "$1" '[.movies[] | select(.title | startswith($title)).versions[] | [.resolution, .path]] | sort'; }

say '== h. another version of a movie of the old library, whose folder gets the right name'
old_item="$(version 'Fifth Road')"; old_item="${old_item#library/movies/}"; old_item="${old_item%%/*}"
curl -sSf -X POST -H "Authorization: $anna" "$server/UserPlayedItems/$old_item" > /dev/null
id="$(download 5 5-0)"
expect 'it is an extra' "$(as_admin "$id" | jq .isExtra)" true
reach "$id" '.request.status == "Ready"'
fifth='/media/movies/Fifth Road (2020) [imdbid-tt0000005]/Fifth Road (2020) [imdbid-tt0000005]'
for _ in $(seq 60); do [[ "$(versions 'Fifth Road' | jq length)" == 2 ]] && break; sleep 0.5; done
expect 'Jellyfin has one movie with both versions' "$(versions 'Fifth Road')" "[[480,\"$fifth - 360p.mkv\"],[720,\"$fifth - BluRay-720p.mkv\"]]"
expect 'and lists it once' "$(get "$anna" 'Items?recursive=true&includeItemTypes=Movie&searchTerm=fifth&fields=MediaSources' | jq -c '[.TotalRecordCount, (.Items[0].MediaSources | length)]')" '[1,2]'
copy="$(admin GET movies/5/releases | jq -c '.[0] | [.copy.versionId, .release.isDownloading]')"
plays "$(jq -r '.[0]' <<< "$copy")" Fifth.Road.2020.mkv
expect 'the old folder is gone' "$(on_disk 'ls /media/movies | grep -c Fifth')" 1
expect 'anna has still seen it' "$(get "$anna" 'Items?recursive=true&includeItemTypes=Movie&searchTerm=fifth' | jq -c '.Items[0].UserData.Played')" true

say '== i. another version of a movie that Hopparr imported, and only that is deleted again'
reach "$(download 1 1-1)" '.request.status == "Ready"'
iron="/media/movies/$name/$name"
expect 'Jellyfin has one movie with both versions' "$(versions 'Iron Meadow')" "[[720,\"$iron - BluRay-720p.mkv\"],[1080,\"$iron - BluRay-1080p.mkv\"]]"
copies="$(admin GET movies/1/releases | jq -c 'map({(.release.torrentId): .copy}) | add')"
plays "$(jq -r '."1-0".versionId' <<< "$copies")" Iron.Meadow.2020.mkv
plays "$(jq -r '."1-1".versionId' <<< "$copies")" Iron.Meadow.2020.1080p.mkv
path="library/movies/$(jq -r '."1-1" | "\(.itemId)/versions/\(.versionId)"' <<< "$copies")"
preview="$(admin GET "$path/deletion")"
admin POST "$path/deletion" "$(jq -c '{linkTarget, torrents: [.deletion.torrents[].hash], otherLinks: .deletion.otherLinks}' <<< "$preview")" > /dev/null
for _ in $(seq 40); do [[ "$(versions 'Iron Meadow' | jq length)" == 1 ]] && break; sleep 0.5; done
expect 'the first version is left' "$(versions 'Iron Meadow')" "[[720,\"$iron - BluRay-720p.mkv\"]]"

say '== j. watch a movie that is still downloading'
id="$(request "$anna" 8 | jq -r .id)"
reach "$id" '.request.isWatchable'
item="$(in_jellyfin 8)"
running_time() { get "$anna" "Items/$(jq -r .Id <<< "$item")" | jq -c '[(.RunTimeTicks / 10000000 | round), (.MediaStreams | length)]'; }
until [[ "$(running_time)" == '[40,1]' ]]; do sleep 0.5; [[ "$(as_admin "$id" | jq -r .request.status)" == Downloading ]] || fail "it became complete first: $(running_time)"; done
say 'ok: Jellyfin knows its running time'
beginning() { head -c 30000000 | sha256sum; }
expect 'its beginning plays' "$(curl -sSf -r 0-29999999 -H "Authorization: $anna" "$server/Videos/$(jq -r .Id <<< "$item")/stream?static=true" | beginning)" \
  "$(podman exec hopparr-e2e-seeder head -c 30000000 /downloads/Eighth.Hill.2020.mkv | beginning)"
expect 'everyone is told' "$(get "$bela" 'Hopparr/Downloads' | jq -c '[.[] | [.tmdbId, .status, .waitSeconds]]')" '[[8,"Downloading",0]]'
expect 'it is still incomplete' "$(as_admin "$id" | jq -c '.request | [.status, .progress < 1]')" '["Downloading",true]'
reach "$id" '.request.status == "Ready"'
expect 'the running time is still right' "$(running_time)" '[40,1]'
streams 'Eighth Hill' Eighth.Hill.2020.mkv

say '== k. pause, resume and stop a download that can be watched'
id="$(download 8 8-1)"
reach "$id" '.request.isWatchable'
expect 'Jellyfin has the unfinished version, too' "$(versions 'Eighth Hill' | jq length)" 2
expect 'it is paused' "$(admin POST "requests/$id/pause" | jq -c '.request | [.isPaused, .waitSeconds]')" '[true,null]'
before="$(as_admin "$id" | jq .request.progress)"
sleep 12
expect 'nothing is downloaded meanwhile' "$(as_admin "$id" | jq .request.progress)" "$before"
expect 'it goes on' "$(admin POST "requests/$id/resume" | jq .request.isPaused)" false
sleep 3
expect 'it is stopped, but its files stay' "$(admin POST "requests/$id/stop" '{"deleteFiles":false}' | jq -c '[.request.status, .torrentHash]')" '["Stopped",null]'
sleep 2
expect 'only the link is gone' "$(on_disk 'ls /downloads /media/movies/Eighth* | grep -c "Eighth.*1080p" || true')" 1
expect 'the same release continues' "$(download 8 8-1)" "$id"
reach "$id" ".request.progress >= $before and .request.waitSeconds != null and .sizeBytes > 0"
expect 'it is stopped with its files' "$(admin POST "requests/$id/stop" '{"deleteFiles":true}' | jq -c '[.request.status, .torrentHash]')" '["Stopped",null]'
expect 'without its torrent' "$(qbt info | jq '[.[] | select(.name | test("Eighth.*1080p"))] | length')" 0
sleep 2
expect 'or its file or link' "$(on_disk 'ls /downloads /media/movies/Eighth* | grep -c "Eighth.*1080p" || true')" 0
for _ in $(seq 40); do [[ "$(versions 'Eighth Hill' | jq length)" == 1 ]] && break; sleep 0.5; done
expect 'Jellyfin has only the complete version' "$(versions 'Eighth Hill' | jq -c 'map(.[0])')" '[720]'

say '== l. someone removes the torrent in qBittorrent'
expect 'the same request takes the release again' "$(download 8 8-1)" "$id"
reach "$id" '.request.isWatchable'
qbt delete -d "hashes=$(as_admin "$id" | jq -r .torrentHash)&deleteFiles=true"
removed=$(date +%s)
reach "$id" '.failure == "TorrentMissing"'
(( $(date +%s) - removed <= 30 )) || fail 'that took too long'
expect 'its link is gone' "$(on_disk 'ls /media/movies/Eighth*')" 'Eighth Hill (2020) [imdbid-tt0000008] - BluRay-720p.mkv'

say '== m. import a file of a torrent from before Hopparr'
pack="$(admin GET downloads | jq -r '.[] | select(.name == "Old.Pack").hash')"
expect 'its videos' "$(admin GET "downloads/$pack/videos" | jq -c 'map(.path) | sort')" '["Old.Pack/Fifth.Road.mkv","Old.Pack/Seventh.Lake.mkv","Old.Pack/Sixth.Moon.mkv"]'
id="$(admin POST movies/9/import "{\"hash\":\"$pack\",\"path\":\"Old.Pack/Seventh.Lake.mkv\"}" | jq -r .request.id)"
reach "$id" '.request.status == "Ready"'
streams 'Ninth Cave' Old.Pack/Seventh.Lake.mkv
path="$(version 'Ninth Cave')"
admin POST "$path/deletion" "$(admin GET "$path/deletion" | jq -c '{linkTarget, torrents: [], otherLinks: []}')" > /dev/null

# gone <movie>: waits until Jellyfin no longer lists it
gone() { for _ in $(seq 60); do [[ -n "$(in_jellyfin "$1")" ]] || { say "ok: Jellyfin no longer lists movie $1"; return; }; sleep 0.5; done; fail "movie $1 is still listed"; }

say '== n. delete the link only, and request the movie again'
path="$(version 'Third Shore')"
preview="$(admin GET "$path/deletion")"; say "$preview"
expect 'the preview' "$(jq -c '[.linkTarget, .deletion.torrents[0].name, .deletion.torrents[0].requiredSeedSeconds > 170000, .deletion.otherLinks]' <<< "$preview")" '["/downloads/Third.Shore.2020.mkv","Third.Shore.2020.mkv",true,[]]'
say "$(admin POST "$path/deletion" "$(jq -c '{linkTarget, torrents: [], otherLinks: []}' <<< "$preview")")"
gone 3
expect 'the download is still there' "$(on_disk 'ls /downloads | grep Third')" Third.Shore.2020.mkv
sleep 5 # Hopparr remembers the library for that long.
request "$anna" 3 > /dev/null
follow "$anna" 3 Ready

say '== o. delete with the torrent, and request the movie again'
path="$(version 'Fourth Gate')"
preview="$(admin GET "$path/deletion")"
admin POST "$path/deletion" "$(jq -c '{linkTarget, torrents: [.deletion.torrents[].hash], otherLinks: .deletion.otherLinks}' <<< "$preview")" > /dev/null
gone 4
sleep 5
expect 'the download is gone' "$(on_disk 'ls /downloads | grep -c Fourth || true')" 0
expect 'it starts from nothing' "$(request "$anna" 4 | jq -r .status)" Downloading
follow "$anna" 4 Ready

say '== p. delete a torrent with several movies'
path="$(version 'Sixth Moon')"
preview="$(admin GET "$path/deletion")"; say "$preview"
seventh='/media/movies/Seventh Lake (2020) [imdbid-tt0000007]/Seventh Lake (2020) [imdbid-tt0000007].mkv'
expect 'the preview names the other movies' "$(jq -r '.deletion.otherLinks | sort[]' <<< "$preview")" "$fifth - 360p.mkv"$'\n'"$seventh"
if admin POST "$path/deletion" "$(jq -c '{linkTarget, torrents: [.deletion.torrents[].hash], otherLinks: []}' <<< "$preview")" 2> /dev/null; then fail 'it was deleted without accepting the other movies'; fi
say 'ok: refused without accepting the other movies'
expect 'nothing was deleted by that' "$(on_disk 'ls /downloads/Old.Pack | wc -l; ls /media/movies/S*/*.mkv | wc -l')" $'3\n2'
result="$(admin POST "$path/deletion" "$(jq -c '{linkTarget, torrents: [.deletion.torrents[].hash], otherLinks: .deletion.otherLinks}' <<< "$preview")")"; say "$result"
expect 'the links are gone, the unknown file is not' "$(jq -c '[(.deleted | length), (.leftBehind | sort)]' <<< "$result")" '[3,["/media/movies/Fifth Road (2020) [imdbid-tt0000005]/Fifth Road (2020) [imdbid-tt0000005] - BluRay-720p.mkv","/media/movies/Sixth Moon (2020) [imdbid-tt0000006]/notes.txt"]]'
gone 6
gone 7
expect 'the other version is still there' "$(versions 'Fifth Road')" "[[720,\"$fifth - BluRay-720p.mkv\"]]"
sleep 2
expect 'the files of the torrent are gone' "$(on_disk 'ls -d /downloads/Old.Pack 2> /dev/null || true')" ''

say '== q. report a problem'
item="$(in_jellyfin 3 | jq -r .Id)"
report() { curl -sS -o /dev/null -w '%{http_code}' -H "Authorization: $anna" -H 'Content-Type: application/json' -d "$1" "$server/Hopparr/Reports"; }
expect 'it is sent' "$(report "{\"itemId\":\"$item\",\"problem\":\"Audio\",\"message\":\"Csak *angol*\"}")" 200
expect 'not for something unknown' "$(report '{"itemId":"7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11","problem":"Audio"}')" 404
expect 'the admin sees who reported what' "$(admin GET 'reports?closed=50' | jq -c '.reports[] | select(.report.item.kind == "Movie" and .reporter) | [.report.item.imdbId, .report.problem, .report.message, .report.status, .reporter.userName]')" '["tt0000003","Audio","Csak *angol*","Open","anna"]'
sleep 7
expect 'Discord says so' "$(discord | grep -c 'anna hibát jelentett (hang)')" 1
id="$(admin GET 'reports?closed=50' | jq -r 'first(.reports[] | select(.report.item.kind == "Movie" and .reporter)).report.id')"
expect 'resolved' "$(admin POST "reports/$id/resolve" | jq -r .report.status)" Resolved
expect 'the user sees that' "$(get "$anna" Hopparr/Reports | jq -c '[.[] | select(.item.kind == "Movie").status]')" '["Resolved"]'
expect 'and nobody else' "$(get "$bela" Hopparr/Reports | jq -c 'map(select(.item.kind == "Movie"))')" '[]'

say '== r. the scan finds a folder with a wrong name, and it is fixed'
scan() {
  admin POST scan > /dev/null
  until admin GET scan | jq -e '.isRunning | not' > /dev/null; do sleep 0.5; done
  admin GET scan | jq -c '.last | [.outcome, .unchecked]'
}
# problem <kind> <IMDb ID>: the open report
problem() { admin GET 'reports?closed=0' | jq -c ".reports[] | select(.finding and .report.problem == \"$1\" and .report.item.imdbId == \"$2\")"; }
status() { admin GET 'reports?closed=50' | jq -r ".reports[] | select(.report.id == \"$1\") | \"\(.report.status) \(.fix)\""; }
# fix <report ID> [what happens to the old versions]
fix() { admin POST reports/fix "{\"reports\":[\"$1\"],\"oldVersions\":\"${2:-Keep}\"}" | jq -r '.[0].fix'; }
solved() { for _ in $(seq 240); do [[ "$(status "$1")" == Resolved* ]] && { say "ok: $2"; return; }; sleep 0.5; done; fail "$2: $(status "$1")"; }
third='Third Shore (2020) [imdbid-tt0000003]'
curl -sSf -X POST -H "Authorization: $anna" "$server/UserPlayedItems/$(in_jellyfin 3 | jq -r .Id)" > /dev/null
on_disk "cd /media/movies && mv '$third' 'Third Shore [imdbid-tt0000003]' && echo x > 'Third Shore [imdbid-tt0000003]/poster.jpg'"
curl -sSf -X POST -H "Authorization: $administrator" "$server/Library/Refresh"
until [[ "$(in_jellyfin 3 | jq -r .Path)" == '/media/movies/Third Shore [imdbid-tt0000003]/'* ]]; do sleep 0.5; done
sleep 5 # Hopparr remembers the library for that long.
expect 'it finishes' "$(scan)" '["Finished",0]'
found="$(problem Folder tt0000003)"
expect 'the folder' "$(jq -c '.finding | [.files, .folder]' <<< "$found")" "[[\"/media/movies/Third Shore [imdbid-tt0000003]\"],\"/media/movies/$third\"]"
id="$(jq -r .report.id <<< "$found")"
expect 'what would change' "$(admin GET "reports/$id/fix" | jq '.moves | length')" 2
expect 'it is fixed' "$(fix "$id")" Running
expect 'at once' "$(on_disk "LC_ALL=C ls '/media/movies/$third'")" "$third - BluRay-720p.mkv"$'\n'poster.jpg
solved "$id" 'and solved when Jellyfin knows'
expect 'Jellyfin has it there' "$(in_jellyfin 3 | jq -r .Path)" "/media/movies/$third/$third - BluRay-720p.mkv"
expect 'and still knows that anna saw it' "$(get "$anna" 'Items?recursive=true&includeItemTypes=Movie&searchTerm=third' | jq -c '.Items[0].UserData.Played')" true
streams 'Third Shore' Third.Shore.2020.mkv

say '== s. a movie outside the profile gets a better version'
speed 8000000
before="$(admin GET settings | jq -c .profile)"
admin PATCH settings "$(jq -c '{profile: (.qualities = [{quality: "BluRay1080", minGiB: null, maxGiB: 20, lastResortGiB: null}])}' <<< "$before")" > /dev/null
expect 'it finishes' "$(scan)" '["Finished",0]'
nothing="$(problem Quality tt0000002 | jq -r .report.id)"
expect 'nothing fits for one of them' "$(fix "$nothing" DeleteTorrents)" NothingFound
id="$(problem Quality tt0000001 | jq -r .report.id)"
expect 'the other one is downloading' "$(fix "$id" DeleteTorrents)" Running
solved "$id" 'and solved'
expect 'the old version is gone' "$(versions 'Iron Meadow')" "[[1080,\"$iron - BluRay-1080p.mkv\"]]"
streams 'Iron Meadow' Iron.Meadow.2020.1080p.mkv
expect 'its torrent still has to seed' "$(qbt info | jq '[.[] | select(.name == "Iron.Meadow.2020.mkv")] | length')" 1
admin PATCH settings "{\"profile\":$before}" > /dev/null

say '== t. the page of a movie, which is removed with its folder'
page="$(admin GET 'media/movies?id=3&lang=en')"
expect 'what it is' "$(jq -c '[.info.title, .info.year, .info.imdbId, (.items | length)]' <<< "$page")" '["Third Shore",2020,"tt0000003",1]'
expect 'its folder' "$(jq -c .folders <<< "$page")" "[{\"path\":\"/media/movies/$third\",\"obstacle\":null}]"
expect 'everything in it' "$(jq -c '[.files[] | [(.path | split("/")[-1]), .kind, .video != null]] | sort' <<< "$page")" "[[\"$third - BluRay-720p.mkv\",\"Link\",true],[\"poster.jpg\",\"RealFile\",false]]"
media='{"id":3,"itemId":null}'
files="$(admin POST media/movies/deletion-preview "{\"media\":$media,\"paths\":null}" | jq -c '{files, realVideos}')"
expect 'nothing is left behind' "$(admin POST media/movies/deletion "$(jq -c --argjson media "$media" '. + {media: $media, paths: null, torrents: [], otherLinks: []}' <<< "$files")" | jq -c .leftBehind)" '[]'
expect 'the folder is gone' "$(on_disk 'ls /media/movies | grep -c Third || true')" 0
expect 'the download is not' "$(qbt info | jq '[.[] | select(.name | startswith("Third"))] | length')" 1
gone 3
expect 'the page works without files' "$(admin GET 'media/movies?id=3&lang=en' | jq -c '[.info.title, .items, .files]')" '["Third Shore",[],[]]'

say '== Discord got'
discord
expect 'only the four messages that needed the admin' "$(discord | grep -c .)" 4
say '== Jellyfin has'
get "$anna" 'Items?recursive=true&includeItemTypes=Movie&fields=ProviderIds,DateCreated' | jq -c '.Items[] | [.Name, .ProviderIds.Imdb]'
say 'All passed'
