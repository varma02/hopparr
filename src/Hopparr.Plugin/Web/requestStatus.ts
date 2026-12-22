import type { MovieResult, RequestStatus, RequestView } from './api';
import { button, element } from './dom';
import { keepUpdated, own, sending, sendRequest } from './requests';
import { language, text } from './texts';

/** Nothing left to join: the movie is there, or won't come. */
const FINAL: RequestStatus[] = ['Ready', 'Denied'];

/** What became of a movie's request, and the button to request it or to join somebody else's request. */
export function requestAction(movie: MovieResult, onRequest: () => void = () => void sendRequest(movie)) {
    const status = element('div', 'hopparrStatus');
    const choice = element('div', '');
    const action = element('div', 'hopparrAction', status, choice);
    let shownLabel: 'request' | 'meToo' | undefined;
    keepUpdated(action, () => {
        const request = own?.find(r => r.TmdbId === movie.TmdbId) ?? movie.Request;
        const isSending = sending.has(movie.TmdbId);
        if (isSending) status.replaceChildren(element('div', 'hopparrSpinner'), text('sending'));
        else status.replaceChildren(...request ? requestStatus(request) : [], movie.Refusal ? text(movie.Refusal) : '');

        let label: typeof shownLabel;
        if (isSending || movie.Refusal) label = undefined;
        else if (!request) label = 'request';
        else if (!request.IsMine && !FINAL.includes(request.Status)) label = 'meToo';
        // Replacing an unchanged button would swallow a click or drop the focus.
        if (label === shownLabel) return;
        shownLabel = label;
        choice.replaceChildren(...label ? [button('button-submit', text(label), onRequest)] : []);
    }, movie);
    return action;
}

export function requestStatus(request: RequestView) {
    const status = element('div', '', text(request.Status));
    if (request.Status !== 'Downloading') return [status];
    const eta = request.EtaSeconds === undefined ? text('calculating') : duration(request.EtaSeconds);
    return [status, element('div', 'secondary', `${text('timeLeft')} ${eta}`)];
}

function duration(seconds: number) {
    const format = (value: number, unit: 'hour' | 'minute') =>
        new Intl.NumberFormat(language(), { style: 'unit', unit, unitDisplay: 'long' }).format(value);
    const minutes = Math.max(1, Math.ceil(seconds / 60));
    const parts: string[] = [];
    if (minutes >= 60) parts.push(format(Math.floor(minutes / 60), 'hour'));
    if (minutes % 60 > 0) parts.push(format(minutes % 60, 'minute'));
    return parts.join(' ');
}
