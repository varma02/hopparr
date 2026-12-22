import type { MovieResult, RequestView } from './api';
import { button, element } from './dom';
import { keepUpdated, own, sending, sendRequest } from './requests';
import { language, text } from './texts';

/** The request button of a movie, or what became of its request. */
export function requestAction(movie: MovieResult, onRequest: () => void = () => void sendRequest(movie)) {
    const action = element('div', 'hopparrAction');
    let drawn = '';
    keepUpdated(action, () => {
        const request = own?.find(r => r.TmdbId === movie.TmdbId) ?? movie.Request;
        const isSending = sending.has(movie.TmdbId);
        // Replacing an unchanged button would swallow a click or drop the focus.
        const state = JSON.stringify([isSending, request]);
        if (state === drawn) return;
        drawn = state;
        if (isSending) {
            action.replaceChildren(element('span', 'hopparrSpinner'), text('sending'));
        } else if (request) {
            action.replaceChildren(...requestStatus(request));
        } else {
            action.replaceChildren(button('button-submit', text('request'), onRequest));
        }
    });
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
