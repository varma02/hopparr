import type { MovieResult, RequestStatus, RequestView } from './api';
import { button, element } from './dom';
import { duration } from './duration';
import { keepUpdated, own, sending, sendRequest } from './requests';
import { text } from './texts';

/** Nothing left to join: the movie is there, or won't come. */
const FINAL: RequestStatus[] = ['Ready', 'Denied'];

/** What became of a movie's request, and the button to request it or to join somebody else's request. */
export function requestAction(movie: MovieResult, onRequest: () => void = () => void sendRequest(movie)) {
    const status = element('div', 'hopparrStatus');
    const choice = element('div', '');
    const action = element('div', 'hopparrAction', status, choice);
    let shownLabel: 'request' | 'meToo' | undefined;
    keepUpdated(action, () => {
        const request = own?.find(r => r.id === movie.request?.id) ?? movie.request;
        const isSending = sending.has(movie.tmdbId);
        if (isSending) status.replaceChildren(element('div', 'hopparrSpinner'), text('sending'));
        else status.replaceChildren(...request ? requestStatus(request) : [], movie.refusal ? text(movie.refusal) : '');

        let label: typeof shownLabel;
        if (isSending || movie.refusal) label = undefined;
        else if (!request) label = 'request';
        else if (!request.isMine && !FINAL.includes(request.status)) label = 'meToo';
        // Replacing an unchanged button would swallow a click or drop the focus.
        if (label === shownLabel) return;
        shownLabel = label;
        choice.replaceChildren(...label ? [button('button-submit', text(label), onRequest)] : []);
    }, movie);
    return action;
}

export function requestStatus(request: RequestView) {
    const status = element('div', '', text(request.status));
    if (request.status !== 'Downloading') return [status];
    const eta = request.etaSeconds === null ? text('calculating') : duration(request.etaSeconds);
    return [status, element('div', 'secondary', `${text('timeLeft')} ${eta}`)];
}
