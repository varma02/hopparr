import type { RefusalReason, RequestView } from '../api';
import { language } from '../texts';
import { texts } from './texts';

/* Mirrors Hopparr.Contracts/AdminApi.cs, as the container writes it. */

export type FailureReason = 'QBittorrentRefused' | 'TorrentMissing' | 'TorrentBroken' | 'ImportFailed' | 'Unexpected';

export type ImportFailure =
    'ContentMissing' | 'NoVideo' | 'SeveralVideos' | 'RarArchive' | 'DiscFolder' | 'DiscImage' | 'AlreadyInLibrary'
    | 'LinkedFolder' | 'FileSystem';

export interface AdminRequestView {
    request: RequestView;
    requesters: { userName: string }[];
    torrentName: string | null;
    failure: FailureReason | null;
    importFailure: ImportFailure | null;
    failureDetail: string | null;
}

export type RejectionReason =
    'WrongMovie' | 'ExtrasOnly' | 'QualityUnknown' | 'QualityNotAllowed' | 'TooSmall' | 'TooLarge' | 'TooFewSeeders'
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

export interface ServerSettings {
    profile: QualityProfile;
    globalLimit: RequestLimit | null;
    retryHours: number;
}

export type UserLimitMode = 'Global' | 'Custom' | 'Unlimited' | 'Blocked';

export interface UserLimit {
    userId: string;
    mode: UserLimitMode;
    limit: RequestLimit | null;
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
}

export type ErrorCode =
    'InvalidInput' | 'MovieNotFound' | 'RequestNotFound' | 'WrongStatus' | 'SiteLoginRequired' | 'SiteCredentialsMissing'
    | 'SiteLoginRejected' | 'SiteLayoutChanged' | 'DiscordWebhookMissing' | 'ServiceUnavailable';

const request = (type: 'GET' | 'POST' | 'PUT', path: string, body?: object) => ({
    type,
    url: ApiClient.getUrl(`Hopparr/Admin/${path}`, { lang: language() }),
    ...body && { contentType: 'application/json', data: JSON.stringify(body) },
});

export const get = <T>(path: string) => ApiClient.fetch<T>({ ...request('GET', path), dataType: 'json' });
export const post = <T>(path: string, body?: object) => ApiClient.fetch<T>({ ...request('POST', path, body), dataType: 'json' });
export const put = <T>(path: string, body: object) => ApiClient.fetch<T>({ ...request('PUT', path, body), dataType: 'json' });

/** Answers without a body. */
export const sendDiscordTest = () => ApiClient.fetch(request('POST', 'discord/test'));

/** Each part of the panel saves only what it edits, on top of what is stored now. */
export const saveSettings = async (changes: Partial<ServerSettings>) =>
    put<ServerSettings>('settings', { ...await get<ServerSettings>('settings'), ...changes });

/** Says what went wrong with a call. */
export async function explain(error: unknown) {
    if (!(error instanceof Response)) {
        console.error(error);
        return texts().unexpectedError;
    }
    // The plugin's own answer when the container can't be reached.
    if (error.status === 502) return texts().unavailable;
    const { code, reason } = await error.json().catch(() => ({})) as { code?: ErrorCode; reason?: RefusalReason };
    if (code) return texts().errors[code];
    if (reason) return texts().refusals[reason];
    return texts().unexpectedError;
}
