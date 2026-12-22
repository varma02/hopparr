import { type MovieResult, searchMovies } from '../api';
import { element } from '../dom';
import { subtitle } from '../movieDialog';
import { language } from '../texts';
import type { LibraryMovieView, LibraryVersion } from './api';
import { titleOf } from './deletion';
import { actionButton, latestContent, searchForm, type Section } from './forms';
import { releaseList } from './releases';
import type { MovieToFind } from './requests';
import { texts } from './texts';
import { alert, button, emptyState, list, poster } from './ui';

interface ManualSearch extends Section {
    /** Shows the releases of this movie. */
    find(movie: MovieToFind): void;
    /** Shows the releases that could take the place of this library file. */
    replace(movie: LibraryMovieView, version: LibraryVersion): void;
}

export function manualSearchSection(onDownload: () => void, backToLibrary: () => void): ManualSearch {
    const results = latestContent();
    const search = searchForm(title => void results.show('', async () => {
        const movies = await searchMovies(title, language());
        return [movies.length > 0 ? list(...movies.map(movieRow)) : emptyState(texts().noMovies, 'search_off')];
    }));
    search.input.required = true;

    const movieRow = (movie: MovieResult) => element('div', 'hp-list-row hopparrRequest',
        poster(movie.posterUrl),
        element('div', 'hopparrRowBody',
            element('div', 'hopparrRowTitle', movie.title),
            element('div', 'hopparrMuted', subtitle(movie))),
        element('div', 'hopparrButtons', actionButton(texts().showReleases, async () => find(movie), '', 'search')));

    const showReleases = (title: string, releasesPath: string, downloadPath: string, ...heading: Node[]) => {
        search.input.value = title;
        const releases = latestContent();
        void results.show('', async () => [...heading, releases.root]);
        void releases.show(texts().searchingSite, () => releaseList(releasesPath, downloadPath, onDownload));
    };

    const find = (movie: MovieToFind) => showReleases(movie.title, `movies/${movie.tmdbId}/releases`, `movies/${movie.tmdbId}/download`,
        element('h2', 'hopparrHeading', `${movie.title} (${movie.year})`));

    const replace = (movie: LibraryMovieView, version: LibraryVersion) => {
        const path = `library/movies/${movie.itemId}`;
        showReleases(movie.title, `${path}/releases`, `${path}/versions/${version.versionId}/replace`,
            button(texts().backToList, backToLibrary, 'hp-btn-ghost', 'arrow_back'),
            element('h2', 'hopparrHeading', `${texts().replace}: ${titleOf(movie)}`),
            element('p', 'hopparrPath', version.path),
            alert(texts().replaceHelp, 'info', 'info'));
    };

    return { root: element('div', 'hopparrStack', search.root, results.root), open: () => undefined, find, replace };
}
