import type { SeriesResult } from '../api';
import { element, type PosterIcon } from '../dom';
import { subtitle } from '../titles';
import { type AdminMovie, changes, explain, get, type LibraryPage, type LibrarySeriesPage, type LibrarySort, type MediaKey, type MediaKind } from './api';
import { checkbox, isFresh, latestContent, searchForm, sortSelect } from './forms';
import { keptRows, listEnd, place } from './longList';
import { size } from './size';
import { texts } from './texts';
import { emptyState, poster, problemAlert, waiting } from './ui';

/** The container decides how many there are on a page. */
const PAGE_SIZE = 50;

/** Jellyfin lists a removed one until it has looked at its library. */
const HIDDEN_FOR = 5 * 60_000;

/** What a card shows. */
interface Media extends MediaKey {
    imdbId: string | null;
    title: string;
    details: string;
    posterUrl: string | null;
    /** Null for what is not in the library. */
    sizeBytes: number | null;
}

type Found = Media & { isInLibrary: boolean };

/** What the movies and the series differ in. */
interface Kind {
    icon: PosterIcon;
    load(query: Record<string, string>): Promise<{ items: Media[]; total: number }>;
    /** At TMDB or TVDB. */
    find(q: string): Promise<Found[]>;
}

export const ICONS: Record<MediaKind, PosterIcon> = { movies: 'movie', series: 'tv' };

export const itemPoster = (itemId: string, maxHeight: number) => ApiClient.getUrl(`Items/${itemId}/Images/Primary`, { maxHeight: `${maxHeight}` });

const KINDS: Record<MediaKind, Kind> = {
    movies: {
        icon: ICONS.movies,
        load: async query => {
            const { movies, total } = await get<LibraryPage>('library/movies', query);
            return {
                items: movies.map(({ itemId, tmdbId, imdbId, title, year, versions }) => ({
                    id: tmdbId, itemId, imdbId, title, details: `${year ?? ''}`, posterUrl: itemPoster(itemId, 480),
                    sizeBytes: versions.reduce((sum, { sizeBytes }) => sum + (sizeBytes ?? 0), 0),
                })),
                total,
            };
        },
        find: async q => (await get<AdminMovie[]>('movies', { q })).map(movie => ({
            id: movie.tmdbId, itemId: null, imdbId: movie.imdbId, title: movie.title, details: subtitle(movie), posterUrl: movie.posterUrl, sizeBytes: null, isInLibrary: movie.isInLibrary,
        })),
    },
    series: {
        icon: ICONS.series,
        load: async query => {
            const { series, total } = await get<LibrarySeriesPage>('library/series', query);
            return {
                items: series.map(({ itemId, tvdbId, imdbId, title, year, sizeBytes }) => ({
                    id: tvdbId, itemId, imdbId, title, details: `${year ?? ''}`, posterUrl: itemPoster(itemId, 480), sizeBytes,
                })),
                total,
            };
        },
        find: async q => (await get<SeriesResult[]>('series', { q })).map(series => ({
            id: series.tvdbId, itemId: null, imdbId: series.imdbId, title: series.title, details: subtitle(series), posterUrl: series.posterUrl, sizeBytes: null, isInLibrary: series.isInLibrary,
        })),
    },
};

/** What the library has, as posters, and on demand also what TMDB or TVDB finds. */
export function mediaGrid(kind: MediaKind, open: (media: MediaKey) => void) {
    const { icon, load: loadPage, find } = KINDS[kind];
    const results = latestContent();
    const sort = sortSelect<LibrarySort>(texts().librarySorts);
    const everywhere = checkbox(texts().alsoSearch[kind]);
    const search = searchForm(texts().titleOrId, () => show(), sort.root, everywhere.root);
    search.root.classList.add('hp-card');
    sort.select.addEventListener('change', () => show());
    everywhere.input.addEventListener('change', () => {
        if (search.input.value.trim()) show();
    });
    let loadedAfter: number | undefined;
    let loadedAt = 0;
    const removed = new Map<string, number>();
    const isRemoved = ({ itemId }: Media) => itemId !== null && Date.now() - (removed.get(itemId) ?? 0) < HIDDEN_FOR;
    /** The card that was opened last. */
    let opened: HTMLElement | undefined;

    /** From the start, and then page by page as the admin scrolls. */
    const show = () => {
        loadedAfter = changes;
        loadedAt = Date.now();
        window.scrollTo(0, 0);
        const [q, order] = [search.input.value.trim(), sort.value()];
        const load = (page: number) => loadPage({ q, sort: order, start: `${page * PAGE_SIZE}` });
        void results.show('', async signal => {
            const pages = [await load(0)];
            const [mine, others] = [element('div', 'hopparrMovies'), element('div', 'hopparrStack')];
            let found: Found[] = [];
            const end = listEnd(async () => {
                const next = pages.length;
                pages[next] = await load(next);
                draw();
            });
            const content = element('div', 'hopparrStack');
            const keptCardOf = keptRows(({ id, itemId }: Media) => itemId ?? `${id}`, media => card(media, icon, (chosen, from) => {
                opened = from;
                open(chosen);
            }));
            const draw = () => {
                const { total } = pages[0]!;
                const listed = pages.flatMap(({ items }) => items).filter(media => !isRemoved(media));
                // Jellyfin may know it only by another title than the one that was searched for.
                const missed = found.filter(({ id, imdbId, isInLibrary }) => isInLibrary && listed.every(media => media.id !== id && (!imdbId || media.imdbId !== imdbId)));
                const shown = [...listed, ...missed];
                place(mine, shown.map(keptCardOf));
                place(content, [...shown.length > 0 ? [mine, end.root] : [emptyState(q ? texts().noMatch[kind] : texts().noMedia[kind], q ? 'search_off' : icon)], others]);
                end.update(pages.length * PAGE_SIZE < total);
            };
            draw();
            if (q && everywhere.input.checked) {
                const heading = element('h2', 'hopparrHeading', texts().notInLibrary);
                others.replaceChildren(heading, waiting());
                void find(q).then(results => {
                    if (signal.aborted) return;
                    found = results;
                    draw();
                    const missing = found.filter(({ isInLibrary }) => !isInLibrary);
                    others.replaceChildren(heading, missing.length > 0 ? element('div', 'hopparrMovies', ...missing.map(keptCardOf)) : emptyState(texts().nothingFound[kind], 'search_off'));
                }).catch(async error => {
                    if (!signal.aborted) others.replaceChildren(heading, problemAlert(await explain(error)));
                });
            }
            return [content];
        }).then(isLoaded => {
            if (!isLoaded) loadedAfter = undefined;
        });
    };

    return {
        root: element('div', 'hopparrStack', search.root, results.root),
        /** Answers whether it stays as it was left. On the way back it does, unless the panel has changed something. */
        open: (isBack: boolean) => {
            const isKept = loadedAfter === changes && (isBack || isFresh(loadedAt));
            if (!isKept) show();
            else if (isBack) opened?.focus({ preventScroll: true });
            return isKept;
        },
        hide: (itemIds: string[]) => {
            for (const id of itemIds) removed.set(id, Date.now());
        },
    };
}

function card({ id, itemId, title, details, posterUrl, sizeBytes }: Media, icon: PosterIcon, open: (media: MediaKey, from: HTMLElement) => void) {
    const picture = poster(posterUrl, icon);
    if (sizeBytes) picture.append(element('span', 'hopparrPosterSize', size(sizeBytes)));
    const created = element('button', 'hp-card hopparrMovie', picture, element('span', 'hopparrRowTitle', title), element('span', 'hopparrMuted', details));
    created.type = 'button';
    created.addEventListener('click', () => open({ id, itemId }, created));
    return created;
}
