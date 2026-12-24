#!/usr/bin/env bash
# Starts a throwaway Jellyfin 12.4 at http://127.0.0.1:18096 with File Transformation, the built plugin, the stub container,
# four library movies, three series and the users admin/admin-test and anna/anna-test. Everything it writes is in dev/.run.
# Stop with: podman pod rm -f hopparr-plugin-test. Delete dev/.run/jellyfin before starting again.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
data="$PWD/dev/.run/jellyfin"
plugins="$data/config/plugins"
# These IDs are the stand-in's: "The Lost Winter", whose finished request leads to the first movie, and those that can be watched
# while they download.
movies=("Winter Sun (2017) [tmdbid-1]" "Early Show (2021) [tmdbid-15]" "Slow River (2017) [imdbid-tt0000016]" "Unfinished Song (2014) [tmdbid-17]")
# The stand-in knows the last two: "Strange Skies", whose second season is airing, and "The Night Ferry", whose S02E02 still downloads.
episodes=("Long Night (2015)/Season 01/Long Night S01E02"
  "Strange Skies (2022) [tvdbid-102]/Season 02/Strange Skies S02E01"
  "The Night Ferry (2019) [imdbid-tt0000103]/Season 01/The Night Ferry S01E01"
  "The Night Ferry (2019) [imdbid-tt0000103]/Season 01/The Night Ferry S01E02"
  "The Night Ferry (2019) [imdbid-tt0000103]/Season 02/The Night Ferry S02E01"
  "The Night Ferry (2019) [imdbid-tt0000103]/Season 02/The Night Ferry S02E02")
mkdir -p "$data/cache" "$data/media" "$data/shows" "$plugins/FileTransformation_3.0.3.0" dev/.run/node dev/screenshots

curl -sfL -o dev/.run/file-transformation.zip \
  https://github.com/IAmParadox27/jellyfin-plugin-file-transformation/releases/download/3.0.3.0/Release-12.4.0.zip
unzip -oq dev/.run/file-transformation.zip -d "$plugins/FileTransformation_3.0.3.0"
cp -r artifacts/Hopparr_1.2.0.0 "$plugins/"
./dev.sh build dev/stub.cs -o dev/.run/stub
podman run --rm --security-opt label=disable -v "$PWD/dev/.run/node:/n" -w /n \
  mcr.microsoft.com/playwright:v1.66.1-noble npm install --no-audit --no-fund playwright@1.66.1

podman pod create --name hopparr-plugin-test -p 127.0.0.1:18096:8096
podman run -d --pod hopparr-plugin-test --name hopparr-plugin-test-stub --security-opt label=disable \
  -v "$PWD/dev/.run/stub:/stub" mcr.microsoft.com/dotnet/sdk:10.0 dotnet /stub/stub.dll
podman run -d --pod hopparr-plugin-test --name hopparr-plugin-test-jellyfin --security-opt label=disable \
  -v "$data/config:/config" -v "$data/cache:/cache" -v "$data/media:/media" -v "$data/shows:/shows" docker.io/jellyfin/jellyfin:12.4
video() { podman exec hopparr-plugin-test-jellyfin /usr/lib/jellyfin-ffmpeg/ffmpeg -loglevel error -f lavfi -i testsrc=d=5:s=640x360 "$1"; }
for movie in "${movies[@]}"; do
  mkdir "$data/media/$movie"
  video "/media/$movie/$movie.mkv"
done
for episode in "${episodes[@]}"; do
  mkdir -p "$(dirname "$data/shows/$episode")"
  video "/shows/$episode.mkv"
done

server=http://127.0.0.1:18096
until curl -sf "$server/health" | grep -q Healthy; do sleep 1; done
client='MediaBrowser Client="setup", Device="setup", DeviceId="setup", Version="1"'
post() { curl -sf -H 'Content-Type: application/json' -H "Authorization: $client" -d "$2" "$server/$1"; }
post Startup/Configuration '{"ServerName":"test","UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}'
curl -sf "$server/Startup/User" > /dev/null
post Startup/User '{"Name":"admin","Password":"admin-test"}'
post Startup/Complete ''
client+=", Token=\"$(post Users/AuthenticateByName '{"Username":"admin","Pw":"admin-test"}' | jq -r .AccessToken)\""
post Users/New '{"Name":"anna","Password":"anna-test"}' > /dev/null
post 'Library/VirtualFolders?name=Movies&collectionType=movies&refreshLibrary=false' \
  '{"LibraryOptions":{"PathInfos":[{"Path":"/media"}],"EnableInternetProviders":false,"TypeOptions":[{"Type":"Movie","MetadataFetchers":[],"ImageFetchers":[]}]}}'
post 'Library/VirtualFolders?name=Shows&collectionType=tvshows&refreshLibrary=false' \
  '{"LibraryOptions":{"PathInfos":[{"Path":"/shows"}],"EnableInternetProviders":false,"TypeOptions":[{"Type":"Series","MetadataFetchers":[],"ImageFetchers":[]},{"Type":"Season","MetadataFetchers":[],"ImageFetchers":[]},{"Type":"Episode","MetadataFetchers":[],"ImageFetchers":[]}]}}'
post Plugins/6b1f0c3e52c44a0e9d0b7f5f3c1a8e42/Configuration '{"ContainerUrl":"http://127.0.0.1:8080","Secret":"stub-secret"}'
# Only now: a scan that starts before both libraries have their options finds nothing, or looks up the invented IDs online.
until curl -sf -H "Authorization: $client" "$server/Items?recursive=true&includeItemTypes=Movie,Episode&limit=0" | jq -e '.TotalRecordCount >= 10' > /dev/null; do
  curl -sf -X POST -H "Authorization: $client" "$server/Library/Refresh"
  sleep 3
done
echo "Ready at $server"
