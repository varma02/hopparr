import type { RefusalReason, ReportProblem, ReportView, RequestView, SeasonRequestView } from '../api';
import * as http from '../http';
import { texts } from './texts';

/* Mirrors Hopparr.Contracts/AdminApi.cs, AdminSeries.cs and MediaPages.cs, as the container writes it. */

/** Of movies or of seasons, newest first: all that are open or denied for now, and as many finished ones as were asked for. */
export interface AdminRequests {
    requests: (AdminRequestView | AdminSeasonRequestView)[];
    /** Whether there are more finished ones. */
    hasMore: boolean;
}

export type FailureReason = 'QBittorrentRefused' | 'TorrentMissing' | 'TorrentBroken' | 'ImportFailed' | 'Unexpected';

export type ImportFailure =
    'ContentMissing' | 'NoVideo' | 'SeveralVideos' | 'RarArchive' | 'DiscFolder' | 'DiscImage' | 'LinkedFolder' | 'FileSystem';

/** What the requests of movies and of seasons have in common. */
interface AnyAdminRequestView {
    requesters: { userName: string }[];
    failure: FailureReason | null;
    importFailure: ImportFailure | null;
    failureDetail: string | null;
}

export interface AdminRequestView extends AnyAdminRequestView {
    request: RequestView;
    torrentName: string | null;
    /** Set once qBittorrent has the torrent. */
    torrentHash: string | null;
    /** Of the whole torrent. Only while downloading. */
    sizeBytes: number | null;
    /** Another version of a movie that is in the library or downloading already. */
    isExtra: boolean;
}

export interface AdminSeasonRequestView extends AnyAdminRequestView {
    request: SeasonRequestView;
    /** Episodes that have aired and are neither in the library nor downloading. */
    missing: number[];
    downloads: SeasonDownload[];
}

export interface SeasonDownload {
    name: string;
    hash: string | null;
    /** Of this season, that it is downloaded for. */
    episodes: number[];
    /** Of the wanted files. */
    sizeBytes: number | null;
    progress: number | null;
}

/** Newest first: all that are open, and as many closed ones as were asked for. */
export interface AdminReports {
    reports: AdminReportView[];
    /** Whether there are more closed ones. */
    hasMore: boolean;
}

export interface AdminReportView {
    report: Omit<ReportView, 'problem'> & { problem: ReportProblem | 'NoMedia' | 'Quality' | 'MissingEpisodes' | 'MissingSeasons' | 'WrongTitle' | 'Folder' };
    /** Null for what the scan found. */
    reporter: { userName: string } | null;
    /** Only for what the scan found. */
    finding: ScanFinding | null;
    /** How the latest fix is going; null when there was none. */
    fix: 'Waiting' | 'Running' | 'NothingFound' | 'Failed' | 'NotSolved' | null;
}

/** What happens to the versions that a movie has, once a better one is in the library. */
export type OldVersions = 'DeleteTorrents' | 'KeepTorrents' | 'Keep';

/** What a fix would change. */
export interface FixPreview {
    /** For folders: every file that gets another path. */
    moves: { from: string; to: string }[];
    /** Old versions that are no links to a download, so removing them loses them. */
    realFiles: string[];
    /** Old versions that Hopparr cannot remove. */
    staying: string[];
}

export interface ScanFinding {
    /** Of the missing episodes or seasons. */
    numbers: number[];
    /** The names of the downloads, or the paths of files that do not come from one. */
    files: string[];
    /** Why the quality profile does not allow the movie. */
    rejections: RejectionReason[];
    /** What the folders in the files should become; null when none can be renamed. */
    folder: string | null;
    /** A container of version 1.2 does not send it. */
    blocked?: { path: string; reason: 'LinkedFolder' | 'SeveralMedia' | 'NoOwnFolder' | 'UnknownMedia' }[];
}

export interface ScanView {
    isRunning: boolean;
    /** Of the total, which is 0 until the movies and series are counted. */
    checked: number;
    total: number;
    /** The scan before, since the container was started. */
    last: {
        outcome: 'Finished' | 'ServiceUnavailable' | 'LibraryUnavailable' | 'Failed';
        finishedAt: string;
        found: number;
        resolved: number;
        unchecked: number;
    } | null;
}

export type RejectionReason =
    'WrongMovie' | 'WrongSeason' | 'ExtrasOnly' | 'QualityUnknown' | 'QualityNotAllowed' | 'TooSmall' | 'TooLarge' | 'TooFewSeeders'
    | 'BlockedWord' | 'LanguageNotAccepted';

export interface ReleaseView {
    torrentId: string;
    name: string;
    quality: Quality;
    audioLanguages: string[];
    subtitleLanguages: string[];
    sizeBytes: number;
    seeders: number;
    rejections: RejectionReason[];
    detailsUrl: string;
    uploadedAt: string;
    /** The audio languages are only a guess from the name. */
    isAudioGuessed: boolean;
    isDownloading: boolean;
}

export interface MovieReleaseView {
    release: ReleaseView;
    /** The library's version that was downloaded from this release. */
    copy: LibraryCopy | null;
}

export interface SeriesReleaseView {
    release: ReleaseView;
    /** Null when the name does not tell what the release covers, like lastSeason. */
    firstSeason: number | null;
    lastSeason: number | null;
    /** Empty for whole seasons. */
    episodes: number[];
    bytesPerEpisode: number | null;
    /** How many of the season's episodes in the library come from this release. */
    inLibrary: number;
}

/** Identifies a version in the library. */
export interface LibraryCopy {
    itemId: string;
    versionId: string;
}

export interface AdminMovie {
    tmdbId: number;
    imdbId: string | null;
    title: string;
    originalTitle: string;
    year: number;
    posterUrl: string | null;
    isInLibrary: boolean;
}

/** A torrent in qBittorrent. */
export interface DownloadView {
    hash: string;
    name: string;
    sizeBytes: number;
    progress: number;
}

export interface DownloadedVideo {
    /** In the torrent. */
    path: string;
    sizeBytes: number;
}

/** A video of a torrent, with what its name says. */
export interface DownloadedEpisode extends DownloadedVideo {
    season: number | null;
    episode: number | null;
}

/** Every quality with its name on screen, best known first. */
export const QUALITIES = {
    BluRay720: 'Blu-ray 720p',
    BluRay1080: 'Blu-ray 1080p',
    BluRay2160: 'Blu-ray 2160p',
    WebDl720: 'WEB-DL 720p',
    WebDl1080: 'WEB-DL 1080p',
    WebDl2160: 'WEB-DL 2160p',
    WebRip720: 'WEBRip 720p',
    WebRip1080: 'WEBRip 1080p',
    WebRip2160: 'WEBRip 2160p',
    Remux1080: 'Remux 1080p',
    Remux2160: 'Remux 2160p',
    Hdtv720: 'HDTV 720p',
    Hdtv1080: 'HDTV 1080p',
    Hdtv2160: 'HDTV 2160p',
    BluRayDisc: 'Blu-ray (BD25, BD50)',
    DvdDisc: 'DVD (DVD5, DVD9)',
    Sd: 'SD',
    Screener: 'Screener',
    Telecine: 'Telecine',
    Telesync: 'Telesync',
    Cam: 'Cam',
    Workprint: 'Workprint',
    Unknown: '?',
};

export type Quality = keyof typeof QUALITIES;

export interface AllowedQuality {
    quality: Quality;
    minGiB: number | null;
    maxGiB: number | null;
    lastResortGiB: number | null;
}

export interface LanguageTier {
    audio: string[];
    subtitles: string[];
}

export interface QualityProfile {
    qualities: AllowedQuality[];
    languageTiers: LanguageTier[];
    minSeeders: number;
    preferredWords: string[];
    blockedWords: string[];
}

export interface RequestLimit {
    /** Of movies or of seasons. */
    count: number;
    days: number;
}

export interface ServerSettings {
    profile: QualityProfile;
    /** Its sizes are for one episode. */
    seriesProfile: QualityProfile;
    globalLimit: RequestLimit | null;
    globalSeriesLimit: RequestLimit | null;
    retryHours: number;
    /** Of the Discord messages. */
    alertLanguage: string;
    /** For how long nobody can request a denied movie; null means forever. */
    denialDays: number | null;
    /** From how much of the file on a movie can be watched while it still downloads; null means only when it is complete. */
    watchablePercent: number | null;
    /** Discord is told about an episode that is still missing this long after it aired. */
    missingEpisodeDays: number;
    /** See ServerSettings.AddsUnreachablePeer. */
    addsUnreachablePeer: boolean;
}

export type UserLimitMode = 'Global' | 'Custom' | 'Unlimited' | 'Blocked';

export interface UserLimit {
    userId: string;
    mode: UserLimitMode;
    /** Set exactly when the mode is Custom. */
    limit: RequestLimit | null;
}

/** Everything in it has to be sent, also what is null. */
export interface RequestLimits {
    movies: KindLimits;
    series: KindLimits;
}

export interface KindLimits {
    /** Null means unlimited. */
    global: RequestLimit | null;
    /** Those that differ from the global limit. Sent, it changes only the users that are listed. */
    users: UserLimit[];
}

export interface SiteView {
    status: 'Ok' | 'LoginRequired' | 'LayoutChanged';
    /** Null while no user name and password are set. */
    userName: string | null;
}

export interface DiscordView {
    isWebhookSet: boolean;
}

export interface LibraryView {
    status: 'Ok' | 'Missing' | 'DownloadsNotReadable' | 'CannotLink';
    detail: string | null;
    folder?: string | null;
}

export type LibraryFileKind = 'Link' | 'BrokenLink' | 'RealFile' | 'Missing' | 'OutsideLibrary' | 'InLinkedFolder' | 'Folder';

export interface LibraryVersion {
    versionId: string;
    path: string;
    kind: LibraryFileKind;
    sizeBytes: number | null;
    /** As releases are named, also for a cropped picture; 480 stands for anything lower than 720. */
    resolution: 2160 | 1080 | 720 | 480 | null;
    audioLanguages: string[];
    subtitleLanguages: string[];
}

export interface LibraryMovieView {
    itemId: string;
    title: string;
    year: number | null;
    imdbId: string | null;
    tmdbId: number | null;
    versions: LibraryVersion[];
}

export type LibrarySort = 'Title' | 'TitleDescending' | 'Added' | 'Newest' | 'Oldest';

export interface LibraryPage {
    movies: LibraryMovieView[];
    total: number;
}

export interface LibrarySeriesView {
    itemId: string;
    title: string;
    year: number | null;
    imdbId: string | null;
    tvdbId: number | null;
    /** How many have an episode in the library, without the specials. */
    seasons: number;
    /** How many Jellyfin has, specials included. One file with two episodes counts once. */
    episodes: number;
    /** Of all their files. */
    sizeBytes: number;
}

export interface LibrarySeriesPage {
    series: LibrarySeriesView[];
    total: number;
}

export interface LibrarySeasonView {
    /** 0 for specials. */
    number: number;
    episodes: LibraryEpisodeView[];
}

export interface LibraryEpisodeView {
    /** Several for a file with several episodes; empty when Jellyfin could not tell any. */
    numbers: number[];
    title: string | null;
    file: LibraryVersion;
}

export type MediaKind = 'movies' | 'series';

/** Which movie or series is meant. At least one is set. */
export interface MediaKey {
    /** Of TMDB for a movie and of TVDB for a series. */
    id: number | null;
    /** In Jellyfin. */
    itemId: string | null;
}

export interface MediaPage {
    info: {
        id: number | null;
        imdbId: string | null;
        title: string;
        originalTitle: string | null;
        year: number | null;
        overview: string | null;
        /** Of a movie, or usually of an episode. */
        runtimeMinutes: number | null;
        /** A series' are in English. */
        genres: string[];
        posterUrl: string | null;
    };
    /** In Jellyfin. Empty when it is not in the library. */
    items: string[];
    folders: { path: string; obstacle: 'LinkedFolder' | 'SeveralMedia' | 'NoOwnFolder' | null }[];
    files: MediaFile[];
}

export interface MediaFile {
    path: string;
    kind: LibraryFileKind;
    sizeBytes: number | null;
    /** 0 for specials; null for what belongs to no season. */
    season: number | null;
    /** What Jellyfin knows about it; null for other files. */
    video: LibraryVersion | null;
    episodes: number[];
    /** Of the episode. */
    title: string | null;
}

/** In which of TVDB's orders nCore numbers the episodes of a series. Everything else here is in TVDB's default order. */
export interface EpisodeOrderSetting {
    /** The type of one of the orders; null when Hopparr finds it out. */
    choice: string | null;
    /** The type of the order that Hopparr finds; null when nCore could not be asked yet. */
    automatic: string | null;
    /** The default one first. */
    orders: EpisodeOrderView[];
}

export interface EpisodeOrderView {
    /** "default", or TVDB's word such as "dvd". */
    type: string;
    /** What the order is for this series, if TVDB says so. */
    name: string | null;
    /** With the number of episodes that each has. */
    seasons: { number: number; episodes: number }[];
}

export interface MediaDeletionPreview {
    files: string[];
    /** Those that are no links, so deleting them loses them. */
    realVideos: string[];
    torrents: { hash: string; name: string; requiredSeedSeconds: number }[];
    otherLinks: string[];
}

export interface DeletionResult {
    deleted: string[];
    leftBehind: string[];
}

export type ErrorCode =
    'InvalidInput' | 'MovieNotFound' | 'SeriesNotFound' | 'RequestNotFound' | 'ReportNotFound' | 'WrongStatus' | 'SiteLoginRequired' | 'SiteCredentialsMissing'
    | 'SiteLoginRejected' | 'SiteLayoutChanged' | 'DiscordWebhookMissing' | 'LibraryFileUntouchable' | 'LibraryChanged'
    | 'LibraryNotWritable' | 'ServiceUnavailable';

export const get = <T>(path: string, query?: Record<string, string>) => http.get<T>(`Admin/${path}`, query);
/** How many calls may have changed what was loaded before them. */
export let changes = 0;
export const post = <T>(path: string, body?: object) => http.post<T>(`Admin/${path}`, body).finally(() => { changes++; });
/** For a question that has a body. */
export const ask = <T>(path: string, body: object) => http.post<T>(`Admin/${path}`, body);
export const put = <T>(path: string, body: object) => http.put<T>(`Admin/${path}`, body);

/** Answers without a body. */
export const sendDiscordTest = () => ApiClient.fetch(http.request('POST', 'Admin/discord/test'));

/** Each part of the panel sends only what it edits. The rest stays as it is, also what was changed elsewhere since. */
export const saveSettings = (changes: Partial<ServerSettings>) => http.patch<ServerSettings>('Admin/settings', changes);

/** The body can be read only once, so this reads a copy. */
const errorBody = (response: Response) =>
    response.clone().json().catch(() => ({})) as Promise<{ code?: ErrorCode; reason?: RefusalReason }>;

export const errorCode = async (error: unknown) => error instanceof Response ? (await errorBody(error)).code : undefined;

/** Says what went wrong with a call. */
export async function explain(error: unknown) {
    if (!(error instanceof Response)) {
        console.error(error);
        return texts().unexpectedError;
    }
    // The plugin's own answer when the container can't be reached.
    if (error.status === 502) return texts().unavailable;
    const { code, reason } = await errorBody(error);
    if (code) return texts().errors[code];
    if (reason) return texts().refusals[reason];
    // Everything that this container knows says what is missing.
    if (error.status === 404) return texts().containerTooOld;
    return texts().unexpectedError;
}
