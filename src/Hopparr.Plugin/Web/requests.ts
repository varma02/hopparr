import { createRequest, getRequest, getRequests, type MovieResult, type RequestStatus, type RequestView } from './api';
import { fill, language, text } from './texts';

const MOVING: RequestStatus[] = ['Searching', 'Downloading', 'Importing'];
const FAST_POLL = 5_000;
const SLOW_POLL = 60_000;

/** The user's own requests as last polled; undefined when the container did not answer. */
export let own: RequestView[] | undefined;
let lastPoll = 0;
/** TMDB IDs of the movies whose request is being sent. */
export const sending = new Set<number>();
/** What is on screen; the movie is given when the view shows that movie's request. */
const views = new Map<Element, { draw: () => void; movie?: MovieResult }>();

/** Draws now, and again after every change for as long as the element stays on the page. */
export function keepUpdated(shown: Element, draw: () => void, movie?: MovieResult) {
    views.set(shown, { draw, movie });
    draw();
}

function redraw() {
    for (const [shown, view] of views) {
        if (shown.isConnected) view.draw();
        else views.delete(shown);
    }
}

/** Requests on screen that only other users made: the user's own list doesn't contain those. */
function othersOnScreen() {
    const movies = new Set([...views].filter(([shown]) => shown.isConnected).map(([, view]) => view.movie));
    return [...movies].filter(movie => movie?.request?.isMine === false) as (MovieResult & { request: RequestView })[];
}

export async function refreshRequests() {
    lastPoll = Date.now();
    const userId = ApiClient.getCurrentUserId()!;
    const refreshOthers = othersOnScreen().map(async movie => {
        movie.request = await getRequest(movie.request.id, language());
    });
    try {
        own = await getRequests(language());
        announcePlayable(userId, own);
    } catch {
        own = undefined;
    }
    // One that fails keeps its last known status.
    await Promise.allSettled(refreshOthers);
    redraw();
}

/** Fast while something on screen can move, slow otherwise, never in a hidden tab. */
export function startPolling() {
    setInterval(() => {
        if (document.hidden || !window.ApiClient?.getCurrentUserId()) return;
        const isAnythingShown = [...views.keys()].some(shown => shown.isConnected);
        const requests = [...own ?? [], ...othersOnScreen().map(movie => movie.request)];
        const isMoving = isAnythingShown && requests.some(r => MOVING.includes(r.status));
        if (isMoving || Date.now() - lastPoll >= SLOW_POLL) void refreshRequests();
    }, FAST_POLL);
}

/** One toast for each request, when this browser first sees that it can be watched to its end. */
function announcePlayable(userId: string, requests: RequestView[]) {
    const key = `hopparr-ready-${userId}`;
    const stored = localStorage.getItem(key);
    const announced = JSON.parse(stored ?? '[]') as string[];
    const playable = requests.filter(r => !announced.includes(r.id) && (r.status === 'Ready' || r.isWatchable && r.waitSeconds === 0));
    if (stored) {
        for (const r of playable) Dashboard.alert(fill(text(r.isWatchable ? 'isWatchable' : 'isReady'), { title: r.title }));
    }
    const isListed = (id: string) => requests.some(r => r.id === id);
    localStorage.setItem(key, JSON.stringify([...announced.filter(isListed), ...playable.map(r => r.id)]));
}

export async function sendRequest(movie: MovieResult) {
    sending.add(movie.tmdbId);
    redraw();
    try {
        const answer = await createRequest(movie.tmdbId, language());
        if ('reason' in answer) movie.refusal = answer.reason;
        else movie.request = answer;
    } catch {
        Dashboard.alert(text('unavailable'));
    }
    sending.delete(movie.tmdbId);
    await refreshRequests();
}
