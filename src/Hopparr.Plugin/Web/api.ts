import { get, post } from './http';

/* Mirrors Hopparr.Contracts, as the container writes it: the plugin passes its answers through unchanged. */

/** Importing is only for movies, and Airing only for seasons: every aired episode is in the library, and more are to come. */
export type RequestStatus =
    'WaitingForApproval' | 'Searching' | 'NotFound' | 'Downloading' | 'Importing' | 'Airing' | 'Ready' | 'Failed' | 'Stopped' | 'Denied';

/** What the requests of movies and of seasons have in common. */
interface AnyRequestView {
    id: string;
    imdbId: string | null;
    title: string;
    posterUrl: string | null;
    status: RequestStatus;
    /** Of everything that is downloading for it, like etaSeconds and isPaused. */
    progress: number | null;
    etaSeconds: number | null;
    createdAt: string;
    /** False when only other users requested it. */
    isMine: boolean;
    denialReason: string | null;
    /** Set while the movie or season can't be requested because this request was denied; forever when "until" is null. */
    block: { until: string | null } | null;
    isPaused: boolean;
}

export interface RequestView extends AnyRequestView {
    tmdbId: number;
    year: number;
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

export interface TrendingMovie {
    movie: MovieResult;
    isInLibrary: boolean;
}

export interface SeasonRequestView extends AnyRequestView {
    tvdbId: number;
    year: number | null;
    season: number;
    /** As far as they are announced, like the next two a count. */
    episodes: number;
    aired: number;
    inLibrary: number;
    nextAirsAt: string | null;
}

export interface SeriesResult {
    tvdbId: number;
    imdbId: string | null;
    title: string;
    originalTitle: string;
    year: number | null;
    overview: string | null;
    posterUrl: string | null;
    /** Some of its episodes are there. */
    isInLibrary: boolean;
}

export interface SeasonView {
    number: number;
    episodes: number;
    aired: number;
    inLibrary: number;
    firstAirsAt: string | null;
    state: 'Requestable' | 'NotAired' | 'InLibrary' | 'Requested' | 'Denied';
    /** Always there when the state is Requested or Denied. */
    request: SeasonRequestView | null;
}

export interface SeriesView {
    series: SeriesResult;
    seasons: SeasonView[];
}

/** An episode that can be watched while it still downloads. */
export interface EpisodeDownload {
    tvdbId: number;
    imdbId: string | null;
    season: number;
    episode: number;
    progress: number;
    isPaused: boolean;
    waitSeconds: number | null;
}

/** What a user can report. */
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
    /** Only for what the scan found of a series. */
    tvdbId: number | null;
}

export interface ReportView {
    id: string;
    item: ReportedItem;
    problem: ReportProblem;
    message: string | null;
    status: ReportStatus;
    createdAt: string;
}

/** How many a user can request without an approval. */
export interface RequestQuota {
    isBlocked: boolean;
    /** Null when there is none, or when the user is blocked. */
    limit: { count: number; days: number } | null;
    left: number;
}

export interface RequestQuotas {
    movies: RequestQuota;
    /** Counted in seasons. */
    series: RequestQuota;
}

export const searchMovies = (q: string) => get<MovieResult[]>('Search', { q });

export const searchSeries = (q: string) => get<SeriesResult[]>('Series', { q });

/** This week's, like the series. An older container does not know it. */
export const getTrendingMovies = () => get<TrendingMovie[]>('Movies/Trending');

export const getTrendingSeries = () => get<SeriesResult[]>('Series/Trending');

export const getMovie = (tmdbId: number) => get<MovieResult>(`Movies/${tmdbId}`);

/** The library's items for a movie. */
export const findInLibrary = ({ tmdbId, imdbId }: Pick<RequestView, 'tmdbId' | 'imdbId'>) =>
    get<string[]>(`Library/${tmdbId}`, imdbId ? { imdbId } : {});

export const getSeries = (tvdbId: number) => get<SeriesView>(`Series/${tvdbId}`);

export const findSeriesInLibrary = ({ tvdbId, imdbId }: Pick<SeriesResult, 'tvdbId' | 'imdbId'>) =>
    get<string[]>(`Library/Series/${tvdbId}`, imdbId ? { imdbId } : {});

export const getRequests = () => get<RequestView[]>('Requests');

export const getSeasonRequests = () => get<SeasonRequestView[]>('Series/Requests');

export const getQuotas = () => get<RequestQuotas>('Quota');

/** Everybody's requests that can be watched while they still download. */
export const getDownloads = () => get<RequestView[]>('Downloads');

/** Everybody's, too. */
export const getEpisodeDownloads = () => get<EpisodeDownload[]>('Series/Downloads');

export const getRequest = (id: string) => get<RequestView>(`Requests/${id}`);

export const createRequest = (tmdbId: number) => post<RequestView>('Requests', { tmdbId }).catch(refusalOf);

export const createSeasonRequests = (tvdbId: number, seasons: number[]) =>
    post<SeasonRequestView[]>(`Series/${tvdbId}/Requests`, { seasons }).catch(refusalOf);

/** ApiClient rejects with the response itself. */
function refusalOf(error: unknown) {
    if (error instanceof Response && error.status === 409) return error.json() as Promise<RequestRefusal>;
    throw error;
}

export const getReports = () => get<ReportView[]>('Reports');

export const createReport = (itemId: string, problem: ReportProblem, message: string) => post<ReportView>('Reports', { itemId, problem, message });
