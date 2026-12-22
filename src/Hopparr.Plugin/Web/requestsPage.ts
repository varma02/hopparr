import type { RequestView } from './api';
import { element, poster, progressBar } from './dom';
import { keepUpdated, own, refreshRequests } from './requests';
import { requestStatus } from './requestStatus';
import { text } from './texts';

export const REQUESTS_ROUTE = '#/hopparr';

/** Jellyfin shows its "page not found" page for routes it doesn't know; ours takes its place. */
export function showRequestsPage(fallbackPage: HTMLElement) {
    fallbackPage.dataset.title = text('myRequests');
    fallbackPage.classList.add('hopparrPage');
    const list = element('div', '');
    fallbackPage.append(element('div', 'hopparrRequests padded-left padded-right padded-bottom-page',
        element('h1', '', text('myRequests')),
        list));

    // Kept between draws, so that posters don't reload.
    const posters = new Map<string, Node>();
    const row = (request: RequestView) => {
        if (!posters.has(request.id)) posters.set(request.id, poster(request.posterUrl));
        const details = element('div', 'hopparrRowText',
            element('div', '', `${request.title} (${request.year})`),
            ...requestStatus(request));
        if (request.status === 'Downloading') details.append(progressBar(request.progress ?? 0));
        return element('div', 'listItem listItem-border hopparrRow',
            element('div', 'hopparrRowPoster', posters.get(request.id)!),
            details);
    };
    const draw = () => {
        if (!own) list.replaceChildren(element('p', 'hopparrNote secondary', text('unavailable')));
        else if (own.length === 0) list.replaceChildren(element('p', '', text('noRequests')));
        else list.replaceChildren(...own.map(row));
    };
    // Drawn only after the first answer: until then the list may belong to whoever was logged in before.
    void refreshRequests().then(() => keepUpdated(list, draw));
}
