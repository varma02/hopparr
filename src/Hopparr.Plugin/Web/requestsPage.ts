import { findInLibrary, findSeriesInLibrary, getMovie, type RequestView, type SeasonRequestView } from './api';
import { element, poster, type PosterIcon, progressBar } from './dom';
import { showItem } from './mediaDialog';
import { openMovieDialog } from './movieDialog';
import { reportsSection } from './reports';
import { keepUpdated, own, ownSeasons, refreshRequests } from './requests';
import { isPlayable, requestStatus } from './requestStatus';
import { seasonStatus } from './seasonStatus';
import { seasonTitle } from './seasonTitle';
import { openSeries } from './seriesDialog';
import { language, text } from './texts';

export const REQUESTS_ROUTE = '#/hopparr';

/** Jellyfin shows its "page not found" page for routes it doesn't know; ours takes its place. */
export function showRequestsPage(fallbackPage: HTMLElement) {
    fallbackPage.dataset.title = text('myRequests');
    fallbackPage.classList.add('hopparrPage');
    const list = element('div', 'itemsContainer vertical-list');
    const reports = element('div', '');
    fallbackPage.append(element('div', 'hopparrRequests padded-left padded-right padded-bottom-page',
        element('h1', '', text('myRequests')),
        list,
        reports));

    // Rows stay while the list is the same, so that posters don't reload and clicks are not swallowed.
    const rows = new Map<string, HTMLElement>();
    let shown: string | undefined;
    const draw = () => {
        const requests = [...own ?? [], ...ownSeasons ?? []].sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt));
        const isComplete = own !== undefined && ownSeasons !== undefined;
        const now = `${isComplete} ${requests.map(request => request.id)}`;
        if (now === shown) return;
        shown = now;
        for (const request of requests) {
            if (!rows.has(request.id)) rows.set(request.id, 'season' in request ? seasonRow(request) : movieRow(request));
        }
        list.replaceChildren(
            ...isComplete ? [] : [element('p', 'hopparrNote secondary', text('unavailable'))],
            ...requests.map(request => rows.get(request.id)!));
        if (isComplete && requests.length === 0) list.replaceChildren(element('p', '', text('noRequests')));
    };
    // Drawn only after the first answer: until then the list may belong to whoever was logged in before.
    void refreshRequests().then(() => keepUpdated(list, draw));
    // Without an answer, the list above says that Hopparr isn't available.
    void reportsSection().then(section => reports.replaceChildren(...section), () => {});
}

const movieRow = (first: RequestView) => requestRow(first, () => own, {
    title: `${first.title} (${first.year})`,
    icon: 'movie',
    describe: requestStatus,
    onOpen: openRequest,
});

const seasonRow = (first: SeasonRequestView) => requestRow(first, () => ownSeasons, {
    title: seasonTitle(first),
    icon: 'tv',
    describe: seasonStatus,
    onOpen: openSeasonRequest,
});

interface RowContent<T> {
    title: string;
    icon: PosterIcon;
    describe: (request: T) => HTMLElement[];
    onOpen: (request: T) => Promise<void>;
}

function requestRow<T extends RequestView | SeasonRequestView>(first: T, all: () => T[] | undefined, { title, icon, describe, onOpen }: RowContent<T>) {
    let request = first;
    const status = element('div', '');
    keepUpdated(status, () => {
        request = all()?.find(r => r.id === first.id) ?? request;
        status.replaceChildren(
            ...describe(request),
            ...request.status === 'Downloading' ? [progressBar(request.progress ?? 0)] : []);
    });
    const row = element('button', 'listItem listItem-border listItem-button hopparrRow',
        element('div', 'listItemImage', poster(request.posterUrl, icon)),
        element('div', 'listItemBody', element('div', 'hopparrRowTitle', title), status));
    row.type = 'button';
    row.addEventListener('click', () => void onOpen(request));
    return row;
}

/** A movie that can be watched opens as Jellyfin opens it. Everything else, also one deleted since, opens our dialog. */
async function openRequest(request: RequestView) {
    Dashboard.showLoadingMsg();
    try {
        const [itemId] = isPlayable(request) ? await findInLibrary(request) : [];
        if (itemId) {
            showItem(itemId);
            return;
        }
        const movie = await getMovie(request.tmdbId, language());
        // The answer lacks a denied request once the movie can be requested again. It is still shown, with the reason.
        openMovieDialog({ ...movie, request: movie.request ?? (request.status === 'Denied' ? request : null) });
    } catch {
        Dashboard.alert(text('unavailable'));
    } finally {
        Dashboard.hideLoadingMsg();
    }
}

/** A series of which something is there opens as Jellyfin opens it, everything else in our dialog. */
async function openSeasonRequest(request: SeasonRequestView) {
    Dashboard.showLoadingMsg();
    const [itemId] = request.inLibrary > 0 ? await findSeriesInLibrary(request).catch(() => []) : [];
    if (itemId) {
        Dashboard.hideLoadingMsg();
        showItem(itemId);
    } else await openSeries(request.tvdbId);
}
