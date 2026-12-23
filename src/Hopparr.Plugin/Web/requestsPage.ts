import { findInLibrary, getMovie, type RequestView } from './api';
import { element, poster, progressBar } from './dom';
import { openMovieDialog, showItem } from './movieDialog';
import { reportsSection } from './reports';
import { keepUpdated, own, refreshRequests } from './requests';
import { isPlayable, requestStatus } from './requestStatus';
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
        const now = own?.map(request => request.id).join() ?? 'unavailable';
        if (now === shown) return;
        shown = now;
        if (!own) list.replaceChildren(element('p', 'hopparrNote secondary', text('unavailable')));
        else if (own.length === 0) list.replaceChildren(element('p', '', text('noRequests')));
        else {
            list.replaceChildren(...own.map(request => {
                if (!rows.has(request.id)) rows.set(request.id, requestRow(request));
                return rows.get(request.id)!;
            }));
        }
    };
    // Drawn only after the first answer: until then the list may belong to whoever was logged in before.
    void refreshRequests().then(() => keepUpdated(list, draw));
    // Without an answer, the list above says that Hopparr isn't available.
    void reportsSection().then(section => reports.replaceChildren(...section), () => {});
}

function requestRow(first: RequestView) {
    let request = first;
    const status = element('div', '');
    keepUpdated(status, () => {
        request = own?.find(r => r.id === first.id) ?? request;
        status.replaceChildren(
            ...requestStatus(request),
            ...request.status === 'Downloading' ? [progressBar(request.progress ?? 0)] : []);
    });
    const row = element('button', 'listItem listItem-border listItem-button hopparrRow',
        element('div', 'listItemImage', poster(request.posterUrl)),
        element('div', 'listItemBody', element('div', 'hopparrRowTitle', `${request.title} (${request.year})`), status));
    row.type = 'button';
    row.addEventListener('click', () => void openRequest(request));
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
