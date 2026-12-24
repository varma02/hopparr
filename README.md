# Hopparr

Hopparr lets the users of a Jellyfin server request movies and series that are not in the library yet. It searches nCore, picks a release by language and quality, downloads it with qBittorrent and links it into the library. It understands Hungarian titles, dubs and subtitles, and it replaces Radarr, Sonarr, Prowlarr and Seerr.

It has two parts:
- the **container** does the work. It has no user interface and is not reachable from outside;
- the **Jellyfin plugin** adds search results, requests and settings to Jellyfin's web interface. It talks to the container for the logged-in user.

## What you need
- Jellyfin 12.4, with the [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) plugin in the version made for 12.4
- qBittorrent 5.2 or later
- Docker with Compose, on an x86-64 machine
- these keys:
  - **Jellyfin API key:** Dashboard > API Keys
  - **qBittorrent API key:** Options > WebUI
  - **TMDB API key:** the short "API Key" from [your TMDB settings](https://www.themoviedb.org/settings/api), not the "Read Access Token"
  - **TVDB API key:** [sign up for the API](https://thetvdb.com/api-information/signup) for a personal project, and copy the v4 key. A key that also needs a subscriber's PIN does not work.
  - **Discord webhook:** Channel settings > Integrations > Webhooks. Everything that needs an admin is posted there.

## The same paths everywhere
Hopparr does not copy videos. It puts symbolic links into the library that point into the downloads folder. A link only works where its target has the same path, so the downloads folder and the media folder must be mounted **at exactly the same paths** in the Jellyfin, qBittorrent and Hopparr containers:

| On the host (example) | In all three containers |
|---|---|
| `/srv/downloads` | `/downloads` |
| `/srv/media` | `/media` |

Hopparr checks this when it starts and before each import, and reports a problem to Discord.

> **Warning: qBittorrent's share limits.** The files in the downloads folder *are* your movies and series. If qBittorrent removes torrents together with their files when a ratio or seeding time is reached, those videos disappear from Jellyfin. In Options > BitTorrent > Seeding Limits, choose "Stop torrent" or "Remove torrent", never "Remove torrent and its files". The same goes for categories with their own limits and for deleting torrents by hand.

## Install the container
1. Copy `example.env` to `hopparr.env`, fill it in, and run `chmod 600 hopparr.env`.
2. Copy the service from `compose.example.yaml` into your compose file. Adjust the user, the host folders and the network. Hopparr must be in the same Docker network as Jellyfin and qBittorrent. Do not publish a port and do not add a Traefik route.
3. Run `docker compose up -d hopparr`. If something is missing in `hopparr.env`, `docker compose logs hopparr` lists it.

## Install the plugin
1. Install File Transformation in Jellyfin.
2. In Dashboard > Plugins, add this repository, and then install Hopparr from the catalog:
   `https://raw.githubusercontent.com/varma02/hopparr/plugin/manifest.json`
3. Restart Jellyfin.
4. Open Dashboard > Plugins > Hopparr. Enter `http://hopparr:8080` and the `HOPPARR_SECRET` from `hopparr.env`, test the connection, and save.
5. In Hopparr's admin panel, open Settings. Log in to nCore with your user name, password and, if your account uses one, a 2FA code. Then save the Discord webhook.

Jellyfin needs a library of the type "Shows" with the folder of `HOPPARR_SERIES_PATH`. If a library is still empty, its first movie or episode takes about two minutes longer to appear. Jellyfin ignores a library folder that was empty until its next full scan, which Hopparr then starts.

## Series
Users request seasons. Hopparr prefers season packs, also those with several seasons, of which it downloads only the requested ones.

- **While a season airs,** each episode is looked for every 15 minutes on its first day, hourly for a week, and then at the interval for retries. After a day, which you can change, a missing episode is reported to Discord.
- **When it is over,** Hopparr looks for the season pack for 90 days and puts it in place of the single episodes. What you have watched stays marked. The old torrents are deleted with their files once they have seeded for as long as nCore requires, or when nCore has dropped them.
- **Series from before Hopparr** are only changed by hand, in the panel.
- **Not automatic:** specials, daily shows, and anime with absolute episode numbers.

## Watching while it downloads
Users can start watching a movie, or an episode with a torrent of its own, when 30% of it is downloaded. You can change the percentage in the panel under Settings > Watching while downloading, or leave it empty to wait for the whole movie. Until then, users see in about how long they can watch it. After that, they see a warning when the download is slower than the movie plays.

For this, Jellyfin's options "Throttle Transcodes" and "Delete segments" (Dashboard > Playback > Transcoding) should be on. Both are off in a new Jellyfin. The same card in the panel tells you when they are off, and can turn them on.

## Problem reports
The flag button on the page of a movie, series, season or episode reports a problem with it. The report goes to Discord and to the panel's Problems tab, where an admin resolves or ignores it. The user sees the outcome under "My requests".

## Build and test
Nothing needs the .NET SDK on your machine; it runs in a container.

```sh
docker build -t hopparr .   # the container image
./build-plugin.sh           # the plugin, in artifacts/; needs bun
./dev.sh test               # unit tests
dev/e2e/up.sh && dev/e2e/test.sh && dev/e2e/test-series.sh; dev/e2e/down.sh   # whole requests with real Jellyfin and qBittorrent (podman)
dev/demo/demo.sh start      # a local demo with the real nCore and other web plugins (podman)
```

## Translate
Every text is in `translations/`, one file per language: `user` is what everybody sees, `panel` the admin panel, and `discord` the messages.

1. Copy `en.json` to your language's code, such as `de.json` or `pt-br.json`, and translate the texts. Keep the names on the left and the placeholders, such as `{title}`.
2. Run `./dev.sh test`. It tells you about missing texts and placeholders. A missing text appears in English.
3. Build the plugin and the container image again.

Users get the language they chose in Jellyfin, and English if it has no file here. The language of the Discord messages is chosen in the admin panel. Movie titles and descriptions exist only in Hungarian and English.

## Where the metadata comes from
Series metadata is provided by [TheTVDB](https://thetvdb.com). Please consider adding missing information or [subscribing](https://thetvdb.com/subscribe). Movie metadata, and Hungarian texts of series that TheTVDB lacks, come from [TMDB](https://www.themoviedb.org). This product uses the TMDB API but is not endorsed or certified by TMDB.

## Your data
The `/data` volume holds the database, with your settings, nCore password and webhook, and the nCore session. Only Hopparr's own user can read these files. Keep backups of it private.

## License
[GPL-3.0](LICENSE), like Jellyfin.
