# Hopparr

Hopparr lets the users of a Jellyfin server request movies and series that are not in the library yet. It searches nCore, picks a release by language and quality, downloads it with qBittorrent and links it into the library. It understands Hungarian titles, dubs and subtitles, and it replaces Radarr, Sonarr, Prowlarr and Seerr.

1. A user searches in Jellyfin. Below what the library has, they see movies and series that can be requested.
2. They request one. Hopparr searches nCore at once, and within seconds they see "Downloading" with the time left, or that it may take longer.
3. If nothing fits, the admin gets a Discord message and can pick a release by hand. Hopparr keeps looking, too.
4. The video appears in the library, often before it is completely downloaded.

It has two parts:
- the **container** does the work. It has no user interface and is not reachable from outside;
- the **Jellyfin plugin** adds search results, requests and an admin panel to Jellyfin's web interface. It talks to the container for the logged-in user.

It works wherever Jellyfin's web interface does: in browsers, in the desktop and phone apps that load it, and in Jellyfin's app for LG TVs from 2018 on. On TVs everything works with the remote's arrow keys, "My requests" is a button at the top, and problems cannot be reported. Samsung's TVs load the web interface, too, but nobody has tried them. Native apps, such as the one for Android TV, cannot show Hopparr. So far it has been tested in Chromium-based browsers only.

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

Hopparr has qBittorrent save its downloads directly in `HOPPARR_DOWNLOADS_PATH`. It checks the folders when it starts and before each import, and reports a problem to Discord.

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

Jellyfin needs a library of the type "Movies" with the folder of `HOPPARR_LIBRARY_PATH`, and one of the type "Shows" with the folder of `HOPPARR_SERIES_PATH`. If a library is still empty, its first movie or episode takes about two minutes longer to appear. Jellyfin ignores a library folder that was empty until its next full scan, which Hopparr then starts.

If you use Jellyfin Enhanced, turn off its Seerr search. Otherwise users see two ways to request.

## Requests
- **What can be requested:** movies that are out digitally, on a streaming platform or on disc, or whose cinema release was a year ago; and seasons of which at least one episode has aired.
- **Limits:** none at first. Under Users you can set one for everybody and different ones for single users, or block a user. Movies and seasons are counted separately. A request over the limit waits for your approval. Jellyfin administrators have no limit.
- **Denying:** you can give a reason, which the user sees. The movie or season cannot be requested again for 90 days. You can change that time in the settings, or allow it again earlier.
- **Shorter search:** Jellyfin's own search shows at most 20 results in each row, so that it stays fast on TVs and phones. More letters find what is further down.
- **Asking together:** when something is already requested, others can join the request, and see its status under "My requests", too.

## Which release it picks
The panel's Quality tab has a profile for movies and one for series. At first both prefer small files with Hungarian sound:

- **Language:** Hungarian and the original language, then Hungarian, then any other with Hungarian subtitles. Hopparr reads the languages from the release's NFO; without a readable one it guesses them from the name.
- **Quality:** BluRay 720p, WEB 1080p, WEB 720p, BluRay 1080p, Remux 1080p, HDTV 1080p, HDTV 720p.
- **Size:** at most 10 GiB for a movie, and up to 12 GiB if nothing smaller fits. For series, 2 and 3 GiB for each episode.
- **Preferred and blocked words:** whole words or phrases after the title in the release's name. Upper and lower case, accents and punctuation make no difference. A blocked word rules a release out. A preferred one decides between releases of the same language and quality.

If nothing fits, Hopparr searches again every 6 hours, which you can change. It never replaces a movie by a better version by itself.

**By hand:** The Movies and Series tabs show the whole library as posters, also what was there before Hopparr. With "Also search TMDB" or "Also search TVDB", a search finds what you don't have, too. Each movie and series has a page of its own:

- **Manual search** shows every release and why Hopparr would not pick it. You can download any of them, also as a second version of what you have, or search nCore with other words.
- **Import from existing download** uses a video that is in qBittorrent already, for the movie or for the episodes of a season.
- **Remove** deletes the folder with everything in it. It shows the list first, and asks whether the torrents should go as well.
- **Files** lists everything in the folder. You can delete single files, and whole seasons.

**Folders:** every movie and series has one folder, named like `Title (2020) [imdbid-tt1234567]`. When Hopparr adds something to a movie or series whose folder has another name, for example from Radarr or Sonarr, it renames the folder first, and merges several folders into one. A movie's files get the same name and their quality; episodes keep their names. Nothing is overwritten or deleted. Jellyfin remembers what was watched, as long as it knew the IMDb ID before, which it loads with its metadata. It takes a renamed movie or series out of playlists and collections.

## Series
Users request seasons. Hopparr prefers season packs, also those with several seasons, of which it downloads only the requested ones. In a pack, the first episode is downloaded first and then the second.

- **While a season airs,** each episode is looked for every 15 minutes on its first day, hourly for a week, and then at the interval for retries. After a day, which you can change, a missing episode is reported to Discord.
- **When it is over,** Hopparr looks for the season pack for 90 days and puts it in place of the single episodes. What you have watched stays marked. The old torrents are deleted with their files once they have seeded for as long as nCore requires, or when nCore has dropped them.
- **Series from before Hopparr** are only changed by hand, in the panel, or when a requested season is added to them.
- **A new season** is not downloaded until somebody requests it, in the search or with "Request more" at the seasons on the page of the show.
- **Not automatic:** specials, daily shows, and anime with absolute episode numbers.

**When nCore numbers the seasons differently:** Hopparr, Jellyfin and your users always see the seasons as TVDB has them by default. nCore often has the parts of a streaming service as seasons instead: what is one season of 18 episodes on TVDB can be S01 with 10 and S02 with 8 there. TVDB knows such orders, too. When nCore has a season that TVDB's default order lacks, Hopparr takes the order that fits and translates the names, so S02E03 becomes episode 13, and both packs are downloaded for the one season. It waits until two torrents name such a season, and for up to 30 days when it could be a new season that TVDB does not have yet.

If Hopparr gets it wrong or cannot tell, set "Episode order on nCore" at the end of the series' page. It is there when TVDB has several orders for the series. The change counts for new searches and downloads. If something is in the library under a wrong number, download its release again with a manual search. Some series were cut into other episodes for a streaming service. Those have no number in TVDB's default order, so only you can assign them, with "Import from existing download".

When a season is added to a pack that is complete already, qBittorrent 5.2 sometimes needs up to half an hour to find its seeds again. If that bothers you, turn on Settings > qBittorrent > "Reconnect to seeds faster". Hopparr then adds an unreachable local address as a peer, which makes qBittorrent reconnect.

## Watching while it downloads
Users can start watching a movie, or an episode with a torrent of its own, when 30% of it is downloaded. You can change the percentage in the panel under Settings > Watching while downloading, or leave it empty to wait for the whole video. Until then, users see in about how long they can watch it. After that, they see a warning when the download is slower than the video plays.

For this, Jellyfin's options "Throttle Transcodes" and "Delete segments" (Dashboard > Playback > Transcoding) should be on. Both are off in a new Jellyfin. The same card in the panel tells you when they are off, and can turn them on.

## Problem reports
The flag button on the page of a movie, series, season or episode reports a problem with it. The report goes to Discord and to the panel's Problems tab, where an admin resolves or ignores it. The user sees the outcome under "My requests".

"Scan the library" on the same tab looks for problems by itself:

- **Movies** without a playable file, or without a version that fits the qualities, languages and blocked words under Quality. The size doesn't matter.
- **Missing episodes** of a season that you have, once they have been out for the days set under Settings.
- **Missing seasons** before one that you have.
- **Downloads** whose name is clearly that of another movie, series or season.
- **Folders** with the wrong name, or several of one movie or series. If one can't be renamed safely, it says why.

What has an open request is left out. A later scan doesn't report again what you ignored, and resolves what is gone. Discord gets no message about it.

**Fix** has Hopparr solve a problem, and **Fix all** every one of a kind. Folders are renamed and merged, after you have seen what changes. For the others, except a wrong title, Hopparr searches nCore once and downloads the best release that fits. If there is none, the problem says so. When a movie gets a better version, you choose what happens to the old one: remove it and delete its torrent once nCore's seeding requirement is met, remove it and keep the torrent, or keep both. The old version stays until Jellyfin has the new one.

## Update and back up
The image has three kinds of tags: `1.3` is that version and never changes, `1` is the newest version 1.x, and `latest` is the newest of all. After 1.2, breaking changes only come with a new major version, such as 2.0.

The container and the plugin belong together, so update both:

1. Stop the container and copy its `/data` volume. A new version may change the database, and an older one cannot read it after that.
2. Change the version in your compose file, and run `docker compose up -d hopparr`.
3. Update Hopparr in Dashboard > Plugins, and restart Jellyfin.

`/data` holds the database, with your settings, nCore password and webhook, and the nCore session. Only Hopparr's own user can read these files. Keep backups of it private.

## Build and test
Nothing needs the .NET SDK on your machine; it runs in a container, with Docker or podman.

```sh
docker build -t hopparr .   # the container image
./build-plugin.sh           # the plugin, in artifacts/; needs bun
./dev.sh test               # unit tests
tests/live-qbittorrent.sh   # the qBittorrent client with a real qBittorrent
tests/live-jellyfin.sh      # the series library with a real Jellyfin
dev/e2e/up.sh && dev/e2e/test.sh && dev/e2e/test-series.sh; dev/e2e/down.sh   # whole requests with both (podman, 5 GB of disk space, half an hour)
dev/test-server.sh          # Jellyfin with an invented Hopparr, for the browser checks in dev/browser-check.mjs and dev/panel-check.mjs (podman)
dev/tv-check.sh             # the same server in the old browsers of LG TVs, with a remote's keys (podman)
dev/demo/demo.sh start      # a local demo with the real nCore and other web plugins (podman)
```

`plan.md` tells how Hopparr works inside, and why.

### Publish a version
A breaking change needs a new major version. Until then, it cannot be released.

1. Change the version in `src/Hopparr.Plugin/Hopparr.Plugin.csproj`, `compose.example.yaml`, and the scripts in `dev/` that name the plugin's folder. Run the tests, commit, and tag it.
2. Build the image for `ghcr.io/varma02/hopparr:<version>` and push it, also with the tags `<major version>` and `latest`. With podman, build with `--format docker`, or the health check is lost.
3. Run `./build-plugin.sh`. Zip the files in the new folder in `artifacts/`, without the folder itself.
4. On the branch `plugin`, add the zip, and put the version first in `manifest.json`: its `checksum` is the zip's MD5, and `targetAbi` the oldest Jellyfin it works with. Jellyfin offers the update as soon as the branch is pushed.

## Translate
Every text is in `translations/`, one file per language: `user` is what everybody sees, `panel` the admin panel, and `discord` the messages.

1. Copy `en.json` to your language's code, such as `de.json` or `pt-br.json`, and translate the texts. Keep the names on the left and the placeholders, such as `{title}`.
2. Run `./dev.sh test`. It tells you about missing texts and placeholders. A missing text appears in English.
3. Build the plugin and the container image again.

Users get the language they chose in Jellyfin, and English if it has no file here. The language of the Discord messages is chosen in the admin panel. Movie titles and descriptions exist only in Hungarian and English.

## Where the metadata comes from
Series metadata is provided by [TheTVDB](https://thetvdb.com). Please consider adding missing information or [subscribing](https://thetvdb.com/subscribe). Movie metadata, and Hungarian texts of series that TheTVDB lacks, come from [TMDB](https://www.themoviedb.org). This product uses the TMDB API but is not endorsed or certified by TMDB.

## License
[GPL-3.0](LICENSE), like Jellyfin.
