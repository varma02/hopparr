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
}

export interface MovieResult {
    TmdbId: number;
    Title: string;
    OriginalTitle: string;
    Year: number;
    Overview?: string;
    PosterUrl?: string;
    Request?: RequestView;
}

export const searchMovies = (q: string, lang: string) =>
    ApiClient.fetch<MovieResult[]>({ type: 'GET', url: ApiClient.getUrl('Hopparr/Search', { q, lang }), dataType: 'json' });

export const getRequests = () =>
    ApiClient.fetch<RequestView[]>({ type: 'GET', url: ApiClient.getUrl('Hopparr/Requests'), dataType: 'json' });

export const createRequest = (tmdbId: number) =>
    ApiClient.fetch<RequestView>({
        type: 'POST',
        url: ApiClient.getUrl('Hopparr/Requests'),
        dataType: 'json',
        contentType: 'application/json',
        data: JSON.stringify({ TmdbId: tmdbId }),
    });
