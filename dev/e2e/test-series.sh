#!/usr/bin/env bash
# The whole way of a series, through the plugin's endpoints as normal Jellyfin users. Run dev/e2e/up.sh first; works once per up.
# It moves Hopparr's clock forward to let episodes air, so it must start within three days of up.sh.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
tags=720p.WEB-DL.x264.HUN.ENG-E2E

# request <user> <series> <seasons as JSON>
request() {
  curl -sS -H "Authorization: $1" -H 'Content-Type: application/json' -d "{\"Seasons\":$3}" "$server/Hopparr/Series/$2/Requests?lang=hu"
}
# season <series> <number>: its newest request, as admins see it
season() {
  admin GET 'series/requests?lang=hu&finished=50' | jq -c "first(.requests[] | select(.request.tvdbId == $1 and .request.season == $2))"
}
season_id() { season "$1" "$2" | jq -r .request.id; }
# reach <series> <season> <jq condition on its request> [seconds]: prints every change until then
reach() {
  local now='' shown last='' end=$(( $(date +%s) + ${4:-240} ))
  while (( $(date +%s) < end )); do
    now="$(season "$1" "$2" 2> /dev/null)" || now=''
    if [[ -n "$now" ]]; then
      shown="$(jq -r '"\(.request.status), \(.request.inLibrary) of \(.request.aired)/\(.request.episodes)"' <<< "$now")"
      [[ "$shown" == "$last" ]] || say "series $1 season $2: $shown"
      last="$shown"
      if jq -e "$3" <<< "$now" > /dev/null; then return; fi
      [[ "$shown" != Failed* ]] || break
    fi
    sleep 0.5
  done
  fail "series $1 season $2 did not reach $3: $now"
}
ready() { reach "$1" "$2" '.request.status == "Ready"' "${3:-240}"; }
# wait_for <what> <seconds> <command...>
wait_for() {
  local end=$(( $(date +%s) + $2 ))
  until "${@:3}"; do
    (( $(date +%s) < end )) || fail "$1 took longer than $2 s"
    sleep 0.5
  done
  say "ok: $1"
}

# episodes <title>: what Jellyfin has of a series, as [[season, episode, ID, path, seconds, played]]. In the middle of a scan it
# lists a new one for a moment without its number.
episodes() {
  get "$anna" 'Items?recursive=true&includeItemTypes=Episode&isMissing=false&fields=Path,MediaSources&sortBy=ParentIndexNumber,IndexNumber' \
    | jq -c --arg title "$1" '[.Items[] | select(.SeriesName == $title and .IndexNumber != null)
      | [.ParentIndexNumber, .IndexNumber, .Id, .Path, (.RunTimeTicks // 0) / 10000000, .UserData.Played]]'
}
# listed <title>: "1x01 1x02"
listed() { episodes "$1" | jq -r 'map("\(.[0])x0\(.[1])") | join(" ")'; }
is_listed() { [[ "$(listed "$1")" == "$2" ]]; }
item() { episodes "$1" | jq -r ".[] | select(.[0] == $2 and .[1] == $3)[2]"; }
# plays <title> <season> <episode> <file in the seeder>
plays() {
  expect "$1 $2x$3 plays the right bytes" "$(get "$anna" "Videos/$(item "$1" "$2" "$3")/stream?static=true" | sha256sum | cut -d' ' -f1)" \
    "$(podman exec hopparr-e2e-seeder sha256sum "/downloads/$4" | cut -d' ' -f1)"
}
# torrents <start of the name>: what qBittorrent says of it
torrents() { qbt info | jq -c --arg name "$1" '[.[] | select(.name | startswith($name))]'; }
torrent() { torrents "$1" | jq -c '.[0]'; }
# wanted <start of the name>: its files that are downloaded, without folders
wanted() { qbt "files?hash=$(torrent "$1" | jq -r .hash)" | jq -c '[.[] | select(.priority > 0).name | split("/")[-1]] | sort'; }

# priorities <start of the name>: of its episodes in qBittorrent, "S01E01:7 S01E02:6"
priorities() {
  qbt "files?hash=$(torrent "$1" | jq -r .hash)" \
    | jq -r '[.[] | select(.name | test("/Sample/") | not) | .priority as $p | .name | capture("(?<e>S\\d\\dE\\d\\d)[^/]*\\.mkv$") | "\(.e):\($p)"] | sort | join(" ")'
}

# seeder_comes_back <start of the name>: has the seeder announce itself until the torrent has it as a seed again. When a complete
# torrent is given more files, qBittorrent 5.2.4 does not connect again to the seeds that it knows. It only does so once it learns of
# a new peer, or a seed connects by itself after its next announce, up to 30 minutes later. No reannounce, restart or recheck on its
# own side helps, except for ServerSettings.AddsUnreachablePeer, see section c.
seeder_comes_back() {
  local hash; hash="$(torrent "$1" | jq -r .hash)"
  wait_for 'the seeder is back' 180 has_seed "$1" "$hash"
}
has_seed() {
  torrent "$1" | jq -e '.num_seeds > 0 or .progress == 1' > /dev/null && return
  podman exec hopparr-e2e-seeder sh -c 'curl -sSf -H "Authorization: Bearer $(cat /tmp/api-key)" -d "hashes=$0" http://127.0.0.1:8080/api/v2/torrents/reannounce' "$2"
  sleep 3
  return 1
}

# told <what> <number> <pattern>: waits for so many Discord messages like that. What is settled before it is sent is not sent any more.
told() { wait_for "$1" 15 eval "[[ \"\$(discord | grep -c '$3')\" == $2 ]]"; }

hopparr() { podman exec hopparr-e2e-hopparr sh -c "$1"; }
shift_now() { hopparr 'cat /data/e2e-clock 2> /dev/null || echo 0'; }
# later <seconds>: moves Hopparr's clock. In one step, so that it never reads half a number.
later() { hopparr "echo $(( $(shift_now) + $1 )) > /data/clock.new && mv /data/clock.new /data/e2e-clock"; say "-- $(( $1 / 60 )) minutes later"; }
# move_to <time> <seconds>: to this long after that time
move_to() {
  local ahead=$(( $(date -d "$1" +%s) + $2 - $(date +%s) - $(shift_now) ))
  (( ahead > 0 )) || fail "$1 is over already"
  later "$ahead"
}
now_ms() { date +%s%3N; }
seconds() { printf '%d.%d s' $(( $1 / 1000 )) $(( $1 % 1000 / 100 )); }

say '== a. the very first series of an empty library'
speed 3000000
began=$(now_ms)
expect 'the request starts downloading at once' "$(request "$anna" 108 '[1]' | jq -c '.[0] | [.title, .status]')" '["Első fény","Downloading"]'
say "MEASURED request until downloading: $(seconds $(( $(now_ms) - began )))"
ready 108 1
say "MEASURED request until ready, first series of all: $(seconds $(( $(now_ms) - began )))"
expect 'Jellyfin has it' "$(listed 'First Light')" '1x01 1x02'

say '== b. a finished season out of a pack with two'
speed 700000
expect 'the search finds it' "$(get "$anna" 'Hopparr/Series?q=silver&lang=hu' | jq -c '[.[] | [.tvdbId, .imdbId, .title, .isInLibrary]]')" '[[101,"tt0000101","Ezüst kikötő",false]]'
expect 'both seasons can be requested' "$(get "$anna" 'Hopparr/Series/101?lang=hu' | jq -c '[.seasons[] | [.number, .episodes, .inLibrary, .state]]')" \
  '[[1,3,0,"Requestable"],[2,3,0,"Requestable"]]'
began=$(now_ms)
expect 'it starts downloading at once' "$(request "$anna" 101 '[1]' | jq -c '.[0] | [.season, .status, .isMine]')" '[1,"Downloading",true]'
say "MEASURED request until downloading: $(seconds $(( $(now_ms) - began )))"
expect 'only this season, its subtitle, sample and NFO' "$(wanted Silver.Harbor)" \
  "[\"Silver.Harbor.S01E01.$tags.hun.srt\",\"Silver.Harbor.S01E01.$tags.mkv\",\"Silver.Harbor.S01E02.$tags.mkv\",\"Silver.Harbor.S01E03.$tags.mkv\",\"Silver.Harbor.nfo\",\"sample-silver.harbor.s01e01.mkv\"]"
expect 'the first episode has the maximum priority, and the second one a high one' "$(priorities Silver.Harbor)" \
  'S01E01:7 S01E02:6 S01E03:1 S02E01:0 S02E02:0 S02E03:0'
hash="$(torrent Silver.Harbor | jq -r .hash)"
declare -A completed=() appeared=()
early=0 order=''
end=$(( $(date +%s) + 240 ))
until (( ${#appeared[@]} == 3 )); do
  (( $(date +%s) < end )) || fail 'the episodes did not appear'
  for n in $(qbt "files?hash=$hash" | jq -r '.[] | select(.progress >= 1).name | capture("S01E0(?<n>\\d)\\..*mkv$").n'); do
    [[ -n "${completed[$n]:-}" ]] || { completed[$n]=$(now_ms); order+=$n; say "episode $n is complete"; }
  done
  for n in $(episodes 'Silver Harbor' | jq -r '.[][1]'); do
    [[ -n "${appeared[$n]:-}" ]] && continue
    appeared[$n]=$(now_ms)
    [[ -n "${completed[$n]:-}" ]] || fail "episode $n is in Jellyfin before it is complete"
    say "MEASURED complete until listed in Jellyfin, episode $n: $(seconds $(( appeared[$n] - completed[$n] )))"
    (( ${#completed[@]} == 3 )) || early=1
  done
  sleep 0.3
done
expect 'they came one by one while others were still downloading' "$early" 1
expect 'in their order' "$order" 123
ready 101 1
pack="Silver.Harbor.S01-S02.$tags"
silver='Silver Harbor (2021) [imdbid-tt0000101]'
expect 'the names in the library' "$(on_disk "cd '/media/series/$silver' && find . -mindepth 1 | sort")" \
  $'./Season 01\n./Season 01/Silver Harbor S01E01.hu.srt\n./Season 01/Silver Harbor S01E01.mkv\n./Season 01/Silver Harbor S01E02.mkv\n./Season 01/Silver Harbor S01E03.mkv'
for n in 1 2 3; do plays 'Silver Harbor' 1 "$n" "$pack/Silver.Harbor.S01.$tags/Silver.Harbor.S01E0$n.$tags.mkv"; done
expect 'the other season is not on the disk' "$(on_disk "find /downloads -name '*Silver*S02E0*.mkv'")" ''
expect 'it shows as in the library' "$(get "$bela" 'Hopparr/Series/101?lang=hu' | jq -c '[.series.isInLibrary, (.seasons[] | [.number, .inLibrary, .state])]')" \
  '[true,[1,3,"InLibrary"],[2,0,"Requestable"]]'
expect 'and is not requested twice' "$(request "$bela" 101 '[1]' | jq -c .)" '{"reason":"AlreadyInLibrary"}'

say '== c. the other season of the same pack, with a peer that nobody can reach'
wakes_seeds() { admin PATCH settings "{\"addsUnreachablePeer\":$1}" > /dev/null; }
expect 'that is off by default' "$(admin GET settings | jq .addsUnreachablePeer)" false
wakes_seeds true
began=$(now_ms)
expect 'it starts downloading at once' "$(request "$bela" 101 '[2]' | jq -c '.[0] | [.season, .status]')" '[2,"Downloading"]'
expect 'no second torrent' "$(torrents Silver.Harbor | jq length)" 1
expect 'every file is wanted' "$(qbt "files?hash=$hash" | jq -c 'map(.priority > 0) | all')" true
expect 'its first episodes come first, too' "$(priorities Silver.Harbor)" 'S01E01:7 S01E02:6 S01E03:1 S02E01:7 S02E02:6 S02E03:1'
# qBittorrent waits 60 s before it connects to a seed again.
wait_for 'the download goes on by itself' 90 eval '[[ "$(torrent Silver.Harbor | jq ".num_seeds > 0 or .progress == 1")" == true ]]'
say "MEASURED more files until the download goes on: $(seconds $(( $(now_ms) - began )))"
wakes_seeds false
ready 101 2
expect 'Jellyfin has both' "$(listed 'Silver Harbor')" '1x01 1x02 1x03 2x01 2x02 2x03'
for n in 1 2 3; do plays 'Silver Harbor' 2 "$n" "$pack/Silver.Harbor.S02.$tags/Silver.Harbor.S02E0$n.$tags.mkv"; done
expect 'the torrent is complete, and little was downloaded twice' \
  "$(torrent Silver.Harbor | jq -c '[.progress, .amount_left, .size == .total_size, .downloaded < .total_size * 1.05]')" '[1,0,true,true]'
expect 'nothing is left to request' "$(get "$anna" 'Hopparr/Series?q=silver&lang=hu')" '[]'

say '== d. a season that airs: the first episode, watched while it downloads'
speed 500000
expect 'it is requested' "$(request "$anna" 102 '[1]' | jq -c '.[0] | [.status, .episodes, .aired]')" '["Downloading",3,1]'
wait_for 'it can be watched early' 60 eval '[[ "$(get "$bela" Hopparr/Series/Downloads)" != "[]" ]]'
expect 'everyone is told' "$(get "$bela" Hopparr/Series/Downloads | jq -c '[.[] | [.tvdbId, .season, .episode, .isPaused, .progress < 1]]')" '[[102,1,1,false,true]]'
wait_for 'Jellyfin has its running time' 40 eval '[[ "$(episodes "Copper Lane" | jq ".[0][4] | round")" == 60 ]]'
expect 'it is still incomplete' "$(season 102 1 | jq -c '[.request.status, .request.progress < 1, .request.inLibrary]')" '["Downloading",true,0]'
expect 'its beginning plays' \
  "$(curl -sSf -r 0-7999999 -H "Authorization: $anna" "$server/Videos/$(item 'Copper Lane' 1 1)/stream?static=true" | sha256sum)" \
  "$(podman exec hopparr-e2e-seeder head -c 8000000 "/downloads/Copper.Lane.S01E01.$tags.mkv" | sha256sum)"
reach 102 1 '.request.status == "Airing"'
expect 'the running time is still right' "$(episodes 'Copper Lane' | jq '.[0][4] | round')" 60
plays 'Copper Lane' 1 1 "Copper.Lane.S01E01.$tags.mkv"
curl -sSf -X POST -H "Authorization: $anna" "$server/UserPlayedItems/$(item 'Copper Lane' 1 1)" > /dev/null

say '== e. the next episodes'
speed 3000000
move_to "$(season 102 1 | jq -r .request.nextAirsAt)" 60
reach 102 1 '.request.status == "NotFound"'
expect 'one is missing' "$(season 102 1 | jq -c .missing)" '[2]'
for _ in 1 2; do # The site gets it 40 minutes after it aired.
  later 930
  sleep 12
  expect 'it is still not there' "$(season 102 1 | jq -c '[.request.status, .missing]')" '["NotFound",[2]]'
done
later 930
reach 102 1 '.request.status == "Airing" and .request.inLibrary == 2'
plays 'Copper Lane' 1 2 "Copper.Lane.S01E02.$tags.mkv"
move_to "$(season 102 1 | jq -r .request.nextAirsAt)" 60
reach 102 1 '.request.status == "NotFound"'
later 930
ready 102 1
expect 'the whole season is there' "$(listed 'Copper Lane')" '1x01 1x02 1x03'
expect 'nobody was alerted' "$(discord)" ''

say '== f. the pack takes over'
before="$(episodes 'Copper Lane')"
gaps="$(mktemp)"
( while true; do episodes 'Copper Lane' | jq -c 'map([.[2], .[5]])' >> "$gaps" 2> /dev/null || echo unanswered >> "$gaps"; sleep 0.3; done ) &
watcher=$!
trap 'kill "$watcher" 2> /dev/null || true; rm -f "$gaps"' EXIT
copper="$(on_disk 'ls /media/series | grep Copper')"
from_pack() { on_disk "find '/media/series/$copper' -type l -printf '%l\n' | grep -c '^/downloads/Copper.Lane.S01.$tags/' || true"; }
began=$(now_ms)
later 7200
wait_for 'the pack is downloading' 60 eval '[[ "$(torrents "Copper.Lane.S01.$tags" | jq length)" == 1 ]]'
expect 'users see nothing of that' "$(get "$anna" 'Hopparr/Series/Requests?lang=hu' | jq -c '.[] | select(.tvdbId == 102) | [.status, .progress]')" '["Ready",null]'
wait_for 'every link leads to the pack' 90 eval '[[ "$(from_pack)" == 3 ]]'
say "MEASURED the pack is on the site until every link leads to it: $(seconds $(( $(now_ms) - began )))"
wait_for 'Jellyfin noticed the new files' 60 eval '[[ "$(episodes "Copper Lane" | jq -c "map(.[4] | round)")" == "[5,5,5]" ]]'
sleep 5
kill "$watcher"
expect 'no episode was ever missing, and each stayed what it was, seen or not' "$(sort -u "$gaps")" "$(jq -c 'map([.[2], .[5]])' <<< "$before")"
say "asked Jellyfin $(wc -l < "$gaps") times: $(sort -u "$gaps")"
expect 'the paths are the same' "$(episodes 'Copper Lane' | jq -c 'map(.[3])')" "$(jq -c 'map(.[3])' <<< "$before")"
for n in 1 2 3; do plays 'Copper Lane' 1 "$n" "Copper.Lane.S01.$tags/Copper.Lane.S01E0$n.$tags.mkv"; done

say '== g. the old torrents'
old() { torrents Copper.Lane.S01E0 | jq -r 'map(.name[12:18]) | sort | join(" ")'; }
expect 'they are still there' "$(old)" 'S01E01 S01E02 S01E03'
later 3700
sleep 12
expect 'also at the next check, because they have to seed longer' "$(old)" 'S01E01 S01E02 S01E03'
first="$(torrent Copper.Lane.S01E01 | jq -r .hash)"
qbt editTracker -d "hash=$first" --data-urlencode url=http://hopparr-e2e-seeder:9000/announce --data-urlencode newUrl=http://hopparr-e2e-hopparr:8080/unregistered
wait_for 'the tracker has dropped the first one' 60 eval '[[ "$(qbt "trackers?hash=$first" | jq -r ".[-1].msg")" == Unregistered* ]]'
later 3700
wait_for 'the first one is deleted' 30 eval '[[ "$(old)" == "S01E02 S01E03" ]]'
hopparr 'echo 1 > /data/e2e-seed-seconds'
later 3700
wait_for 'the others are deleted after their time' 30 eval '[[ -z "$(old)" ]]'
hopparr 'rm /data/e2e-seed-seconds'
# qBittorrent deletes the files a moment after it no longer lists the torrent.
wait_for 'with their files' 10 eval '[[ "$(on_disk "ls /downloads | grep Copper")" == "Copper.Lane.S01.$tags" ]]'
expect 'and the season stays' "$(season 102 1 | jq -c '[.request.status, .request.inLibrary, .missing]')" '["Ready",3,[]]'
expect 'nobody was alerted' "$(discord)" ''

say '== h. Hopparr restarts and qBittorrent stops during a season'
speed 700000
expect 'it is requested' "$(request "$anna" 103 '[1]' | jq -r '.[0].status')" Downloading
reach 103 1 '.request.progress > 0.2'
podman restart hopparr-e2e-hopparr > /dev/null
say restarted
reach 103 1 '.request.progress > 0.4'
podman stop hopparr-e2e-qbittorrent > /dev/null
say stopped
expect 'the request is still shown, without progress' "$(season 103 1 | jq -c '.request | [.status, .progress]')" '["Downloading",null]'
sleep 30
podman start hopparr-e2e-qbittorrent > /dev/null
say started
ready 103 1
expect 'one torrent' "$(torrents Amber | jq length)" 1
for n in 1 2 3; do plays 'Amber Field' 1 "$n" "Amber.Field.S01.$tags/Amber.Field.S01E0$n.$tags.mkv"; done
expect 'nobody was alerted' "$(discord)" ''

say '== i. a series from before Hopparr, in the folders of Sonarr'
speed 3000000
river='Old River (2021) [tvdbid-104]'
name='Old River (2021) - S01E0'
podman exec -u 1000:1000 hopparr-e2e-jellyfin bash -euc "
  mkdir -p '/media/series/$river/Season 1' && cd '/media/series/$river/Season 1'
  ln -s /downloads/Old.Series/Old.River.S01E01.mkv '${name}1 - Pilot WEBDL-480p.mkv'
  cp /downloads/Old.Series/rip_a.mkv '${name}2 - Flood WEBDL-480p.mkv'
  # Usually Jellyfin loads both IDs. By the one that it has in common with the new folder, it finds what was watched.
  echo '<tvshow><title>Old River</title><uniqueid type=\"imdb\">tt0000104</uniqueid><uniqueid type=\"tvdb\">104</uniqueid></tvshow>' > ../tvshow.nfo"
curl -sSf -X POST -H "Authorization: $administrator" "$server/Library/Refresh"
wait_for 'Jellyfin has two episodes' 60 is_listed 'Old River' '1x01 1x02'
curl -sSf -X POST -H "Authorization: $anna" "$server/UserPlayedItems/$(item 'Old River' 1 1)" > /dev/null
state() { on_disk "cd '/media/series/$river/Season 1' && stat -c '%n %F %i %Y' ./*'E01 - '* ./*'E02 - '* && readlink ./*'E01 - '* && sha256sum ./*'E02 - '*"; }
before="$(state)"
sleep 5 # Hopparr remembers the library for that long.
expect 'the season can be requested' "$(get "$anna" 'Hopparr/Series/104?lang=hu' | jq -c '.seasons[0] | [.episodes, .inLibrary, .state]')" '[4,2,"Requestable"]'
request "$anna" 104 '[1]' > /dev/null
ready 104 1
river='Old River (2021) [imdbid-tt0000104]'
expect 'the folder has the right name' "$(on_disk 'ls -d /media/series/Old*')" "/media/series/$river"
expect 'the other episodes are in the same folder' "$(on_disk "cd '/media/series/$river' && find . -mindepth 1 | sort")" \
  $'./Season 1\n./Season 1/'"${name}1 - Pilot WEBDL-480p.mkv"$'\n./Season 1/'"${name}2 - Flood WEBDL-480p.mkv"$'\n./Season 1/Old River S01E03.mkv\n./Season 1/Old River S01E04.mkv\n./tvshow.nfo'
expect 'and what was there is as it was' "$(state)" "$before"
wait_for 'Jellyfin has all in one series' 60 is_listed 'Old River' '1x01 1x02 1x03 1x04'
expect 'anna has still seen the first' "$(episodes 'Old River' | jq -c '.[0][5]')" true
plays 'Old River' 1 1 Old.Series/Old.River.S01E01.mkv
plays 'Old River' 1 2 Old.Series/rip_a.mkv
for n in 3 4; do plays 'Old River' 1 "$n" "Old.River.S01.$tags/Old.River.S01E0$n.$tags.mkv"; done

say '== j. an admin picks another release, which replaces links but no real file'
other=Old.River.S01.1080p.BluRay.x264.HUN-E2E
release="$(admin GET 'series/104/releases?season=1' | jq -c '.[] | select(.release.torrentId == "river-other")')"
expect 'the admin sees it' "$(jq -c '[.release.name, .firstSeason, .lastSeason, .inLibrary, .release.rejections]' <<< "$release")" "[\"$other\",1,1,0,[]]"
expect 'it is downloading' "$(admin POST 'series/104/download?lang=hu' "$(jq -c '{season: 1, torrentId: .release.torrentId, name: .release.name}' <<< "$release")" | jq -r .request.status)" Downloading
ready 104 1
wait_for 'Jellyfin has them' 60 is_listed 'Old River' '1x01 1x02 1x03 1x04'
plays 'Old River' 1 2 Old.Series/rip_a.mkv
for n in 1 3 4; do plays 'Old River' 1 "$n" "$other/Old.River.S01E0$n.$tags.mkv"; done
expect 'one file for each episode' "$(on_disk "ls '/media/series/$river/Season 1' | wc -l")" 4
expect 'the real file is untouched' "$(on_disk "sha256sum '/media/series/$river/Season 1/'*'E02 - '*" | cut -d' ' -f1)" "$(grep E02 <<< "$before" | tail -1 | cut -d' ' -f1)"
say "anna had seen the first episode; seen now: $(episodes 'Old River' | jq -c '.[0][5]')"

say '== k. files of an old torrent are assigned by hand'
old="$(torrent Old.Series | jq -r .hash)"
expect 'its videos' "$(admin GET "downloads/$old/episodes" | jq -c 'map([.path, .season, .episode]) | sort')" \
  '[["Old.Series/Old.River.S01E01.mkv",1,1],["Old.Series/rip_a.mkv",null,null],["Old.Series/rip_b.mkv",null,null]]'
admin POST 'series/104/import?lang=hu' "{\"hash\":\"$old\",\"season\":2,\"files\":[{\"path\":\"Old.Series/rip_b.mkv\",\"episode\":1},{\"path\":\"Old.Series/rip_a.mkv\",\"episode\":2}]}" > /dev/null
ready 104 2
expect 'Jellyfin has them' "$(listed 'Old River')" '1x01 1x02 1x03 1x04 2x01 2x02'
plays 'Old River' 2 1 Old.Series/rip_b.mkv
plays 'Old River' 2 2 Old.Series/rip_a.mkv

say '== l. stop seasons that share a torrent'
speed 500000
# goes_on_with <files>: the torrent is downloading exactly these
goes_on_with() { torrents Green.Tower | jq -e 'length == 1 and (.[0].state | . == "downloading" or . == "stalledDL")' > /dev/null && [[ "$(wanted Green.Tower)" == "$1" ]]; }
s1="[\"Green.Tower.S01E01.$tags.mkv\",\"Green.Tower.S01E02.$tags.mkv\"]"
s2="[\"Green.Tower.S02E01.$tags.mkv\",\"Green.Tower.S02E02.$tags.mkv\"]"
all="$(jq -cn "$s1 + $s2")"
stop() { admin POST "series/requests/$(season_id 105 "$1")/stop?lang=hu" "{\"deleteFiles\":$2}" | jq -r .request.status; }
approve() { admin POST "series/requests/$(season_id 105 "$1")/approve?lang=hu" | jq -r .request.status; }
expect 'both are requested' "$(request "$anna" 105 '[1,2]' | jq -c 'map([.season, .status])')" '[[1,"Downloading"],[2,"Downloading"]]'
expect 'in one torrent' "$(torrents Green.Tower | jq length) $(wanted Green.Tower)" "1 $all"
expect 'the second is stopped' "$(stop 2 false)" Stopped
wait_for 'the first goes on alone' 10 goes_on_with "$s1"
expect 'the second goes on' "$(approve 2)" Downloading
expect 'in the same torrent' "$(torrents Green.Tower | jq length) $(wanted Green.Tower)" "1 $all"
expect 'the first is stopped, with its files' "$(stop 1 true)" Stopped
wait_for 'the second goes on alone' 10 goes_on_with "$s2"
expect 'the second is stopped, with its files' "$(stop 2 true)" Stopped
wait_for 'the torrent is gone' 10 eval '[[ "$(torrents Green.Tower)" == "[]" ]]'
wait_for 'and its files' 10 eval '[[ "$(on_disk "ls /downloads | grep -c Green || true")" == 0 ]]'
expect 'the library never had them' "$(on_disk 'ls /media/series | grep -c Green || true')" 0
expect 'the first starts again' "$(approve 1)" Downloading
reach 105 1 '.request.inLibrary == 1'
expect 'so does the second' "$(approve 2)" Downloading
expect 'the first is stopped when half of it is there' "$(stop 1 false)" Stopped
expect 'what it has brought stays' "$(on_disk 'ls /media/series/Green*/*')" 'Green Tower S01E01.mkv'
seeder_comes_back Green.Tower
ready 105 2
expect 'the torrent kept that episode' "$(wanted Green.Tower | jq -c 'length')" 3
plays 'Green Tower' 1 1 "Green.Tower.S01-S02.$tags/Green.Tower.S01E01.$tags.mkv"
speed 3000000
approve 1 > /dev/null
seeder_comes_back Green.Tower
ready 105 1
expect 'everything is there in the end' "$(listed 'Green Tower') $(torrent Green.Tower | jq -c '[.progress, .amount_left, .size == .total_size]')" '1x01 1x02 2x01 2x02 [1,0,true]'

say '== m. delete an episode and a season'
library="library/series/$(admin GET 'library/series?q=silver' | jq -r '.series[0].itemId')"
# versions <jq condition on [season, episode]>: the version IDs
versions() { admin GET "$library" | jq -c "[.[] | .number as \$s | .episodes[] | select([\$s, .numbers[0]] | $1).file.versionId]"; }
preview() { admin POST "$library/deletion-preview" "{\"versionIds\":$1}"; }
# delete <version IDs> <preview> <torrents> <other links>
delete() {
  curl -sS -H "Authorization: $administrator" -H 'Content-Type: application/json' "$server/Hopparr/Admin/$library/deletion" \
    -d "$(jq -c --argjson ids "$1" --argjson torrents "$3" --argjson others "$4" '{versionIds: $ids, files, torrents: $torrents, otherLinks: $others}' <<< "$2")"
}
expect 'the page of the series' "$(admin GET "$library" | jq -c '[.[] | [.number, (.episodes | map(.file.kind) | unique[]), (.episodes | length)]]')" '[[1,"Link",3],[2,"Link",3]]'
ids="$(versions '. == [1,2]')"
shown="$(preview "$ids")"
expect 'the preview of one episode' "$(jq -c '[.files, (.torrents | map(.name)), (.otherLinks | length)]' <<< "$shown")" \
  "[[\"/media/series/$silver/Season 01/Silver Harbor S01E02.mkv\"],[\"$pack\"],6]"
expect 'only its link is deleted' "$(delete "$ids" "$shown" '[]' '[]' | jq -c '.deleted | length')" 1
wait_for 'Jellyfin no longer has it' 40 is_listed 'Silver Harbor' '1x01 1x03 2x01 2x02 2x03'
later 30000
sleep 12
expect 'it does not come back by itself' "$(listed 'Silver Harbor')" '1x01 1x03 2x01 2x02 2x03'
expect 'but can be requested again' "$(request "$anna" 101 '[1]' | jq -c 'map(.season)')" '[1]'
ready 101 1
expect 'out of the same torrent' "$(listed 'Silver Harbor') $(torrents Silver | jq length)" '1x01 1x02 1x03 2x01 2x02 2x03 1'
ids="$(versions '.[0] == 2')"
shown="$(preview "$ids")"
torrent="$(jq -c '.torrents | map(.hash)' <<< "$shown")"
expect 'the preview of a season' "$(jq -c '[(.files | length), (.torrents | length), (.otherLinks | map(split("/")[-1]) | sort)]' <<< "$shown")" \
  '[3,1,["Silver Harbor S01E01.hu.srt","Silver Harbor S01E01.mkv","Silver Harbor S01E02.mkv","Silver Harbor S01E03.mkv"]]'
expect 'not with the torrent unless the other season is accepted' "$(delete "$ids" "$shown" "$torrent" '[]')" '{"code":"LibraryChanged"}'
expect 'nothing was deleted by that' "$(listed 'Silver Harbor')" '1x01 1x02 1x03 2x01 2x02 2x03'
delete "$ids" "$shown" '[]' '[]' > /dev/null
wait_for 'the season is gone from Jellyfin' 40 is_listed 'Silver Harbor' '1x01 1x02 1x03'
expect 'with its folder' "$(on_disk "ls '/media/series/$silver'")" 'Season 01'
sleep 5 # Hopparr remembers the library for that long.
ids="$(versions 'true')"
shown="$(preview "$ids")"
expect 'the rest goes with the torrent' "$(delete "$ids" "$shown" "$torrent" '[]' | jq -c '[(.deleted | length), .leftBehind]')" '[4,[]]'
wait_for 'the series is gone from Jellyfin' 40 is_listed 'Silver Harbor' ''
wait_for 'and from the disk' 10 eval '[[ "$(on_disk "ls /downloads /media/series | grep -c Silver || true") $(torrents Silver)" == "0 []" ]]'

say '== n. limits, approval, joining and denial'
bela_id="$(get "$bela" Users/Me | jq -r .Id)"
# One request of this user counts already: the second season of Silver Harbor.
limit series "$bela_id" '"mode":"Custom","limit":{"count":2,"days":60}'
expect 'the first goes on, the others wait' "$(request "$bela" 106 '[1,2,3]' | jq -c 'map([.season, .status])')" \
  '[[1,"Downloading"],[2,"WaitingForApproval"],[3,"WaitingForApproval"]]'
told 'Discord asks for approval of both' 2 'Csendes láp.*S0[23].*béla.*jóváhagyás'
expect 'approval starts one' "$(admin POST "series/requests/$(season_id 106 2)/approve?lang=hu" | jq -r .request.status)" Downloading
expect 'someone else within the limit starts the other by joining' "$(request "$anna" 106 '[3]' | jq -c 'map([.status, .isMine])')" '[["Downloading",true]]'
expect 'both have requested it' "$(season 106 3 | jq -c '.requesters | map(.userName)')" '["béla","anna"]'
for n in 1 2 3; do ready 106 "$n"; done
expect 'a file with two episodes counts as both' "$(season 106 1 | jq -c '.request | [.episodes, .inLibrary]') $(listed 'Quiet Marsh')" '[3,3] 1x01 1x03 2x01 3x01'
limit series "$bela_id" '"mode":"Blocked","limit":null'
expect 'a blocked user is refused' "$(request "$bela" 107 '[1]')" '{"reason":"UserBlocked"}'
limit series "$bela_id" '"mode":"Global","limit":null'
expect 'nothing suitable' "$(request "$anna" 107 '[1]' | jq -r '.[0].status')" NotFound
told 'Discord tells it' 1 'Üres öböl.*S01.*anna: nem találtam'
expect 'someone else joins' "$(request "$bela" 107 '[1]' | jq -c 'map([.status, .isMine])')" '[["NotFound",true]]'
admin POST "series/requests/$(season_id 107 1)/deny?lang=hu" '{"reason":"Majd ha lesz."}' > /dev/null
expect 'both see why it is denied' "$(get "$bela" 'Hopparr/Series/Requests?lang=hu' | jq -c '.[] | select(.tvdbId == 107) | [.status, .denialReason, .block != null]')" '["Denied","Majd ha lesz.",true]'
expect 'nobody can request it now' "$(request "$anna" 107 '[1]')" '{"reason":"Denied"}'
admin POST "series/requests/$(season_id 107 1)/allow?lang=hu" > /dev/null
expect 'until an admin allows it' "$(get "$anna" 'Hopparr/Series/107?lang=hu' | jq -r '.seasons[0].state')" Requestable

say '== o. report a problem with an episode'
item="$(item 'First Light' 1 2)"
expect 'it is sent' "$(curl -sS -o /dev/null -w '%{http_code}' -H "Authorization: $bela" -H 'Content-Type: application/json' \
  -d "{\"itemId\":\"$item\",\"problem\":\"Video\",\"message\":\"Kockás\"}" "$server/Hopparr/Reports")" 200
report="$(admin GET 'reports?closed=50' | jq -c 'first(.reports[] | select(.report.item.kind == "Episode"))')"
expect 'the admin sees which episode' "$(jq -c '[.report.item.title, .report.item.season, .report.item.episode, .report.problem, .report.message, .reporter.userName]' <<< "$report")" \
  '["First Light",1,2,"Video","Kockás","béla"]'
told 'Discord says so' 1 'First Light S01E02.*béla hibát jelentett (kép).*Kockás'
expect 'resolved' "$(admin POST "reports/$(jq -r .report.id <<< "$report")/resolve" | jq -r .report.status)" Resolved

say '== p. scan the library'
# Episode 3 of the first season and the whole second one disappear, and an episode of Amber Field is really one of Quiet Marsh.
on_disk 'cd /media/series; other="$(readlink "$(ls Quiet\ Marsh*/*/*S03E01.mkv)")"; ln -sf "$other" "$(ls Amber\ Field*/*/*S01E02.mkv)"; rm Quiet\ Marsh*/*/*S01E03.mkv Quiet\ Marsh*/*/*S02E01.mkv'
curl -sSf -X POST -H "Authorization: $administrator" "$server/Library/Refresh"
wait_for 'Jellyfin noticed' 60 is_listed 'Quiet Marsh' '1x01 3x01'
scan() {
  admin POST scan > /dev/null
  until admin GET scan | jq -e '.isRunning | not' > /dev/null; do sleep 0.5; done
  admin GET scan | jq -c '.last | [.outcome, .unchecked]'
}
found() { admin GET 'reports?closed=0' | jq -c --arg title "$1" '[.reports[] | select(.finding and .report.item.title == $title) | [.report.problem, .report.item.season, .finding.numbers]] | sort'; }
expect 'it finishes' "$(scan)" '["Finished",0]'
expect 'what is missing' "$(found 'Quiet Marsh')" '[["MissingEpisodes",1,[3]],["MissingSeasons",null,[2]]]'
expect 'the wrong download' "$(admin GET 'reports?closed=0' | jq -c '[.reports[] | select(.report.problem == "WrongTitle" and .report.item.title == "Amber Field") | [.report.item.season, .finding.files]]')" \
  '[[1,["Quiet.Marsh.S03.720p.WEB-DL.x264.HUN.ENG-E2E"]]]'
expect 'nothing about a complete one' "$(found 'First Light')" '[]'
id="$(admin GET 'reports?closed=0' | jq -r '.reports[] | select(.report.problem == "MissingSeasons" and .report.item.title == "Quiet Marsh").report.id')"
expect 'ignored' "$(admin POST "reports/$id/ignore" | jq -r .report.status)" Ignored
expect 'another scan' "$(scan)" '["Finished",0]'
expect 'does not bring it back' "$(found 'Quiet Marsh')" '[["MissingEpisodes",1,[3]]]'
expect 'and finds nothing new' "$(admin GET scan | jq -c '[.last.found, .last.resolved]')" '[0,0]'

say '== q. fix the missing episode'
speed 8000000
id="$(admin GET 'reports?closed=0' | jq -r '.reports[] | select(.report.problem == "MissingEpisodes" and .report.item.title == "Quiet Marsh").report.id')"
expect 'it is being fixed' "$(admin POST reports/fix "{\"reports\":[\"$id\"]}" | jq -r '.[0].fix')" Running
is_solved() { admin GET 'reports?closed=50' | jq -e --arg id "$id" '.reports[] | select(.report.id == $id).report.status == "Resolved"' > /dev/null; }
wait_for 'it is solved' 120 is_solved
expect 'Jellyfin has the episode' "$(listed 'Quiet Marsh')" '1x01 1x03 3x01'
expect 'no request is left open' "$(admin GET 'series/requests?finished=50' | jq -c '[.requests[] | select(.request.tvdbId == 106 and .request.season == 1).request.status] | unique')" '["Ready"]'

say '== r. the page of a series, which is removed with its folder'
page="$(admin GET 'media/series?id=106&lang=en')"
expect 'what it is' "$(jq -c '[.info.title, (.items | length), (.folders | length)]' <<< "$page")" '["Quiet Marsh",1,1]'
expect 'its episodes' "$(jq -c '[.files[] | select(.video) | [.season, .episodes[0]]] | sort' <<< "$page")" '[[1,1],[1,3],[3,1]]'
media='{"id":106,"itemId":null}'
files="$(admin POST media/series/deletion-preview "{\"media\":$media,\"paths\":null}" | jq -c '{files, realVideos}')"
expect 'nothing is left behind' "$(admin POST media/series/deletion "$(jq -c --argjson media "$media" '. + {media: $media, paths: null, torrents: [], otherLinks: []}' <<< "$files")" | jq -c .leftBehind)" '[]'
expect 'the folder is gone' "$(on_disk 'ls /media/series | grep -c "Quiet Marsh" || true')" 0
wait_for 'Jellyfin noticed' 60 is_listed 'Quiet Marsh' ''

say '== s. a season that the site has as two'
expect 'TVDB has one season' "$(admin GET 'series/109/episode-order' | jq -c '[.choice, .automatic, (.orders | map([.type, [.seasons[].episodes]]))]')" \
  '[null,"alternate",[["default",[4]],["alternate",[2,2]]]]'
request "$anna" 109 '[1]' > /dev/null
ready 109 1
wait_for 'Jellyfin has all of it as one season' 60 is_listed 'Split Creek' '1x01 1x02 1x03 1x04'
plays 'Split Creek' 1 2 "Split.Creek.S01.$tags/Split.Creek.S01E02.$tags.mkv"
plays 'Split Creek' 1 3 "Split.Creek.S02.$tags/Split.Creek.S02E01.$tags.mkv"
plays 'Split Creek' 1 4 "Split.Creek.S02.$tags/Split.Creek.S02E02.$tags.mkv"
expect 'a scan runs' "$(scan)" '["Finished",0]'
expect 'and finds nothing wrong with it' "$(found 'Split Creek')" '[]'

say '== Discord got'
sleep 7
discord
expect 'only these four messages' "$(discord | wc -l)" 4
say '== Jellyfin has'
for title in 'First Light' 'Copper Lane' 'Amber Field' 'Old River' 'Green Tower' 'Quiet Marsh' 'Split Creek'; do echo "$title: $(listed "$title")"; done
say 'All passed'
