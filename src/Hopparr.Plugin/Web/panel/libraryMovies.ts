import { element } from '../dom';
import { titleOf } from '../titles';
import type { LibraryMovieView, LibraryPage, LibraryVersion } from './api';
import { isDeletable, openDeletion } from './deletion';
import { actionButton } from './forms';
import { itemPoster, librarySection, versionBadges, versionDetails } from './library';
import type { View } from './navigation';
import { texts } from './texts';
import { button, poster } from './ui';

/** The movies Jellyfin has, to delete them or to search for other versions. */
export function libraryMoviesSection(go: (view: View) => void) {
    const movieRow = (movie: LibraryMovieView, onDeleted: () => Promise<void>) => {
        const [first, ...others] = movie.versions;
        // The only version needs no line of its own for them.
        const badges = first && others.length === 0 ? versionBadges(first) : [];
        return element('div', 'hp-list-row hopparrLibraryMovie',
            poster(itemPoster(movie.itemId, 240)),
            element('div', 'hopparrRowBody',
                element('div', 'hopparrTitleRow',
                    element('div', 'hopparrTitleBadges', element('div', 'hopparrRowTitle', titleOf(movie)), ...badges),
                    button(texts().find, () => findReleases(movie), '', 'search')),
                ...movie.versions.map(version => versionRow(movie, version, onDeleted))));
    };

    /** Without a TMDB ID the admin has to say which movie it is. */
    const findReleases = ({ itemId, tmdbId, imdbId, title, year }: LibraryMovieView) =>
        go(tmdbId === null ? { tab: 'search', query: imdbId ?? title } : { tab: 'search', movie: { tmdbId, title, year, posterUrl: itemPoster(itemId, 480) } });

    const versionRow = (movie: LibraryMovieView, version: LibraryVersion, onDeleted: () => Promise<void>) => {
        const badges = movie.versions.length > 1 ? versionBadges(version) : [];
        const buttons = isDeletable(version) ? [element('div', 'hopparrButtons',
            actionButton(texts().delete, () => openDeletion(titleOf(movie), { itemId: movie.itemId, versionId: version.versionId },
                () => void onDeleted(), version.kind === 'BrokenLink'), 'hp-btn-ghost hp-error', 'delete'))] : [];
        return element('div', 'hopparrVersion',
            element('div', 'hopparrRowBody',
                ...badges.length > 0 ? [element('div', 'hopparrBadges', ...badges)] : [],
                ...versionDetails(version)),
            ...buttons);
    };

    return librarySection<LibraryMovieView, LibraryPage>({
        path: 'library/movies',
        icon: 'movie',
        itemsOf: page => page.movies,
        noMatch: texts().noLibraryMovies,
        empty: texts().emptyLibrary,
        rowOf: movieRow,
    });
}
