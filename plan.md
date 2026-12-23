# Hopparr plan

Movies are done and running in the demo. Series are being built.

## How it fits together
- **Hopparr container** (C#, .NET 10): nCore, matching, qBittorrent, import, limits, Discord, SQLite database. It sits on the same Docker network as Jellyfin and qBittorrent, with no public Traefik route.
- **Jellyfin plugin** (C#, 12.4): adds TMDB results to search, "My requests" and the admin panel. It forwards calls with the logged-in user's ID and a shared secret.
- The plugin has to inject a script into the web page, because Jellyfin 12 search plugins can only return items already in the library. It does this through the File Transformation plugin you already have installed, which has a build for 12.4. After a Jellyfin upgrade, Hopparr's UI returns once that plugin supports the new version. It works in browser, desktop and the Android/iOS apps.
- **Dependencies:** ASP.NET, `Microsoft.Data.Sqlite`, and AngleSharp to read nCore pages. The UI is plain TypeScript with no framework. Small things are written by hand; for big ones, such as graphs, we use an established library.
- **UI language:** Hungarian and English, following Jellyfin's setting. Every text is in `translations/`, one file per language; the Discord messages have their own language setting.
- **Look:** the admin panel has its own daisyUI-like style; everything users see blends into Jellyfin.
- **Hosting:** a local git repo for now, with the Docker image built locally. It will later be public on GitHub, so no secrets or private nCore data are ever committed.

## Request flow
1. Search shows library matches first, then TMDB movies you don't have, searchable by Hungarian or original title.
   - Unreleased movies are not listed and cannot be requested; the container checks this too, not just the search page.
   - Released means out digitally, on a streaming platform or on disc. Hopparr uses TMDB's digital and disc dates and streaming listings, from any country. Cinema-only movies stay hidden.
   - TMDB lacks those dates for some older movies, so a movie also counts as released one year after its cinema premiere.
2. On Request, limits are checked. Within the limit, the nCore search starts at once and the user sees a spinner.
3. Within 5 seconds they see "Downloading" with an ETA, or "Logged, this may take longer". After 5 seconds it shows "Requested" and the search continues in the background.
4. If nothing fits, you get one Discord alert and Hopparr keeps rechecking on an adjustable schedule.
   - Everything that needs you is sent to Discord once: approvals, movies not found, failures, reported problems, a new nCore login, and problems with a service or folder.
5. You open the admin panel, run a manual search, see every release with the reason it was rejected, and pick one.
6. When the download finishes, Hopparr symlinks it into the library, asks Jellyfin to scan that folder and tells the user inside Jellyfin.
   - `/downloads` and `/media` are mounted at the same paths in qBittorrent, Jellyfin and Hopparr, so the links work in all of them. Movies go to `/media/movies`.
   - Torrents download in order, first and last parts first. From 30% of the video (adjustable, or off) the movie is linked early and can be watched while the rest downloads. From the start, users see how long it takes until the movie can be watched without catching up with the download. Jellyfin's options "Throttle Transcodes" and "Delete segments" have to be on for this, because otherwise it converts far ahead of the viewer.
   - Folder and file names use the English title, or the original title when there is no English one: `Dune Part Two (2024) [imdbid-tt15239678].mkv`. Single files are linked, not folders.
   - The library entry only points at the download. Deleting a torrent's files would break the movie, so Hopparr checks for that first.
- The ETA comes from qBittorrent, so it shows "calculating" until the download has a stable speed.

## Choosing a release
- **Matching:** the IMDb ID is the main identifier wherever one exists: nCore search, the Jellyfin library and folder names (`[imdbid-tt...]`). TMDB ID or title plus year is used only when there is none, or when nCore finds nothing by the IMDb ID.
- **Language order (adjustable):** Hungarian + the movie's original language, Hungarian audio, other audio with full Hungarian subtitles, otherwise not found.
- **Quality profiles like Radarr:** allowed qualities in order, size limits, minimum seeders, preferred and blocked words.
- **Default profile (adjustable):** BluRay 720p, WEB 1080p, WEB 720p, BluRay 1080p, Remux 1080p, then HDTV 1080p and 720p, each at most 10 GB. Up to 12 GB is a last resort when nothing smaller fits. SD is not picked automatically.
- **No automatic upgrades for now:** Hopparr stops at the first suitable release. You can add another version by manual search, which Jellyfin shows as one movie with several versions, and remove the old one.
- nCore's category shows whether a release is Hungarian. Its NFO or tech info file (MediaInfo/BDInfo) lists the exact audio and subtitle languages, so that decides; the release name is only a first hint.

## nCore and other sites
- Each site is a module behind one interface: log in, search, details, download torrent, seeding rule.
- The nCore user name and password and the Discord webhook are set in the admin panel and take effect without a restart. The panel never shows a saved password or webhook address again.
- The login session is saved. When it expires, Discord alerts you, you enter a 2FA code in the admin panel, and waiting requests resume. Failed logins are never retried automatically, because they can trigger nCore's captcha.
- Torrents seed forever. Deleting a movie asks separately about its torrent and warns if the seeding requirement isn't met (48 hours plus 0.4 hours per GB, reduced by the ratio reached).

## Limits and existing movies
- A global default limit (X movies per Y days), a per-user override, and a per-user block.
- A request over the limit waits for your approval in the admin panel, and the user sees "Waiting for approval". The nCore search starts once you approve it.
- Jellyfin administrators are exempt from limits and blocks.
- After a request is denied, nobody can request that movie for 90 days. The admin can change the number of days or make it forever, can still download the movie with a manual search, and can allow it again earlier.
- The admin can pause, resume or stop a download. Stopping removes the torrent and, unless the admin says otherwise, what it has downloaded. The request then waits for the admin.
- When a release cannot be found by IMDb ID or title, the admin can search nCore with other words, or assign any video in qBittorrent to the movie.
- Search leaves out what TMDB marks as adult, and obscure films with its keyword "softcore" (fewer than 50 votes). Wider keywords would hide films such as Taxi Driver. An IMDb ID finds every movie.
- When a movie is already requested, others can join with "Kérem én is". It then appears in their "My requests" too, and they are told when it is ready. Joining doesn't count towards their limit.
- Users can report a problem (picture, sound, subtitles or something else) from the page of any movie, series, season or episode in the library. The admin resolves or ignores the report in the panel, and the user sees the outcome under "My requests".
- Existing movies are listed from Jellyfin, so no Radarr import is needed. You can search for other releases of them, remove a version or delete them manually; Hopparr never acts on them by itself.

## Series
### Requesting
- Search also shows series. TVDB supplies titles, seasons, episodes and air times; TMDB only fills in missing Hungarian texts. The IMDb ID identifies a series everywhere it has one. TVDB's terms require a visible credit with a link.
- The dialog lists the seasons with their state, plus "all seasons". A season can be requested once its first episode has aired. New seasons are never fetched without a request. Specials (season 0) are ignored for now.
- Series get their own limit, counted in seasons: global, per user, or blocked. Approvals, denials, "Me too" and problem reports work as for movies.
- "My requests" shows one row per season, such as "6 of 10 episodes, next on Friday".

### Choosing releases
- Series get their own profile: your movie order and languages, at most 2 GB per episode, and up to 3 GB as a last resort when nothing smaller fits. All of it is adjustable. A pack's size is divided by its episodes.
- For a finished season, packs come first. A multi-season pack is used when it is the best option, and only the requested seasons, NFO and sample files are downloaded. Requesting another season later extends the same download.
- Single episodes are used while a season airs, or when no pack fits.
- Names are read as `S01E02`, `S01`, `S01-S05` and `COMPLETE`, with Hungarian or English titles. The files inside decide which episodes a pack really has.

### Seasons that are still airing
- As with movies, an episode is taken as soon as the profile accepts one, without waiting for a better version.
- After an episode's air time, nCore is checked every 15 minutes for a day, then hourly for a week, then at the normal retry interval.
- Discord gets one alert when an aired episode is still missing after 1 day. The time is adjustable in the panel.
- After the final episode, the same schedule looks for the season pack. It must pass the profile, and its languages must be no worse than the episodes you have.
- The links then switch to the pack under the same file names, so watched marks should stay. Old episode torrents are deleted with their files once nCore's seeding requirement is met, or right after the switch if nCore has already deleted them.

### Library and admin panel
- Files go to `/media/series/Title (2021) [imdbid-tt...]/Season 01/Title S01E02.mkv`, as links to single files. Episodes of a pack appear one by one as they finish; a single episode can be watched from 30%, like a movie.
- The panel gets a Series tab: existing series by season, with manual search, download, remove, and assigning files by hand. Series from Sonarr are listed but never touched automatically.
- Daily shows and anime with absolute numbering are left to the admin's manual search for now.

## Coding standards
Based on your `andrej-skill.md` and `tncr-skill.md`:
- Simplest code that does the job: no unrequested features or options, and no abstraction with a single use. The site module interface stays because you asked for it.
- One typed request status (such as searching, waiting for approval, downloading, ready) drives the UI, alerts and retries, instead of scattered flags.
- The container owns all rules; the plugin only shows and forwards. Both share the same typed request and response models.
- Files stay well under 1,000 lines, and related database changes are saved together or not at all.
- Unclear points are asked, not guessed, and edits touch only what the task needs.
- Each build step ends with its check passing and a strict review against `tncr-skill.md`.

## Build order
1. **nCore check (done):** samples were collected with the session you exported and cleaned of private data. They and the session stay out of git; committed tests use made-up pages.
2. **Core:** nCore module, matching and profiles, tested against those saved pages. *Check: known movies get the release you would pick.*
3. **Download and import:** qBittorrent by API key, ETA, symlinks, and a startup check that symlinks work. *Check: one real movie reaches the library and keeps seeding.*
4. **Plugin:** search results, request button with spinner, "My requests", limits. *Check: the full flow works in a browser and the phone app.*
5. **Admin panel:** manual search, approvals, profiles, users, 2FA entry, Discord, managing existing movies. *Check: a request with no match is alerted once and finished by manual search.*
6. **Demo on this machine:** Jellyfin with the same web plugins, qBittorrent and Hopparr, in the browser only, with the real nCore.
7. **Trial beside Radarr**, then switch Radarr off. *Check: you are happy with its picks.*
8. **Series**, then a trial beside Sonarr. After that Sonarr, Prowlarr, Seerr and Jellyfin Enhanced go.
   - TVDB data and release names. *Check: about 100 real nCore names and 10 series are read correctly.*
   - Partial packs. *Check: nCore's activity page counts the seeding time of a pack with one season selected.*
   - Finished seasons. *Check: a season reaches Jellyfin end to end, then a second one from the same pack.*
   - Airing seasons. *Check: a simulated season runs from the first episode to the pack.*
   - Pages and admin panel, then the demo.
- Until step 8, series requests stay in Seerr. I'd turn off Jellyfin Enhanced's search results at step 7 so movies don't appear twice.

## Risks
- nCore has no official API, so a site redesign can break the module; Hopparr then alerts you instead of reporting "not found". nCore's general rules don't mention automated access; they do forbid sharing the passkey or `.torrent` files, so Hopparr never sends either anywhere except your own qBittorrent.
- RAR-packed releases can't be linked. None of the samples checked so far were packed; if one is, Hopparr reports it instead of importing it.
- A major Jellyfin upgrade can break the plugin, but not running downloads.

## Sources
- [nCore definition in Prowlarr](https://github.com/Prowlarr/Indexers/blob/master/definitions/v11/ncore.yml), [ncoreparser](https://github.com/radaron/ncoreparser), [captcha warning](https://github.com/darktohka/qbittorrent-plugins)
- [Jellyfin 12.0 notes](https://github.com/jellyfin/jellyfin/releases/tag/v12.0), [Jellyfin Enhanced compatibility](https://n00bcodr.github.io/Jellyfin-Enhanced/latest/getting-started/compatibility/), [qBittorrent 5.2.4 API changes](https://github.com/qbittorrent/qBittorrent/blob/release-5.2.4/WebAPI_Changelog.md)
