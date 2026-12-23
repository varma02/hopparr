import { searchSeries, type SeriesResult } from '../api';
import { element } from '../dom';
import { subtitle } from '../movieDialog';
import { language, text } from '../texts';
import { type AdminMovie, changes, explain, get } from './api';
import { latestContent, searchForm, type Section } from './forms';
import { movieReleases } from './movieReleases';
import type { SeriesToFind, View } from './navigation';
import type { PageContext } from './releasePage';
import { seriesReleases } from './seriesReleases';
import { texts } from './texts';
import { badge, button, emptyState, poster, problemAlert, waiting } from './ui';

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

    /** Movies and series in one grid. Neither waits for the other. */
    const findMedia = (query: string) => {
        const grid = element('div', 'hopparrMovies');
        const outcome = element('div', 'hopparrStack', waiting());
        track(Promise.allSettled([
            get<AdminMovie[]>('movies', { q: query }).then(movies => grid.prepend(...movies.map(movie => movieCard(movie, query)))),
            searchSeries(query, language()).then(series => grid.append(...series.map(found => seriesCard(found, query)))),
        ]).then(async answers => {
            const failure = answers.find(answer => answer.status === 'rejected');
            if (failure) outcome.replaceChildren(problemAlert(await explain(failure.reason)));
            else outcome.replaceChildren(...grid.hasChildNodes() ? [] : [emptyState(texts().nothingFound, 'search_off')]);
            return !failure;
        }));
        return element('div', 'hopparrStack', grid, outcome);
    };

    const movieCard = (movie: AdminMovie, query: string) => {
        const { tmdbId, title, year, posterUrl } = movie;
        return card(poster(posterUrl), title, subtitle(movie), movie.isInLibrary ? [badge(texts().alreadyInLibrary, 'success')] : [],
            { tab: 'search', query, movie: { tmdbId, title, year, posterUrl } });
    };

    const seriesCard = (series: SeriesResult, query: string) => {
        const { tvdbId, imdbId, title, year, posterUrl } = series;
        return card(poster(posterUrl, 'tv'), title, subtitle(series),
            [badge(texts().seriesMark, 'info'), ...series.isInLibrary ? [badge(text('partlyInLibrary'), 'success')] : []],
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
