import type { RefusalReason, ReportView, RequestView, SeasonRequestView } from '../api';
import { language } from '../texts';
import { texts } from './texts';

/* Mirrors Hopparr.Contracts/AdminApi.cs and AdminSeries.cs, as the container writes it. */

/** Newest first: all that are open or denied for now, and as many finished ones as were asked for. */
export interface AdminRequests {
    requests: AdminRequestView[];
    /** Whether there are more finished ones. */
    hasMore: boolean;
}

export type FailureReason = 'QBittorrentRefused' | 'TorrentMissing' | 'TorrentBroken' | 'ImportFailed' | 'Unexpected';

export type ImportFailure =
    'ContentMissing' | 'NoVideo' | 'SeveralVideos' | 'RarArchive' | 'DiscFolder' | 'DiscImage' | 'LinkedFolder' | 'FileSystem';

export interface AdminRequestView {
    request: RequestView;
    requesters: { userName: string }[];
    torrentName: string | null;
    failure: FailureReason | null;
    importFailure: ImportFailure | null;
    failureDetail: string | null;
    /** Set once qBittorrent has the torrent. */
    torrentHash: string | null;
    /** Of the whole torrent. Only while downloading. */
    sizeBytes: number | null;
    /** Another version of a movie that is in the library or downloading already. */
    isExtra: boolean;
}

export interface AdminSeasonRequests {
    requests: AdminSeasonRequestView[];
    hasMore: boolean;
}

export interface AdminSeasonRequestView {
    request: SeasonRequestView;
    requesters: { userName: string }[];
    /** Episodes that have aired and are neither in the library nor downloading. */
    missing: number[];
    downloads: SeasonDownload[];
    failure: FailureReason | null;
    importFailure: ImportFailure | null;
    failureDetail: string | null;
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
    report: ReportView;
    reporter: { userName: string };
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
    /** The library's version that was downloaded from this release. */
    copy: LibraryCopy | null;
    isDownloading: boolean;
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
    movies: number;
    days: number;
}

export interface SeasonLimit {
    seasons: number;
    days: number;
}

export interface ServerSettings {
    profile: QualityProfile;
    /** Its sizes are for one episode. */
    seriesProfile: QualityProfile;
    globalLimit: RequestLimit | null;
    globalSeriesLimit: SeasonLimit | null;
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

export interface UserLimit<L extends RequestLimit | SeasonLimit> {
    userId: string;
    mode: UserLimitMode;
    limit: L | null;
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

export interface DeletionPreview {
    /** Null when the library holds the data itself, and always for episodes. */
    linkTarget: string | null;
    files: string[];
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

const request = (type: 'GET' | 'POST' | 'PUT', path: string, body?: object, query?: Record<string, string>) => ({
    type,
    url: ApiClient.getUrl(`Hopparr/Admin/${path}`, { lang: language(), ...query }),
    ...body && { contentType: 'application/json', data: JSON.stringify(body) },
});

export const get = <T>(path: string, query?: Record<string, string>) =>
    ApiClient.fetch<T>({ ...request('GET', path, undefined, query), dataType: 'json' });
/** How many calls may have changed what was loaded before them. */
export let changes = 0;
export const post = <T>(path: string, body?: object) =>
    ApiClient.fetch<T>({ ...request('POST', path, body), dataType: 'json' }).finally(() => { changes++; });
/** For a question that has a body. */
export const ask = <T>(path: string, body: object) => ApiClient.fetch<T>({ ...request('POST', path, body), dataType: 'json' });
export const put = <T>(path: string, body: object) => ApiClient.fetch<T>({ ...request('PUT', path, body), dataType: 'json' });

/** Answers without a body. */
export const sendDiscordTest = () => ApiClient.fetch(request('POST', 'discord/test'));

/** Each part of the panel saves only what it edits, on top of what is stored now. */
export const saveSettings = async (changes: Partial<ServerSettings>) =>
    put<ServerSettings>('settings', { ...await get<ServerSettings>('settings'), ...changes });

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
    return texts().unexpectedError;
}
