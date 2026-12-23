/* Mirrors Hopparr.Contracts, as the container writes it: the plugin passes its answers through unchanged. */

export type RequestStatus =
    'WaitingForApproval' | 'Searching' | 'NotFound' | 'Downloading' | 'Importing' | 'Ready' | 'Failed' | 'Stopped' | 'Denied';

export interface RequestView {
    id: string;
    tmdbId: number;
    imdbId: string | null;
    title: string;
    year: number;
    posterUrl: string | null;
    status: RequestStatus;
    progress: number | null;
    etaSeconds: number | null;
    createdAt: string;
    /** False when only other users requested it. */
    isMine: boolean;
    denialReason: string | null;
    /** Set while the movie can't be requested because this request was denied; forever when "until" is null. */
    block: { until: string | null } | null;
    isPaused: boolean;
    /** Only while downloading: Jellyfin has the movie already, and its beginning can be played. */
    isWatchable: boolean;
    /** Only while downloading: how much longer to wait, so that playing it doesn't catch up with the download; null when nobody can tell. */
    waitSeconds: number | null;
}

export type RefusalReason = 'NotReleased' | 'AlreadyInLibrary' | 'UserBlocked' | 'Denied';

export interface RequestRefusal {
    reason: RefusalReason;
}

export interface MovieResult {
    tmdbId: number;
    imdbId: string | null;
    title: string;
    originalTitle: string;
    year: number;
    overview: string | null;
    posterUrl: string | null;
    request: RequestView | null;
    /** Set here when a request for it is refused; not part of the search answer. */
    refusal?: RefusalReason;
}

export type ReportProblem = 'Video' | 'Audio' | 'Subtitles' | 'Other';
export type ReportStatus = 'Open' | 'Resolved' | 'Ignored';

/** As it was when it was reported. */
export interface ReportedItem {
    itemId: string;
    /** Of the movie or the series. */
    title: string;
    year: number | null;
    season: number | null;
    episode: number | null;
    episodeTitle: string | null;
    posterItemId: string;
    /** Only for a movie, like imdbId. */
    tmdbId: number | null;
    imdbId: string | null;
}

export interface ReportView {
    id: string;
    item: ReportedItem;
    problem: ReportProblem;
    message: string | null;
    status: ReportStatus;
    createdAt: string;
}

export const searchMovies = (q: string, lang: string) =>
    ApiClient.fetch<MovieResult[]>({ type: 'GET', url: ApiClient.getUrl('Hopparr/Search', { q, lang }), dataType: 'json' });

export const getMovie = (tmdbId: number, lang: string) =>
    ApiClient.fetch<MovieResult>({ type: 'GET', url: ApiClient.getUrl(`Hopparr/Movies/${tmdbId}`, { lang }), dataType: 'json' });

/** The library's items for a movie. */
export const findInLibrary = ({ tmdbId, imdbId }: Pick<RequestView, 'tmdbId' | 'imdbId'>) =>
    ApiClient.fetch<string[]>({ type: 'GET', url: ApiClient.getUrl(`Hopparr/Library/${tmdbId}`, imdbId ? { imdbId } : {}), dataType: 'json' });

export const getRequests = (lang: string) =>
    ApiClient.fetch<RequestView[]>({ type: 'GET', url: ApiClient.getUrl('Hopparr/Requests', { lang }), dataType: 'json' });

/** Everybody's requests that can be watched while they still download. */
export const getDownloads = (lang: string) =>
    ApiClient.fetch<RequestView[]>({ type: 'GET', url: ApiClient.getUrl('Hopparr/Downloads', { lang }), dataType: 'json' });

export const getRequest = (id: string, lang: string) =>
    ApiClient.fetch<RequestView>({ type: 'GET', url: ApiClient.getUrl(`Hopparr/Requests/${id}`, { lang }), dataType: 'json' });

export const createRequest = (tmdbId: number, lang: string) =>
    ApiClient.fetch<RequestView | RequestRefusal>({
        type: 'POST',
        url: ApiClient.getUrl('Hopparr/Requests', { lang }),
        dataType: 'json',
        contentType: 'application/json',
        data: JSON.stringify({ tmdbId }),
    }).catch((error: unknown) => {
        // ApiClient rejects with the response itself.
        if (error instanceof Response && error.status === 409) return error.json() as Promise<RequestRefusal>;
        throw error;
    });

export const getReports = () =>
    ApiClient.fetch<ReportView[]>({ type: 'GET', url: ApiClient.getUrl('Hopparr/Reports'), dataType: 'json' });

export const createReport = (itemId: string, problem: ReportProblem, message: string) =>
    ApiClient.fetch<ReportView>({
        type: 'POST',
        url: ApiClient.getUrl('Hopparr/Reports'),
        dataType: 'json',
        contentType: 'application/json',
        data: JSON.stringify({ itemId, problem, message }),
    });
