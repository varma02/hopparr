import { element } from '../dom';
import { subtitle } from '../movieDialog';
import { type AdminMovie, changes, get } from './api';
import { titleOf } from './deletion';
import { actionButton, latestContent, searchForm, type Section } from './forms';
import { chooseFile } from './importFile';
import type { MovieToFind, View } from './navigation';
import { releaseList } from './releases';
import { texts } from './texts';
import { badge, button, emptyState, poster } from './ui';

export function manualSearchSection(go: (view: View) => void): Section {
    const results = latestContent();
    const search = searchForm(texts().movieTitle, query => go({ tab: 'search', query: query.trim() }));
    search.root.classList.add('hp-card');
    search.input.required = true;
    /** Opening the same again loads nothing, unless something was changed since or it failed. */
    let shown: string | undefined;
    let lastQuery: string | undefined;
    const forgetFailed = async (loading: Promise<boolean>) => {
        if (!await loading) shown = undefined;
    };

    const open = ({ query, movie }: View) => {
        const opened = JSON.stringify([query, movie, changes]);
        if (opened === shown) return;
        shown = opened;
        lastQuery = query ?? lastQuery;
        search.input.value = query ?? '';
        // Two search fields would be confusing.
        search.root.classList.toggle('hide', movie !== undefined);
        if (movie) showReleases(movie);
        else void forgetFailed(results.show('', async () => query ? findMovies(query) : []));
    };

    const findMovies = async (query: string) => {
        const movies = await get<AdminMovie[]>('movies', { q: query });
        return [movies.length > 0
            ? element('div', 'hopparrMovies', ...movies.map(movie => movieCard(movie, query)))
            : emptyState(texts().noMovies, 'search_off')];
    };

    const movieCard = (movie: AdminMovie, query: string) => {
        const { tmdbId, title, year, posterUrl } = movie;
        const created = element('button', 'hp-card hopparrMovie',
            poster(posterUrl),
            element('span', 'hopparrRowTitle', title),
            element('span', 'hopparrMuted', subtitle(movie)),
            ...movie.isInLibrary ? [badge(texts().alreadyInLibrary, 'success')] : []);
        created.type = 'button';
        created.addEventListener('click', () => go({ tab: 'search', query, movie: { tmdbId, title, year, posterUrl } }));
        return created;
    };

    const showReleases = (movie: MovieToFind) => {
        const onDownload = () => go({ tab: 'requests' });
        const load = () => void forgetFailed(releases.load(otherWords.input.value.trim()));
        const releases = releaseList(movie, onDownload, load);
        const otherWords = searchForm(texts().otherWords, load);
        otherWords.input.placeholder = movie.title;
        void results.show('', async () => [
            element('div', 'hopparrMovieHeader',
                poster(movie.posterUrl),
                element('div', 'hopparrMovieName',
                    button(texts().backToMovies, () => go({ tab: 'search', query: lastQuery }), 'hp-btn-ghost', 'arrow_back'),
                    element('h2', 'hopparrHeading', titleOf(movie))),
                otherWords.root,
                actionButton(texts().fileFromQBittorrent, async () => {
                    if (await chooseFile(movie)) onDownload();
                }, '', 'drive_file_move'),
                releases.sort),
            releases.root,
        ]);
        load();
    };

    return { root: element('div', 'hopparrStack', search.root, results.root), open };
}
