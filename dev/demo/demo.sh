#!/usr/bin/env bash
# A local copy of a real setup: Jellyfin 12.4 with other web plugins, qBittorrent 5.2.4 and Hopparr, for this machine's
# browser only. nCore, TMDB, TVDB and Discord are the real ones, so an accepted request starts a real download.
#   dev/demo/demo.sh start    sets everything up the first time; after that it continues where it was stopped
#   dev/demo/demo.sh stop     keeps everything
#   dev/demo/demo.sh update   builds Hopparr and its plugin from the current source and starts them
# Everything is kept in demo/, which git ignores. The containers hold nothing.
# Needs podman, bun, curl, jq and unzip, keys in .private/tmdb.key and .private/tvdb.key and, optionally, an nCore session in .private/session.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
demo="$PWD/demo"
plugin=Hopparr_1.0.0.0
jellyfin=http://127.0.0.1:8096
# The containers run as this user, so that the files in demo/ belong to them.
common=(--network hopparr-demo --userns "keep-id:uid=1000,gid=1000" --user 1000:1000 --security-opt label=disable)
folders=(-v "$demo/downloads:/downloads" -v "$demo/media:/media")

run_qbittorrent() {
  podman run -d --replace --name hopparr-demo-qbittorrent "${common[@]}" -p 127.0.0.1:8080:8080 -e QBT_LEGAL_NOTICE=confirm \
    -v "$demo/qbittorrent:/config" -v "$demo/downloads:/downloads" docker.io/qbittorrentofficial/qbittorrent-nox:5.2.4-1 > /dev/null
}

run_jellyfin() {
  podman run -d --replace --name hopparr-demo-jellyfin "${common[@]}" -p 127.0.0.1:8096:8096 \
    -v "$demo/jellyfin/config:/config" -v "$demo/jellyfin/cache:/cache" "${folders[@]}" docker.io/jellyfin/jellyfin:12.4 > /dev/null
  until curl -sf "$jellyfin/health" | grep -q Healthy; do sleep 1; done
}

run_hopparr() {
  podman run -d --replace --name hopparr-demo-hopparr "${common[@]}" --env-file "$demo/hopparr.env" \
    -v "$demo/hopparr:/data" -v "$demo/downloads:/downloads:ro" -v "$demo/media:/media" localhost/hopparr-demo > /dev/null
}

build() {
  podman build -q --format docker -t localhost/hopparr-demo . > /dev/null &
  ./build-plugin.sh > /dev/null
  wait $!
}

install_plugin() {
  mkdir -p "$demo/jellyfin/config/plugins/$plugin"
  cp "artifacts/$plugin"/* "$demo/jellyfin/config/plugins/$plugin/"
}

# download_plugin <folder> <address>
download_plugin() {
  curl -sfL -o "$demo/plugin.zip" "$2"
  unzip -oq "$demo/plugin.zip" -d "$demo/jellyfin/config/plugins/$1"
  rm "$demo/plugin.zip"
}

# Runs in Jellyfin's image, because that has ffmpeg. Defines video <file>: one minute of a test picture in two languages.
make_samples() {
  podman run --rm --network none --userns "keep-id:uid=1000,gid=1000" --user 1000:1000 --security-opt label=disable "${folders[@]}" \
    --entrypoint bash docker.io/jellyfin/jellyfin:12.4 -euc '
    video() {
      /usr/lib/jellyfin-ffmpeg/ffmpeg -y -loglevel error -f lavfi -i "testsrc2=size=1280x720:rate=24:duration=60" \
        -f lavfi -i "sine=frequency=330:duration=60" -f lavfi -i "sine=frequency=440:duration=60" -map 0 -map 1 -map 2 \
        -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac -metadata:s:a:0 language=hun -metadata:s:a:1 language=eng "$1"
    }
    '"$1"
}

# For a demo from before Hopparr knew series, too. Jellyfin has to run, and Hopparr has to be started again afterwards.
add_series() {
  grep -q '^HOPPARR_TVDB_KEY=' "$demo/hopparr.env" || echo "HOPPARR_TVDB_KEY=$(tr -d '[:space:]' < .private/tvdb.key)" >> "$demo/hopparr.env"
  grep -q '^HOPPARR_SERIES_PATH=' "$demo/hopparr.env" || echo "HOPPARR_SERIES_PATH=/media/series" >> "$demo/hopparr.env"
  [ ! -d "$demo/media/series" ] || return 0
  mkdir "$demo/media/series"
  make_samples '
    season="/media/series/Pioneer One (2010) [imdbid-tt1748166]/Season 01"
    mkdir -p "$season"
    video "/downloads/samples/Pioneer.One.S01E01.720p.mkv"
    ln -s "/downloads/samples/Pioneer.One.S01E01.720p.mkv" "$season/Pioneer One S01E01.mkv"
    video "$season/Pioneer One S01E02.mkv" # A real file instead of a link.'
  curl -sSf -H 'Content-Type: application/json' \
    -H "Authorization: MediaBrowser Token=\"$(sed -n 's/^HOPPARR_JELLYFIN_API_KEY=//p' "$demo/hopparr.env")\"" \
    -d '{"LibraryOptions":{"PathInfos":[{"Path":"/media/series"}]}}' \
    "$jellyfin/Library/VirtualFolders?name=Shows&collectionType=tvshows&refreshLibrary=true"
}

setup() {
  mkdir -p "$demo"/{jellyfin/config/plugins,jellyfin/cache,qbittorrent,downloads/samples,media/movies,hopparr}
  chmod 700 "$demo"
  build
  install_plugin
  local github=https://github.com
  download_plugin FileTransformation_3.0.3.0 $github/IAmParadox27/jellyfin-plugin-file-transformation/releases/download/3.0.3.0/Release-12.4.0.zip
  download_plugin MediaBar_3.0.2.0 $github/IAmParadox27/jellyfin-plugin-media-bar/releases/download/3.0.2.0/Release-12.4.0.zip
  download_plugin JavaScriptInjector_4.2.0.0 $github/n00bcodr/Jellyfin-JavaScript-Injector/releases/download/4.2.0.0/Jellyfin.Plugin.JavaScriptInjector_12.0.0.zip
  download_plugin JellyfinEnhanced_12.19.0.0 $github/n00bcodr/Jellyfin-Enhanced/releases/download/12.19.0.0/Jellyfin.Plugin.JellyfinEnhanced_12.0.0.zip

  echo "Sample movies: open films by name, a test picture inside"
  make_samples '
    sample() { # <file in downloads> <name in the library>
      video "/downloads/samples/$1.mkv"
      mkdir -p "/media/movies/$2"
      ln -sf "/downloads/samples/$1.mkv" "/media/movies/$2/$2.mkv"
    }
    sample Big.Buck.Bunny.2008.720p "Big Buck Bunny (2008) [imdbid-tt1254207]"
    sample Sintel.2010.720p "Sintel (2010) [imdbid-tt1727587]"
    sample Tears.of.Steel.2012.720p "Tears of Steel (2012) [imdbid-tt2285752]"
    real="Elephants Dream (2006) [imdbid-tt0807840]" # A real file instead of a link.
    mkdir -p "/media/movies/$real"
    video "/media/movies/$real/$real.mkv"'

  echo "qBittorrent"
  local log password cookie qbt=http://127.0.0.1:8080/api/v2 qbt_key
  run_qbittorrent
  until log="$(podman logs hopparr-demo-qbittorrent 2>&1)" && grep -q "temporary password" <<< "$log"; do sleep 1; done
  password="$(sed -n 's/.*temporary password.*: //p' <<< "$log")"
  cookie="$(curl -sf -o /dev/null -D - --data-urlencode username=admin --data-urlencode "password=$password" "$qbt/auth/login" \
    | sed -n 's/^[Ss]et-[Cc]ookie: \([^;]*\).*/\1/p')"
  qbt_key="$(curl -sf -X POST -H "Cookie: $cookie" "$qbt/app/rotateAPIKey" | jq -r .apiKey)"
  curl -sf -H "Authorization: Bearer $qbt_key" "$qbt/app/setPreferences" --data-urlencode 'json={"web_ui_password":"hopparr-demo"}'

  echo "Jellyfin"
  run_jellyfin
  local client='MediaBrowser Client="demo", Device="demo", DeviceId="demo", Version="1"' secret jellyfin_key kefin
  post() { curl -sSf -H 'Content-Type: application/json' -H "Authorization: $client" -d "$2" "$jellyfin/$1"; }
  post Startup/Configuration '{"ServerName":"Hopparr demo","UICulture":"en-US","MetadataCountryCode":"HU","PreferredMetadataLanguage":"en"}'
  curl -sf "$jellyfin/Startup/User" > /dev/null
  post Startup/User '{"Name":"admin","Password":"hopparr-demo"}'
  post Startup/Complete ''
  client+=", Token=\"$(post Users/AuthenticateByName '{"Username":"admin","Pw":"hopparr-demo"}' | jq -r .AccessToken)\""
  post Users/New '{"Name":"anna","Password":"hopparr-demo"}' > /dev/null
  post Users/New '{"Name":"bence","Password":"hopparr-demo"}' > /dev/null
  secret="$(openssl rand -hex 32)"
  post Plugins/6b1f0c3e52c44a0e9d0b7f5f3c1a8e42/Configuration \
    "{\"ContainerUrl\":\"http://hopparr-demo-hopparr:8080\",\"Secret\":\"$secret\"}"
  # KefinTweaks as its README installs it, in a fixed version.
  kefin=https://cdn.jsdelivr.net/gh/ranaldsgift/KefinTweaks@v0.5.3
  post Plugins/f5a34f7b2e8a4e6aa7223a216a81b374/Configuration "$(jq -n --arg root "$kefin/" --arg defaults "$(curl -sfL "$kefin/kefinTweaks-default-config.js")" '
    def script(name; code): {Name: name, Script: code, Enabled: true, RequiresAuthentication: false};
    {CustomJavaScripts: [
      script("KefinTweaks-Config"; $defaults + "\nwindow.KefinTweaksConfig = {...window.KefinTweaksDefaultConfig, kefinTweaksRoot: \"" + $root + "\"};"),
      script("KefinTweaks"; "const script = document.createElement(\"script\"); script.src = \"" + $root + "kefinTweaks-plugin.js\"; script.async = true; document.head.appendChild(script);")
    ], PluginJavaScripts: [], DisableScriptInjectionMiddleware: false, AllowExternalScriptUrls: true}')"
  post 'Auth/Keys?app=hopparr' ''
  jellyfin_key="$(curl -sf -H "Authorization: $client" "$jellyfin/Auth/Keys" | jq -r '.Items[] | select(.AppName == "hopparr") | .AccessToken')"

  (
    umask 077
    [ ! -f .private/session ] || cp .private/session "$demo/hopparr/ncore-session"
    cat > "$demo/hopparr.env" <<E
HOPPARR_SECRET=$secret
HOPPARR_TMDB_KEY=$(tr -d '[:space:]' < .private/tmdb.key)
HOPPARR_JELLYFIN_URL=http://hopparr-demo-jellyfin:8096
HOPPARR_JELLYFIN_API_KEY=$jellyfin_key
HOPPARR_QBITTORRENT_URL=http://hopparr-demo-qbittorrent:8080
HOPPARR_QBITTORRENT_API_KEY=$qbt_key
HOPPARR_DOWNLOADS_PATH=/downloads
HOPPARR_LIBRARY_PATH=/media/movies
E
  )
  # So that the web plugins start with their configuration. The library comes last: a restart would interrupt its first scan.
  run_jellyfin
  post 'Library/VirtualFolders?name=Movies&collectionType=movies&refreshLibrary=true' \
    '{"LibraryOptions":{"PathInfos":[{"Path":"/media/movies"}]}}'
  add_series
}

case "${1:-}" in
  start)
    podman network exists hopparr-demo || podman network create hopparr-demo > /dev/null
    if [ -f "$demo/hopparr.env" ]; then
      run_qbittorrent
      run_jellyfin
    else
      setup
    fi
    run_hopparr
    echo "Jellyfin:    $jellyfin       (admin, anna or bence; password hopparr-demo)"
    echo "qBittorrent: http://127.0.0.1:8080  (admin; password hopparr-demo)"
    ;;
  stop)
    # Gives qBittorrent time to save its torrents.
    podman stop -i -t 30 hopparr-demo-hopparr hopparr-demo-jellyfin hopparr-demo-qbittorrent > /dev/null
    echo "Stopped. Downloads and settings are kept in $demo"
    ;;
  update)
    build
    podman stop -i -t 30 hopparr-demo-hopparr hopparr-demo-jellyfin > /dev/null
    install_plugin
    run_jellyfin
    add_series
    run_hopparr
    ;;
  *)
    sed -n '2,8s/^# \{0,1\}//p' "${BASH_SOURCE[0]}"
    exit 1
    ;;
esac
