/* Mirrors Hopparr.Contracts. Jellyfin leaves out properties that are null. */

export type RequestStatus =
    'WaitingForApproval' | 'Searching' | 'NotFound' | 'Downloading' | 'Importing' | 'Ready' | 'Failed' | 'Denied';

export interface RequestView {
    Id: string;
    TmdbId: number;
    Title: string;
    Year: number;
    PosterUrl?: string;
    Status: RequestStatus;
    Progress?: number;
    EtaSeconds?: number;
    /** False when only other users requested it. */
    IsMine: boolean;
}

export type RefusalReason = 'NotReleased' | 'AlreadyInLibrary' | 'UserBlocked';

export interface RequestRefusal {
    Reason: RefusalReason;
}

export interface MovieResult {
    TmdbId: number;
    Title: string;
    OriginalTitle: string;
    Year: number;
    Overview?: string;
    PosterUrl?: string;
    Request?: RequestView;
    /** Set here when a request for it is refused; not part of the search answer. */
    Refusal?: RefusalReason;
}

export const searchMovies = (q: string, lang: string) =>
    ApiClient.fetch<MovieResult[]>({ type: 'GET', url: ApiClient.getUrl('Hopparr/Search', { q, lang }), dataType: 'json' });

export const getRequests = (lang: string) =>
    ApiClient.fetch<RequestView[]>({ type: 'GET', url: ApiClient.getUrl('Hopparr/Requests', { lang }), dataType: 'json' });

export const getRequest = (id: string, lang: string) =>
    ApiClient.fetch<RequestView>({ type: 'GET', url: ApiClient.getUrl(`Hopparr/Requests/${id}`, { lang }), dataType: 'json' });

export const createRequest = (tmdbId: number) =>
    ApiClient.fetch<RequestView | RequestRefusal>({
        type: 'POST',
        url: ApiClient.getUrl('Hopparr/Requests'),
        dataType: 'json',
        contentType: 'application/json',
        data: JSON.stringify({ TmdbId: tmdbId }),
    }).catch((error: unknown) => {
        // ApiClient rejects with the response itself.
        if (error instanceof Response && error.status === 409) return error.json() as Promise<RequestRefusal>;
        throw error;
    });
