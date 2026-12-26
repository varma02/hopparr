# Hopparr plan

How Hopparr works inside, and why. Version 1.3 has everything that is described here; [What is left](#what-is-left) lists what does not exist or has not been tried yet. The [README](README.md) tells how to install and use it. "You" is the admin.

## How it fits together
- **Hopparr container** (C#, .NET 10): nCore, matching, qBittorrent, import, limits, Discord, SQLite database. It sits on the same Docker network as Jellyfin and qBittorrent, with no public Traefik route.
- **Jellyfin plugin** (C#, 12.4): adds movies and series that are not in the library to the search, and "My requests", problem reports and the admin panel. It forwards calls with the logged-in user's ID and a shared secret.
- The plugin has to inject a script into the web page, because Jellyfin 12 search plugins can only return items already in the library. It does this through the File Transformation plugin, which has a build for 12.4. After a Jellyfin upgrade, Hopparr's UI returns once that plugin supports the new version. It is meant for browsers and for the desktop, Android and iOS apps, which all load the web interface.
- **Dependencies:** ASP.NET, `Microsoft.Data.Sqlite`, and AngleSharp to read nCore pages. The UI is plain TypeScript with no framework. Small things are written by hand; for big ones an established library is used.
- **UI language:** Hungarian and English, following Jellyfin's setting. Every text is in `translations/`, one file per language; the Discord messages have their own language setting.
- **Look:** the admin panel has shapes like daisyUI's in Jellyfin's own colours; everything users see blends into Jellyfin.
- **Hosting:** the code is public on GitHub, so no secrets or private nCore data are ever committed. The image is in GitHub's registry. The plugin's zip files and their list for Jellyfin are on the branch `plugin`.

## Request flow
This is about movies; [Series](#series) tells what is different there.

1. Search shows library matches first, then movies from TMDB and series from TVDB that you don't have, by Hungarian or original title.
   - The two are searched side by side, and neither waits for the other. Both searches are remembered for 10 minutes.
   - Unreleased movies are not listed and cannot be requested; the container checks this too, not just the search page.
   - Released means out digitally, on a streaming platform or on disc. Hopparr uses TMDB's digital and disc dates and streaming listings, from any country. Cinema-only movies stay hidden.
   - TMDB lacks those dates for some older movies, so a movie also counts as released one year after its cinema premiere.
2. On Request, limits are checked. Within the limit, the nCore search starts at once and the user sees a spinner.
3. Within 5 seconds they see "Downloading" with an ETA, or "Logged, this may take longer". After 5 seconds it shows "Requested" and the search continues in the background.
4. If nothing fits, you get one Discord alert and Hopparr keeps rechecking on an adjustable schedule.
   - Everything that needs you is sent to Discord once: approvals, movies not found, failures, reported problems, a new nCore login, and problems with a service or folder.
5. You open the movie's page in the admin panel, run a manual search, see every release with the reason it was rejected, and pick one.
6. When the download finishes, Hopparr symlinks it into the library, asks Jellyfin to scan that folder and tells the user inside Jellyfin.
   - `/downloads` and `/media` are mounted at the same paths in qBittorrent, Jellyfin and Hopparr, so the links work in all of them. Movies go to `/media/movies`.
   - Torrents download in order, first and last parts first. From 30% of the video (adjustable, or off) the movie is linked early and can be watched while the rest downloads. From the start, users see how long it takes until the movie can be watched without catching up with the download. Jellyfin's options "Throttle Transcodes" and "Delete segments" have to be on for this, because otherwise it converts far ahead of the viewer.
   - Folder and file names use the English title, or the original title when there is no English one: `Dune Part Two (2024) [imdbid-tt15239678]`. The file name of a movie also has its quality, which Jellyfin shows as the name of the version: `Dune Part Two (2024) [imdbid-tt15239678] - WebDl-1080p.mkv`. Single files are linked, not folders.
   - Every movie and series has only one folder. Before something is linked, a folder with another name is renamed, and several are merged. A movie's videos and what is named after them get the new name too; episodes keep theirs. Nothing is overwritten or deleted by that. Folders that are links, that hold several movies or whose movie has no ID stay as they are.
   - Jellyfin keeps what was watched, the favourites and the date added of a renamed movie or series, but drops it from playlists and collections. It finds the marks again by the ID in the new name, so it has to know that ID before. That is so when it loads metadata from the internet; without it, a folder that had only a TMDB or TVDB ID loses its marks.
   - The library entry only points at the download. Deleting a torrent's files would break the movie, so Hopparr checks for that first.
   - The ETA comes from qBittorrent, so it shows "calculating" until the download has a stable speed.

## Choosing a release
- **Matching:** the IMDb ID is the main identifier wherever one exists: nCore search, the Jellyfin library and folder names (`[imdbid-tt...]`). TMDB ID or title plus year is used only when there is none, or when nCore finds nothing by the IMDb ID.
- **Language order (adjustable):** Hungarian + the movie's original language, Hungarian audio, other audio with full Hungarian subtitles, otherwise not found.
- **Quality profiles like Radarr:** allowed qualities in order, size limits, minimum seeders, preferred and blocked words. Languages and the other rules can be copied between the movies' and the series' profile; the qualities cannot, because their sizes mean different things.
- **Order:** releases within the normal size first, then by language, quality, preferred words, number of seasons, PROPER or REPACK, and seeders.
- **Resolution** comes from the picture size in the tech info, because names are often wrong. A cropped or unusually wide picture keeps its class: 1920x804 is 1080p, 1482x620 is 720p.
- **Default profile (adjustable):** BluRay 720p, WEB 1080p, WEB 720p, BluRay 1080p, Remux 1080p, then HDTV 1080p and 720p, each at most 10 GiB. Up to 12 GiB is a last resort when nothing smaller fits. SD is not picked automatically.
- **No automatic upgrades:** Hopparr stops at the first suitable release. You can add another version by manual search, which Jellyfin shows as one movie with several versions, and remove the old one.
- nCore's category shows whether a release is Hungarian. Its NFO or tech info file (MediaInfo/BDInfo) lists the exact audio and subtitle languages, so that decides; the release name is only a first hint. When it lists no audio or no subtitles, the torrent's description fills that in, but not with subtitles that it only links to.

## nCore and other sites
- Each site is a module behind one interface: log in, search, details, download torrent, seeding rule.
- The nCore user name and password and the Discord webhook are set in the admin panel and take effect without a restart. The panel never shows a saved password or webhook address again.
- The login session is saved. When it expires, Discord alerts you, you enter a 2FA code in the admin panel, and waiting requests resume. Failed logins are never retried automatically, because they can trigger nCore's captcha.
- Torrents seed forever, except for single episodes that a season pack has replaced. Deleting a movie asks separately about its torrent and warns if the seeding requirement isn't met (48 hours plus 0.4 hours per GB, reduced by the ratio reached).

## Limits and existing movies
- A global default limit (X movies per Y days), a per-user override, and a per-user block.
- A request over the limit waits for your approval in the admin panel, and the user sees "Waiting for approval". The nCore search starts once you approve it.
- "My requests" shows how much of the limit is left, beside the list and always in view, on phones above it. The dialog only says how many requests are left, next to the button. Users without a limit only see "No limit" on that page.
- "My requests" starts with the five newest requests and the five newest reports, and "Load more" adds five. The search shows at most 16 movies and 16 series that are not in the library.
- Jellyfin administrators are exempt from limits and blocks.
- After a request is denied, nobody can request that movie or season for 90 days. The admin can change the number of days or make it forever, can still download the movie with a manual search, and can allow it again earlier.
- The admin can pause, resume or stop a download. Stopping removes the torrent and, unless the admin says otherwise, what it has downloaded. The request then waits for the admin.
- When a release cannot be found by IMDb ID or title, the admin can search nCore with other words, or assign any video in qBittorrent to the movie.
- Search leaves out what TMDB marks as adult, and obscure films with its keyword "softcore" (fewer than 50 votes). Wider keywords would hide films such as Taxi Driver. An IMDb ID finds every movie.
- When a movie is already requested, others can join with "Kérem én is". It then appears in their "My requests" too, and they are told when it is ready. Joining doesn't count towards their limit.
- Users can report a problem (picture, sound, subtitles or something else) from the page of any movie, series, season or episode in the library. The admin resolves or ignores the report in the panel, and the user sees the outcome under "My requests".
- An admin can scan the library for problems. They are listed like those that users report, but without a Discord message.
  - It finds movies without a playable file or with no version that the quality profile allows, missing episodes of seasons that are there, missing seasons before them, downloads that are named after something else, and folders with the wrong name or several of one movie or series. Series are compared with TVDB, so nothing can be missing from one that it doesn't know.
  - Movies and seasons with an open request are left out, also when it has failed or was stopped, but a problem that was reported before stays until it is really gone. An ignored problem stays ignored: only an episode, season or file that was not part of it is reported again. A problem that is gone is resolved.
  - The names of downloads are compared loosely, because releases shorten titles. A similar title without a year can slip through. The names of real files in the library are not compared.
  - **Fix** solves a problem, or all of one kind, in the background. Folders are renamed and merged. For the other kinds, except a wrong title, the best release that the profile allows is searched for once and downloaded; if there is none, the problem says so and no request is left behind. A fix for a season brings only what the scan found, single episodes before a pack.
  - Before it downloads, a fix looks at the movie or series again: what an admin has solved in another way since is resolved, and only what is still missing is downloaded. When Jellyfin does not know yet where the files are, the fix waits, and asks it to scan once more.
  - When a better version replaces one outside the profile, the admin chooses what happens to the old one: it goes and its torrent is deleted after nCore's seeding requirement (the default), it goes and the torrent stays, or both stay. It goes only once Jellyfin has the new one, and only if the scan has reported it: a version that was added later stays. A torrent that the library still needs is never deleted.
  - The scan resolves its own problems, so the admin can only fix or ignore them. A fix ends with a new check of that movie or series.
  - Nothing is changed when a folder is not mounted or a service is down, and fixes wait until it is back. An empty downloads folder counts as not mounted when the library has links into it. A few movies or series that could not be checked are counted, and keep the problems they had.
- Existing movies are listed from Jellyfin, so no Radarr import is needed. You can search for other releases of them, remove a version or delete them manually; Hopparr never acts on them by itself.

## Series
### Requesting
- Search also shows series. TVDB supplies titles, seasons, episodes and air times; TMDB only fills in missing Hungarian texts. The IMDb ID identifies a series everywhere it has one. TVDB's terms require a visible credit with a link.
- The dialog lists the seasons with their state, plus "all seasons". On the page of a show that is in the library, a card with a + after the last season, "Request more", opens the same dialog. On phones, where the seasons scroll sideways, it is a button at the right of their title. A season can be requested once its first episode has aired. New seasons are never fetched without a request. Specials (season 0) are ignored for now.
- Series get their own limit, counted in seasons: global, per user, or blocked. Approvals, denials, "Me too" and problem reports work as for movies.
- "My requests" shows one row per season, such as "6 of 10 episodes, next on Friday".

### Choosing releases
- Series get their own profile: your movie order and languages, at most 2 GiB per episode, and up to 3 GiB as a last resort when nothing smaller fits. All of it is adjustable. A pack's size is divided by its episodes.
- For a finished season, packs come first. A multi-season pack is used when it is the best option, and only the requested seasons, NFO and sample files are downloaded. Requesting another season later extends the same download.
- A torrent is downloaded completely as soon as every season in it is requested.
- In qBittorrent, the first episode of a season gets the maximum priority and the second one a high one. That is only set when the download starts, so you can change it. A torrent with a single episode keeps the normal priority: at the maximum its parts come in any order, and it could not be watched early.
- When a complete torrent gets more files, qBittorrent 5.2.4 often does not connect to its known seeds again until one of them announces itself, up to 30 minutes later. No reannounce, restart or recheck helps, but any new peer does. That is what the setting "Reconnect to seeds faster" is for: it adds an unreachable local address as a peer. It is off by default.
- Single episodes are used while a season airs, or when no pack fits.
- Names are read as `S01E02`, `S01`, `S01-S05` and `COMPLETE`, with Hungarian or English titles. The files inside decide which episodes a pack really has.

### When nCore numbers the seasons differently
- Everything in Hopparr is in TVDB's default order. nCore can number a series by another order that TVDB has for it, such as the parts of a streaming service: one season of 18 episodes is S01 and S02 there. Names from the site are translated where they are read: the torrent's name when releases are ranked, the names of the files in it, and those that the scan compares.
- **Detection:** only a season on nCore that the default order lacks shows that another order is in use. Hopparr takes the one that has all seasons of nCore and the fewest beyond them. When none fits, or two fit equally well, nothing is translated. It never guesses from seasons that are only split differently, because their numbers say nothing.
- **Evidence:** a season counts when two torrents name it, because one can be a mistake. A torrent counts after 30 days, or at once when an episode aired in the 30 days before it: otherwise it could be a new season that TVDB does not know yet. What was seen is kept, also when nCore drops the torrents later.
- **By hand:** the page of a series has the choice between automatic, the default order and the others. Changing it has waiting requests search again.
- A pack counts for exactly the episodes that it has in the default order. Several packs can make up a season, and one that is over on nCore is used while TVDB's season still goes on.
- Each download keeps the whole order that it was picked with, so nothing renumbers it later. Those without one, from version 1.2, are in the default order.
- A number is not guessed when the order lacks it, or when the default order does not have that episode, as with a series that was cut differently for a streaming service. Such a pack is not picked and such a file is left out, but an admin can assign it.

### Seasons that are still airing
- As with movies, an episode is taken as soon as the profile accepts one, without waiting for a better version.
- After an episode's air time, nCore is checked every 15 minutes for a day, then hourly for a week, then at the normal retry interval.
- Discord gets one alert when an aired episode is still missing after 1 day. The time is adjustable in the panel.
- A season is over after the episode that TVDB marks as its last, or when nothing new has been announced for 21 days. Then the same schedule looks for the season pack, for 90 days. It must pass the profile, and its languages must be no worse than the episodes you have.
- The links then switch to the pack under the same file names, so what you have watched stays marked. Old episode torrents are deleted with their files once nCore's seeding requirement is met, or right after the switch if nCore has already deleted them. Nothing is deleted while the library folder looks empty, because then the disk is probably not mounted.

### Library and admin panel
- Files go to `/media/series/Title (2021) [imdbid-tt...]/Season 01/Title S01E02.mkv`, as links to single files. Episodes of a pack appear one by one as they finish; a single episode can be watched from 30%, like a movie.
- The page of a series in the panel lists its files by season, with manual search, download, remove, and assigning files by hand. Of series from Sonarr, only the folder is renamed, and only when something new comes into it.
- A whole movie or series is removed with its folder, whatever is in that. If the folder has something else in it too, or is the library itself or a link, only the videos and their subtitles go. The panel deletes only what it showed: when something has changed since, it shows the new list first.
- Daily shows and anime with absolute numbering are left to the admin's manual search.

## TVs
- Jellyfin's app for LG TVs loads the web client from the server, and Hopparr with it. Such a TV keeps the browser it was sold with: Chrome 53 in 2018, 79 in 2021, 94 in 2023. The build converts the users' script for Chrome 53, and `oldBrowsers.ts` adds the few functions that are missing there. The admin panel is not converted.
- Jellyfin's own search loads up to 800 results after nearly every letter and draws them all, which freezes a TV for seconds. Hopparr shortens each row to 20, on all devices. It trims the answer, because a smaller limit for the shared request would let episodes push out movies and shows.
- In the TV layout there are no problem reports and no links to other sites, and nothing is asked while a video plays.

## Coding standards
The rules for the code:
- Simplest code that does the job: no unrequested features or options, and no abstraction with a single use. The interface for sites is there so that others can be added.
- One typed request status (such as searching, waiting for approval, downloading, ready) drives the UI, alerts and retries, instead of scattered flags.
- The container owns all rules; the plugin only shows and forwards. Both share the same typed request and response models.
- Files stay well under 1,000 lines, and related database changes are saved together or not at all.
- Unclear points are asked, not guessed, and edits touch only what the task needs.
- A change is done when its tests pass and it was reviewed against these rules.

## How it is tested
- **Unit tests** cover the container's rules, with invented site pages, movies and series. No page of nCore is in the repo.
- **End to end:** real Jellyfin and qBittorrent with an invented site, from the request to the library: movies, packs with several seasons, a season that airs and is then replaced by its pack, reports and deletions.
- **TVs:** `dev/tv-check.sh` opens Jellyfin's TV layout in the Chromes that LG's TVs have, from 53 (2018) to 94 (2023), and uses it with nothing but a remote's keys.
- **Pages:** the plugin runs in a real Jellyfin against a stand-in for the container, in Chromium, on a desktop and a phone screen, in both languages.
- **Demo:** a local copy of a real setup with other web plugins and the real nCore.

## What is left
- **Not tried yet:** the phone and desktop apps, Firefox and Safari, Docker with Traefik, a large existing library, and "Reconnect to seeds faster" with real nCore torrents.
- **Not tried on a real one:** LG's TVs, only their old browsers on a computer.
- **Trial beside Radarr and Sonarr**, and then switch them off, together with Prowlarr, Seerr and the search of Jellyfin Enhanced.
- **Not there:** specials, automatic downloads of daily shows and anime, automatic upgrades, sites other than nCore, and an image for ARM machines.
- **Known limits:** after a movie is deleted, its old request still says "Ready".

## Risks
- nCore has no official API, so a site redesign can break the module; Hopparr then alerts you instead of reporting "not found". nCore's general rules don't mention automated access; they do forbid sharing the passkey or `.torrent` files, so Hopparr never sends either anywhere except your own qBittorrent.
- RAR-packed releases can't be linked. None of the samples checked so far were packed; if one is, Hopparr reports it instead of importing it.
- A major Jellyfin upgrade can break the plugin, but not running downloads.
- The library only links to the downloads. If qBittorrent deletes a torrent's files, the video is gone.

## Sources
- [nCore definition in Prowlarr](https://github.com/Prowlarr/Indexers/blob/master/definitions/v11/ncore.yml), [ncoreparser](https://github.com/radaron/ncoreparser), [captcha warning](https://github.com/darktohka/qbittorrent-plugins)
- [Jellyfin 12.0 notes](https://github.com/jellyfin/jellyfin/releases/tag/v12.0), [Jellyfin Enhanced compatibility](https://n00bcodr.github.io/Jellyfin-Enhanced/latest/getting-started/compatibility/), [qBittorrent 5.2.4 API changes](https://github.com/qbittorrent/qBittorrent/blob/release-5.2.4/WebAPI_Changelog.md)
