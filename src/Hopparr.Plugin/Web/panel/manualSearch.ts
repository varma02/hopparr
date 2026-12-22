import { element } from '../dom';
import { subtitle } from '../movieDialog';
import { type AdminMovie, changes, get } from './api';
import { titleOf } from './deletion';
import { actionButton, latestContent, searchForm, type Section } from './forms';
import { chooseFile } from './importFile';
import type { MovieToFind, View } from './navigation';
import { releaseList } from './releases';
import { texts } from './texts';
import { badge, emptyState, poster } from './ui';

export function manualSearchSection(go: (view: View) => void): Section {
    const results = latestContent();
    const search = searchForm(texts().movieTitle, query => go({ tab: 'search', query: query.trim() }));
    search.input.required = true;
    /** Opening the same again loads nothing, unless something was changed since or it failed. */
    let shown: string | undefined;
    const forgetFailed = <T>(loading: Promise<T>) => loading.catch((error: unknown) => {
        shown = undefined;
        throw error;
    });

    const open = ({ query, movie }: View) => {
        const opened = JSON.stringify([query, movie, changes]);
        if (opened === shown) return;
        shown = opened;
        search.input.value = query ?? movie?.title ?? '';
        if (movie) showReleases(movie);
        else void results.show('', async () => query ? forgetFailed(findMovies(query)) : []);
    };

    const findMovies = async (query: string) => {
        const movies = await get<AdminMovie[]>('movies', { q: query });
        return [movies.length > 0 ? element('div', 'hopparrMovies', ...movies.map(movieCard)) : emptyState(texts().noMovies, 'search_off')];
    };

    const movieCard = (movie: AdminMovie) => {
        const { tmdbId, title, year } = movie;
        const created = element('button', 'hp-card hopparrMovie',
            poster(movie.posterUrl),
            element('span', 'hopparrRowTitle', title),
            element('span', 'hopparrMuted', subtitle(movie)),
            ...movie.isInLibrary ? [badge(texts().alreadyInLibrary, 'success')] : []);
        created.type = 'button';
        created.addEventListener('click', () => go({ tab: 'search', movie: { tmdbId, title, year } }));
        return created;
    };

    const showReleases = (movie: MovieToFind) => {
        const onDownload = () => go({ tab: 'requests' });
        const releases = latestContent();
        const load = () => void releases.show(texts().searchingSite,
            () => forgetFailed(releaseList(movie, otherWords.input.value.trim(), onDownload, load)));
        const otherWords = searchForm(texts().otherWords, load);
        otherWords.input.placeholder = movie.title;
        void results.show('', async () => [
            element('div', 'hopparrTitleRow',
                element('h2', 'hopparrHeading', titleOf(movie)),
                actionButton(texts().fileFromQBittorrent, async () => {
                    if (await chooseFile(movie)) onDownload();
                }, '', 'drive_file_move')),
            otherWords.root,
            releases.root,
        ]);
        load();
    };

    return { root: element('div', 'hopparrStack', search.root, results.root), open };
}
