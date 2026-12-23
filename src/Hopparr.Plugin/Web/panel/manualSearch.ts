import type { SeriesResult } from '../api';
import { element } from '../dom';
import { subtitle } from '../movieDialog';
import { type AdminMovie, changes, explain, get } from './api';
import { latestContent, searchForm, type Section } from './forms';
import { place } from './longList';
import { movieReleases } from './movieReleases';
import type { SeriesToFind, View } from './navigation';
import type { PageContext } from './releasePage';
import { seriesReleases } from './seriesReleases';
import { texts } from './texts';
import { badge, button, emptyState, poster, problemAlert } from './ui';

interface Titled {
    title: string;
    originalTitle: string;
}

/** What was found of one kind, or that it is still being looked for. */
interface Kind {
    cards: (Titled & { card: HTMLElement })[];
    pending: HTMLElement[];
}

export function manualSearchSection(go: (view: View) => void): Section {
    const results = latestContent();
    const search = searchForm(texts().titleOrId, query => go({ tab: 'search', query: query.trim() }));
    search.root.classList.add('hp-card');
    search.input.required = true;
    /** Opening the same again loads nothing, unless something was changed since or it failed. */
    let shown: string | undefined;
    let lastQuery: string | undefined;
    /** The series on the page, which stays while the admin goes through its seasons. */
    let openSeries: { key: string; show: (season?: number) => void } | undefined;
    const track = (loading: Promise<boolean>) => {
        const tracked = shown;
        void loading.then(isLoaded => {
            if (!isLoaded && shown === tracked) shown = undefined;
        });
    };

    const open = ({ query, movie, series, season }: View) => {
        const opened = JSON.stringify([query, movie, series, season, changes]);
        if (opened === shown) return;
        shown = opened;
        lastQuery = query ?? lastQuery;
        search.input.value = query ?? '';
        // Two search fields would be confusing.
        search.root.classList.toggle('hide', movie !== undefined || series !== undefined);
        if (series) showSeries(series, season, query);
        else {
            openSeries = undefined;
            track(results.show('', async () => movie ? movieReleases(movie, contextOf()) : query ? [findMedia(query)] : []));
        }
    };

    const contextOf = (): PageContext => ({
        back: button(texts().backToSearch, () => go({ tab: 'search', query: lastQuery }), 'hp-btn-ghost', 'arrow_back'),
        onDownload: () => go({ tab: 'requests' }),
        track,
    });

    const showSeries = (series: SeriesToFind, season: number | undefined, query: string | undefined) => {
        const key = JSON.stringify([series, changes]);
        if (openSeries?.key === key) {
            openSeries.show(season);
            return;
        }
        openSeries = undefined;
        track(results.show('', async signal => {
            const page = await seriesReleases(series, season => go({ tab: 'search', query, series, season }), contextOf());
            if (!signal.aborted) {
                openSeries = { key, show: page.show };
                page.show(season);
            }
            return page.content;
        }));
    };

    /** Movies and series in one grid. Neither waits for the other: what comes later goes to its place among the rest. */
    const findMedia = (query: string) => {
        const grid = element('div', 'hopparrMovies');
        const outcome = element('div', 'hopparrStack');
        const movies: Kind = { cards: [], pending: [searchingCard(texts().searchingMovies)] };
        const series: Kind = { cards: [], pending: [searchingCard(texts().searchingSeries)] };
        const draw = () => place(grid, [...movies.pending, ...series.pending, ...bestFirst(query, movies.cards, series.cards).map(({ card }) => card)]);
        draw();
        const load = async <T extends Titled>(kind: Kind, path: string, cardOf: (media: T, query: string) => HTMLElement) => {
            try {
                kind.cards = (await get<T[]>(path, { q: query })).map(media => ({ ...media, card: cardOf(media, query) }));
            } finally {
                kind.pending = [];
                draw();
            }
        };
        track(Promise.allSettled([load(movies, 'movies', movieCard), load(series, 'series', seriesCard)]).then(async answers => {
            const failure = answers.find(answer => answer.status === 'rejected');
            if (failure) outcome.replaceChildren(problemAlert(await explain(failure.reason)));
            else outcome.replaceChildren(...grid.hasChildNodes() ? [] : [emptyState(texts().nothingFound, 'search_off')]);
            return !failure;
        }));
        return element('div', 'hopparrStack', grid, outcome);
    };

    const movieCard = (movie: AdminMovie, query: string) => {
        const { tmdbId, title, year, posterUrl } = movie;
        return card(poster(posterUrl), title, subtitle(movie),
            [badge(texts().movieMark, 'info'), ...movie.isInLibrary ? [badge(texts().alreadyInLibrary, 'success')] : []],
            { tab: 'search', query, movie: { tmdbId, title, year, posterUrl } });
    };

    const seriesCard = (series: SeriesResult, query: string) => {
        const { tvdbId, imdbId, title, year, posterUrl } = series;
        return card(poster(posterUrl, 'tv'), title, subtitle(series),
            [badge(texts().seriesMark, 'info'), ...series.isInLibrary ? [badge(texts().hasEpisodes, 'success')] : []],
            { tab: 'search', query, series: { tvdbId, imdbId, title, year, posterUrl } });
    };

    const card = (picture: Node, title: string, details: string, badges: Node[], view: View) => {
        const created = element('button', 'hp-card hopparrMovie',
            picture,
            element('span', 'hopparrRowTitle', title),
            element('span', 'hopparrMuted', details),
            ...badges.length > 0 ? [element('span', 'hopparrBadges', ...badges)] : []);
        created.type = 'button';
        created.addEventListener('click', () => go(view));
        return created;
    };

    return { root: element('div', 'hopparrStack', search.root, results.root), open };
}

const searchingCard = (label: string) => element('div', 'hp-card hopparrSearchingCard', element('span', 'hp-loading'), label);

/** Both kinds in one list, those whose title fits the query best first. Those that fit equally well take turns, in the order they came. */
function bestFirst<T extends Titled>(query: string, ...kinds: T[][]) {
    const wanted = plain(query);
    const misfit = ({ title, originalTitle }: Titled) => {
        const titles = [plain(title), plain(originalTitle)];
        return titles.includes(wanted) ? 0 : titles.some(title => title.startsWith(wanted)) ? 1 : 2;
    };
    return kinds
        .flatMap(kind => kind.map((media, position) => ({ media, position, misfit: misfit(media) })))
        .sort((a, b) => a.misfit - b.misfit || a.position - b.position)
        .map(({ media }) => media);
}

/** Only its letters and digits, without case and accents. */
const plain = (title: string) => title.normalize('NFD').replace(/[^\p{L}\p{N}]/gu, '').toLowerCase();
