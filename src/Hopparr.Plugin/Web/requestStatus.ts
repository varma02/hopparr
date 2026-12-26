import type { MovieResult, RequestStatus, RequestView, SeasonRequestView } from './api';
import { button, element } from './dom';
import { duration } from './duration';
import { keepUpdated, own, sending, sendRequest } from './requests';
import { fill, percent, text } from './texts';

/** Nothing left to join: the movie is there, or won't come. */
const FINAL: RequestStatus[] = ['Ready', 'Denied'];

const currentRequest = (movie: MovieResult) => own?.find(r => r.id === movie.request?.id) ?? movie.request;

export const isPlayable = (request: RequestView) => request.status === 'Ready' || request.isWatchable;

/** What became of a movie's request, and the button to request it or to join somebody else's request. */
export function requestAction(movie: MovieResult, describe = requestStatus, onRequest: () => void = () => void sendRequest(movie)) {
    const status = element('div', 'hopparrStatus');
    const choice = element('div', 'hopparrChoice');
    let shownLabel: 'request' | 'meToo' | undefined;
    keepUpdated(status, () => {
        const request = currentRequest(movie);
        const isSending = sending.has(movie.tmdbId);
        if (isSending) status.replaceChildren(spinner('sending'));
        else status.replaceChildren(...request ? describe(request) : [], movie.refusal ? text(movie.refusal) : '');

        let label: typeof shownLabel;
        if (isSending || movie.refusal) label = undefined;
        else if (!request || request.status === 'Denied' && !request.block) label = 'request';
        else if (!request.isMine && !FINAL.includes(request.status)) label = 'meToo';
        // Replacing an unchanged button would swallow a click or drop the focus.
        if (label === shownLabel) return;
        shownLabel = label;
        choice.replaceChildren(...label ? [button('button-submit', text(label), onRequest)] : []);
    }, { movie });
    return { status, choice, isRequestable: () => shownLabel === 'request' };
}

/** The way to a movie that can be watched, also when it becomes so while this is on screen. */
export function playableAction(movie: MovieResult, onOpen: (request: RequestView) => void) {
    const created = button('button-submit', text('goToMovie'), () => onOpen(currentRequest(movie)!));
    keepUpdated(created, () => {
        const request = currentRequest(movie);
        created.classList.toggle('hide', !request || !isPlayable(request));
    });
    return created;
}

export const spinner = (label: 'sending' | 'searching') =>
    element('div', 'hopparrLoading', element('div', 'hopparrSpinner'), element('div', '', text(label)));

export function requestStatus(request: RequestView) {
    if (request.status !== 'Downloading') return outcome(request);
    const { watching, timeLeft } = downloadTimes(request);
    return [
        statusLine(request),
        ...watching ? [element('div', 'hopparrWatchable', watching)] : [],
        ...request.isWatchable ? watchWarning(request) : [],
        ...timeLeft ? [element('div', 'secondary', timeLeft)] : [],
    ];
}

/** The status and, of a denied request, why it was denied and until when it can't be requested again. */
export function outcome(request: RequestView | SeasonRequestView) {
    const { status, denialReason, block } = request;
    if (status !== 'Denied') return [statusLine(request)];
    return [
        statusLine(request),
        ...denialReason ? [element('div', 'secondary hopparrReason', denialReason)] : [],
        ...block ? [element('div', 'secondary', blockText(block))] : [],
    ];
}

/** Below a poster there is little room: only what matters most about a download. The dialog says the rest. */
export function briefStatus(request: RequestView) {
    if (request.status !== 'Downloading') return requestStatus(request);
    const { watching, timeLeft } = downloadTimes(request);
    const time = watching ?? timeLeft;
    return [statusLine(request), ...time ? [element('div', 'secondary', time)] : []];
}

export const statusLine = ({ status, isPaused, progress }: RequestView | SeasonRequestView) =>
    element('div', '', `${text(isPaused ? 'paused' : status)}${status === 'Downloading' ? ` · ${percent(progress ?? 0)}` : ''}`);

/** When a download can be watched, and the time left of the whole download, unless that says nothing new. */
export function downloadTimes({ isPaused, isWatchable, waitSeconds, etaSeconds }: RequestView) {
    const wait = waitSeconds === null ? undefined : duration(waitSeconds);
    const eta = etaSeconds === null ? undefined : duration(etaSeconds);
    const watching = isWatchable ? text('watchable') : wait && fill(text('watchableIn'), { time: wait });
    const isNew = !watching || eta && (isWatchable || eta !== wait);
    return { watching, timeLeft: isNew && !isPaused ? timeLeft(etaSeconds) : undefined };
}

export const timeLeft = (etaSeconds: number | null) =>
    fill(text('timeLeft'), { time: etaSeconds === null ? text('calculating') : duration(etaSeconds) });

/** Why playing a movie that is still downloading may stop. */
export function watchWarning({ waitSeconds }: Pick<RequestView, 'waitSeconds'>) {
    if (waitSeconds === 0) return [];
    const warning = waitSeconds === null ? text('stalledDownload') : fill(text('slowDownload'), { time: duration(waitSeconds) });
    return [element('div', 'secondary', warning)];
}

export const blockText = ({ until }: NonNullable<RequestView['block']>) => until === null
    ? text('blockedForever')
    : fill(text('blockedUntil'), { date: new Date(until).toLocaleDateString(document.documentElement.lang, { year: 'numeric', month: 'long', day: 'numeric' }) });
