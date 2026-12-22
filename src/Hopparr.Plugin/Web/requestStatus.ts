import type { MovieResult, RequestStatus, RequestView } from './api';
import { button, element } from './dom';
import { duration } from './duration';
import { keepUpdated, own, sending, sendRequest } from './requests';
import { fill, text } from './texts';

/** Nothing left to join: the movie is there, or won't come. */
const FINAL: RequestStatus[] = ['Ready', 'Denied'];

/** What became of a movie's request, and the button to request it or to join somebody else's request. */
export function requestAction(movie: MovieResult, onRequest: () => void = () => void sendRequest(movie)) {
    const status = element('div', 'hopparrStatus');
    const choice = element('div', 'hopparrChoice');
    let shownLabel: 'request' | 'meToo' | undefined;
    keepUpdated(status, () => {
        const request = own?.find(r => r.id === movie.request?.id) ?? movie.request;
        const isSending = sending.has(movie.tmdbId);
        if (isSending) status.replaceChildren(spinner('sending'));
        else status.replaceChildren(...request ? requestStatus(request) : [], movie.refusal ? text(movie.refusal) : '');

        let label: typeof shownLabel;
        if (isSending || movie.refusal) label = undefined;
        else if (!request || request.status === 'Denied' && !request.block) label = 'request';
        else if (!request.isMine && !FINAL.includes(request.status)) label = 'meToo';
        // Replacing an unchanged button would swallow a click or drop the focus.
        if (label === shownLabel) return;
        shownLabel = label;
        choice.replaceChildren(...label ? [button('button-submit', text(label), onRequest)] : []);
    }, movie);
    return { status, choice };
}

export const spinner = (label: 'sending' | 'searching') =>
    element('div', 'hopparrLoading', element('div', 'hopparrSpinner'), element('div', '', text(label)));

export function requestStatus(request: RequestView) {
    const status = element('div', '', text(request.status));
    if (request.status === 'Denied') {
        return [
            status,
            ...request.denialReason ? [element('div', 'secondary hopparrReason', request.denialReason)] : [],
            ...request.block ? [element('div', 'secondary', blockText(request.block))] : [],
        ];
    }
    if (request.status !== 'Downloading') return [status];
    const time = request.etaSeconds === null ? text('calculating') : duration(request.etaSeconds);
    return [status, element('div', 'secondary', fill(text('timeLeft'), { time }))];
}

export const blockText = ({ until }: NonNullable<RequestView['block']>) => until === null
    ? text('blockedForever')
    : fill(text('blockedUntil'), { date: new Date(until).toLocaleDateString(document.documentElement.lang, { dateStyle: 'long' }) });
