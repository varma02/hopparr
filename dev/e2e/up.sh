#!/usr/bin/env bash
# Starts Jellyfin, qBittorrent and Hopparr in throwaway containers, wired like compose.example.yaml, for test.sh.
# Real: Jellyfin 12.4 with the built plugin, two qBittorrents (one is the seeder and tracker), the Hopparr image.
# Fake (host.cs): the torrent site, TMDB and Discord.
# Needs ./build-plugin.sh first. Remove everything afterwards with dev/e2e/down.sh.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
run=dev/.run/e2e
mkdir -p "$run/FileTransformation_3.0.3.0"
export PODMAN_IGNORE_CGROUPSV1_WARNING=1

podman build -q --format docker -t localhost/hopparr-e2e .
./dev.sh publish dev/e2e/host.cs -o "$run/host" | tail -1
curl -sfL -o "$run/file-transformation.zip" \
  https://github.com/IAmParadox27/jellyfin-plugin-file-transformation/releases/download/3.0.3.0/Release-12.4.0.zip
unzip -oq "$run/file-transformation.zip" -d "$run/FileTransformation_3.0.3.0"

# Neither has a way to the internet, so nothing can reach the real services. An internal network cannot publish a port.
podman network create --internal hopparr-e2e
podman network create --opt no_default_route=1 hopparr-e2e-local
for volume in seed downloads media data; do podman volume create "hopparr-e2e-$volume"; done

echo "== Videos (over 50 MB, because smaller ones count as samples)"
podman run --rm --name hopparr-e2e-prepare --network none --entrypoint bash \
  -v hopparr-e2e-seed:/seed -v hopparr-e2e-media:/media docker.io/jellyfin/jellyfin:12.4 -euc '
  mkdir -p /seed/torrents /media/movies /media/series
  video() { # <name> <size> <seconds>
    /usr/lib/jellyfin-ffmpeg/ffmpeg -loglevel error -f lavfi -i "testsrc2=size=$2:rate=25:duration=$3" \
      -vf "noise=alls=60:allf=t+u,format=yuv420p" -c:v libx264 -preset ultrafast -b:v 28M -metadata title="$1" "/seed/$1.mkv"
  }
  for name in Iron.Meadow Lost.Voice Third.Shore Fourth.Gate Fifth.Road; do video "$name.2020" 1280x720 20; done
  video Iron.Meadow.2020.1080p 1920x1080 20
  video Eighth.Hill.2020 1280x720 40
  video Eighth.Hill.2020.1080p 1920x1080 40
  mkdir /seed/Old.Pack
  for name in Fifth.Road Sixth.Moon Seventh.Lake; do video "Old.Pack/$name" 640x360 3; done
  chown -R 1000:1000 /seed /media
  ls -l /seed'

# Starts a qBittorrent and prints its API key.
qbittorrent() {
  local name=$1 volume=$2 log password
  podman run -d --name "$name" --network hopparr-e2e -e QBT_LEGAL_NOTICE=confirm -e PUID=1000 -e PGID=1000 \
    -v "$volume:/downloads" docker.io/qbittorrentofficial/qbittorrent-nox:5.2.4-1 > /dev/null
  until log="$(podman logs "$name" 2>&1)" && grep -q "temporary password" <<< "$log"; do sleep 1; done
  password="$(sed -n 's/.*temporary password.*: //p' <<< "$log")"
  podman exec -i "$name" sh -euc '
    api=http://127.0.0.1:8080/api/v2
    read -r password
    cookie="$(wget -qSO /dev/null --post-data "username=admin&password=$password" "$api/auth/login" 2>&1 | sed -n "s/.*[Ss]et-[Cc]ookie: \([^;]*\).*/\1/p")"
    wget -qO- --header "Cookie: $cookie" --post-data "" "$api/app/rotateAPIKey"' <<< "$password" | jq -r .apiKey
}
# Calls the API of a qBittorrent: qbt <container> <key> <endpoint> <form data>
qbt() { podman exec "$1" wget -qO- --header "Authorization: Bearer $2" --post-data "$4" "http://127.0.0.1:8080/api/v2/$3"; }

echo "== Seeder"
seeder_key="$(qbittorrent hopparr-e2e-seeder hopparr-e2e-seed)"
qbt hopparr-e2e-seeder "$seeder_key" app/setPreferences 'json={"enable_embedded_tracker":true,"embedded_tracker_port":9000,"queueing_enabled":false,"dht":false,"pex":false,"lsd":false}'
for torrent in 1-0:Iron.Meadow.2020.mkv 1-1:Iron.Meadow.2020.1080p.mkv 2-0:Lost.Voice.2020.mkv 3-0:Third.Shore.2020.mkv \
  4-0:Fourth.Gate.2020.mkv 5-0:Fifth.Road.2020.mkv 8-0:Eighth.Hill.2020.mkv 8-1:Eighth.Hill.2020.1080p.mkv old-pack:Old.Pack; do
  qbt hopparr-e2e-seeder "$seeder_key" torrentcreator/addTask \
    "sourcePath=/downloads/${torrent#*:}&torrentFilePath=/downloads/torrents/${torrent%%:*}.torrent&trackers=http://hopparr-e2e-seeder:9000/announce&format=v1&startSeeding=true"
done
echo

echo "== qBittorrent, slowed down so that a download can be watched, with a folder for unfinished torrents"
qbt_key="$(qbittorrent hopparr-e2e-qbittorrent hopparr-e2e-downloads)"
qbt hopparr-e2e-qbittorrent "$qbt_key" app/setPreferences 'json={"dl_limit":3000000,"temp_path_enabled":true,"temp_path":"/downloads/unfinished","dht":false,"pex":false,"lsd":false}'

echo "== A torrent from before Hopparr, with three movies"
podman exec hopparr-e2e-seeder sh -c 'until [ -s /downloads/torrents/old-pack.torrent ]; do sleep 1; done'
podman cp hopparr-e2e-seeder:/downloads/torrents/old-pack.torrent "$run/old-pack.torrent"
podman cp "$run/old-pack.torrent" hopparr-e2e-qbittorrent:/tmp/old-pack.torrent
podman exec hopparr-e2e-qbittorrent curl -sSf -H "Authorization: Bearer $qbt_key" \
  -F torrents=@/tmp/old-pack.torrent -F category=radarr -F savepath=/downloads http://127.0.0.1:8080/api/v2/torrents/add
until qbt hopparr-e2e-qbittorrent "$qbt_key" torrents/info category=radarr | jq -e '.[0].progress == 1' > /dev/null; do sleep 1; done

echo "== Jellyfin"
podman create --name hopparr-e2e-jellyfin --network hopparr-e2e --network hopparr-e2e-local -p 127.0.0.1:18099:8096 \
  -v hopparr-e2e-downloads:/downloads -v hopparr-e2e-media:/media docker.io/jellyfin/jellyfin:12.4
mkdir -p "$run/plugins"
cp -r "$run/FileTransformation_3.0.3.0" artifacts/Hopparr_0.1.0.0 "$run/plugins/"
podman cp "$run/plugins" hopparr-e2e-jellyfin:/config/plugins
podman start hopparr-e2e-jellyfin
server=http://127.0.0.1:18099
until curl -sf "$server/health" | grep -q Healthy; do sleep 1; done
client='MediaBrowser Client="setup", Device="setup", DeviceId="setup", Version="1"'
post() { curl -sSf -H 'Content-Type: application/json' -H "Authorization: $client" -d "$2" "$server/$1"; }
post Startup/Configuration '{"ServerName":"test","UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}'
curl -sf "$server/Startup/User" > /dev/null
post Startup/User '{"Name":"admin","Password":"admin-test"}'
post Startup/Complete ''
client+=", Token=\"$(post Users/AuthenticateByName '{"Username":"admin","Pw":"admin-test"}' | jq -r .AccessToken)\""
post Users/New '{"Name":"anna","Password":"anna-test"}' > /dev/null
post Users/New '{"Name":"béla","Password":"bela-test"}' > /dev/null
podman exec -u 1000:1000 hopparr-e2e-jellyfin bash -euc '
  link() { mkdir "/media/movies/$2"; ln -s "/downloads/Old.Pack/$1.mkv" "/media/movies/$2/$3.mkv"; }
  link Fifth.Road "Fifth Road (2020) [old] [imdbid-tt0000005]" "Fifth Road (2020) [old] [imdbid-tt0000005] - 360p"
  link Sixth.Moon "Sixth Moon (2020) [imdbid-tt0000006]" "Sixth Moon (2020) [imdbid-tt0000006]"
  link Seventh.Lake "Seventh Lake (2020) [imdbid-tt0000007]" "Seventh Lake (2020) [imdbid-tt0000007]"
  echo picture > "/media/movies/Sixth Moon (2020) [imdbid-tt0000006]/notes.txt"'
post 'Library/VirtualFolders?name=Movies&collectionType=movies&refreshLibrary=true' \
  '{"LibraryOptions":{"PathInfos":[{"Path":"/media/movies"}],"EnableInternetProviders":false,"TypeOptions":[{"Type":"Movie","MetadataFetchers":[],"ImageFetchers":[]}]}}'
post Plugins/6b1f0c3e52c44a0e9d0b7f5f3c1a8e42/Configuration '{"ContainerUrl":"http://hopparr-e2e-hopparr:8080","Secret":"e2e-secret"}'
post 'Auth/Keys?app=hopparr' ''
jellyfin_key="$(curl -sf -H "Authorization: $client" "$server/Auth/Keys" | jq -r '.Items[0].AccessToken')"

echo "== Hopparr"
podman run -d --name hopparr-e2e-hopparr --network hopparr-e2e --user 1000:1000 \
  -e HOPPARR_SECRET=e2e-secret -e HOPPARR_TMDB_KEY=fake \
  -e HOPPARR_JELLYFIN_URL=http://hopparr-e2e-jellyfin:8096 -e "HOPPARR_JELLYFIN_API_KEY=$jellyfin_key" \
  -e HOPPARR_QBITTORRENT_URL=http://hopparr-e2e-qbittorrent:8080 -e "HOPPARR_QBITTORRENT_API_KEY=$qbt_key" \
  -e HOPPARR_DOWNLOADS_PATH=/downloads -e HOPPARR_LIBRARY_PATH=/media/movies -e HOPPARR_SERIES_PATH=/media/series \
  -v hopparr-e2e-data:/data -v hopparr-e2e-downloads:/downloads:ro -v hopparr-e2e-media:/media \
  --security-opt label=disable -v "$PWD/$run/host:/e2e:ro" --mount type=volume,src=hopparr-e2e-seed,dst=/torrents,subpath=torrents,ro \
  -w /e2e --entrypoint dotnet localhost/hopparr-e2e host.dll
echo "Ready at $server"
