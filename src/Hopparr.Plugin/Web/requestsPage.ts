import type { RequestView } from './api';
import { element, poster } from './dom';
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
        if (!posters.has(request.Id)) posters.set(request.Id, poster(request.PosterUrl));
        const details = element('div', 'hopparrRowText',
            element('div', '', `${request.Title} (${request.Year})`),
            ...requestStatus(request));
        if (request.Status === 'Downloading') details.append(progressBar(request.Progress ?? 0));
        return element('div', 'listItem listItem-border hopparrRow',
            element('div', 'hopparrRowPoster', posters.get(request.Id)!),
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

function progressBar(progress: number) {
    const bar = element('div', 'itemProgressBarForeground');
    bar.style.width = `${progress * 100}%`;
    return element('div', 'itemProgressBar', bar);
}
