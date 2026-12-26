import {
    createRequest, createSeasonRequests, getQuotas, getRequest, getRequests, getSeasonRequests, getSeries,
    type MovieResult, type RefusalReason, type RequestQuotas, type RequestStatus, type RequestView, type SeasonRequestView, type SeriesView,
} from './api';
import { isTv } from './dom';
import { fill, text } from './texts';
import { seasonTitle } from './titles';

const MOVING: RequestStatus[] = ['Searching', 'Downloading', 'Importing'];
const FAST_POLL = 5_000;
const SLOW_POLL = 60_000;

/** The user's own requests as last polled; undefined when the container did not answer. */
export let own: RequestView[] | undefined;
export let ownSeasons: SeasonRequestView[] | undefined;
/** Undefined when it is not known, as with an older container. */
export let quotas: RequestQuotas | undefined;
let lastPoll = 0;
/** TMDB IDs of the movies whose request is being sent. */
export const sending = new Set<number>();
/** What a view shows requests of, also of other users. */
interface Subject {
    movie?: MovieResult;
    series?: SeriesView;
}
/** What is on screen. */
const views = new Map<Element, Subject & { draw: () => void }>();

/** Draws now, and again after every change for as long as the element stays on the page. */
export function keepUpdated(shown: Element, draw: () => void, subject: Subject = {}) {
    views.set(shown, { ...subject, draw });
    draw();
}

export function redraw() {
    for (const [shown, view] of views) {
        if (shown.isConnected) view.draw();
        else views.delete(shown);
    }
}

const viewsOnScreen = () => [...views].filter(([shown]) => shown.isConnected).map(([, view]) => view);

/** Requests on screen that only other users made: the user's own list doesn't contain those. */
function othersOnScreen() {
    const movies = new Set(viewsOnScreen().map(view => view.movie));
    return [...movies].filter(movie => movie?.request?.isMine === false) as (MovieResult & { request: RequestView })[];
}

const seriesOnScreen = () => viewsOnScreen().flatMap(view => view.series ?? []);

export async function refreshRequests() {
    lastPoll = Date.now();
    const userId = ApiClient.getCurrentUserId()!;
    const refreshOthers = othersOnScreen().map(async movie => {
        movie.request = await getRequest(movie.request.id);
    });
    // With all of its seasons: what can be requested changes too.
    const refreshSeries = seriesOnScreen().map(async series => {
        Object.assign(series, await getSeries(series.series.tvdbId));
    });
    const [movies, seasons, left] = await Promise.all([
        getRequests().catch(() => undefined),
        getSeasonRequests().catch(() => undefined),
        getQuotas().catch(() => undefined),
    ]);
    [own, ownSeasons, quotas] = [movies, seasons, left];
    if (movies) announcePlayable(userId, movies);
    if (seasons) announceEpisodes(userId, seasons);
    // One that fails keeps its last known status.
    await Promise.allSettled([...refreshOthers, ...refreshSeries]);
    redraw();
}

/** Fast while something on screen can move, slow otherwise, never in a hidden tab. */
export function startPolling() {
    setInterval(() => {
        // A TV has enough to do with playing a video.
        if (document.hidden || !window.ApiClient?.getCurrentUserId() || isTv() && document.querySelector('.videoPlayerContainer')) return;
        const isAnythingShown = [...views.keys()].some(shown => shown.isConnected);
        const requests = [
            ...own ?? [],
            ...ownSeasons ?? [],
            ...othersOnScreen().map(movie => movie.request),
            ...seriesOnScreen().flatMap(series => series.seasons.map(season => season.request)),
        ];
        const isMoving = isAnythingShown && requests.some(r => r && MOVING.includes(r.status));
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

/**
 * One toast when a season is complete, and before that one for each batch of new episodes while it airs. What was there when this
 * browser first saw the request is no news. The episodes of a season that is over arrive with it, and are not announced one by one.
 */
function announceEpisodes(userId: string, requests: SeasonRequestView[]) {
    const key = `hopparr-episodes-${userId}`;
    const seen = JSON.parse(localStorage.getItem(key) ?? '{}') as Record<string, { inLibrary: number; isReady: boolean }>;
    localStorage.setItem(key, JSON.stringify(Object.fromEntries(requests.map(request => {
        const before = seen[request.id];
        // More of the batch is on its way.
        if (before && request.status === 'Downloading') return [request.id, before];
        const now = { inLibrary: request.inLibrary, isReady: before?.isReady || request.status === 'Ready' };
        const arrived = before ? now.inLibrary - before.inLibrary : 0;
        const title = seasonTitle(request);
        if (before && now.isReady && !before.isReady) Dashboard.alert(fill(text('isReady'), { title }));
        else if (arrived > 0 && request.aired < request.episodes) {
            Dashboard.alert(fill(text(arrived === 1 ? 'newEpisode' : 'newEpisodes'), { title, count: `${arrived}` }));
        }
        return [request.id, now];
    }))));
}

export async function sendRequest(movie: MovieResult) {
    sending.add(movie.tmdbId);
    redraw();
    try {
        const answer = await createRequest(movie.tmdbId);
        if ('reason' in answer) movie.refusal = answer.reason;
        else movie.request = answer;
    } catch {
        Dashboard.alert(text('unavailable'));
    }
    sending.delete(movie.tmdbId);
    await refreshRequests();
}

/** The series has to be on screen: what becomes of its seasons comes with the refresh. */
export async function sendSeasonRequests(series: SeriesView, seasons: number[]): Promise<RefusalReason | undefined> {
    const answer = await createSeasonRequests(series.series.tvdbId, seasons).catch(() => Dashboard.alert(text('unavailable')));
    await refreshRequests();
    return answer && 'reason' in answer ? answer.reason : undefined;
}
