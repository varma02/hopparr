import { element } from '../dom';
import { changes, get, type LibraryMovieView, type LibraryPage, type LibrarySort, type LibraryVersion } from './api';
import { openDeletion, titleOf } from './deletion';
import { actionButton, latestContent, searchForm, type Section, sortSelect } from './forms';
import type { View } from './navigation';
import { fact, languageFacts, size } from './releases';
import { texts } from './texts';
import { badge, button, emptyState, list, poster } from './ui';

/** The container decides how many movies are on a page. */
const PAGE_SIZE = 50;
const CHANGEABLE: LibraryVersion['kind'][] = ['Link', 'BrokenLink', 'RealFile'];
const NOT_PLAYABLE: LibraryVersion['kind'][] = ['BrokenLink', 'Missing'];

/** The movies Jellyfin has, to delete them or to search for other versions. */
export function librarySection(go: (view: View) => void): Section {
    const results = latestContent();
    const sort = sortSelect<LibrarySort>(texts().librarySorts, () => showPage(0));
    const search = searchForm(texts().movieTitle, () => showPage(0), sort.root);
    let loadedAfter: number | undefined;
    let start = 0;

    const showPage = (from: number) => {
        start = from;
        loadedAfter = changes;
        const q = search.input.value.trim();
        void results.show('', async () => {
            const { movies, total } = await get<LibraryPage>('library/movies', { q, sort: sort.value(), start: `${start}` });
            if (total === 0) return [emptyState(q ? texts().noLibraryMovies : texts().emptyLibrary, q ? 'search_off' : 'movie')];
            // Deleting the last movie of the last page leaves that page empty.
            if (movies.length === 0) {
                showPage(Math.max(0, start - PAGE_SIZE));
                return [];
            }
            return [list(...movies.map(movieRow)), pager(start, movies.length, total)];
        });
    };

    const pager = (from: number, count: number, total: number) => {
        const turn = (iconName: string, label: string, to: number, isPossible: boolean) => {
            const created = actionButton(label, async () => {
                showPage(to);
                root.scrollIntoView();
            }, '', iconName);
            created.disabled = !isPossible;
            return created;
        };
        return element('div', 'hopparrPager',
            turn('chevron_left', texts().previous, from - PAGE_SIZE, from > 0),
            element('span', '', `${from + 1}–${from + count} / ${total}`),
            turn('chevron_right', texts().next, from + PAGE_SIZE, from + count < total));
    };

    const movieRow = (movie: LibraryMovieView) => element('div', 'hp-list-row hopparrLibraryMovie',
        poster(ApiClient.getUrl(`Items/${movie.itemId}/Images/Primary`, { maxHeight: '240' })),
        element('div', 'hopparrRowBody',
            element('div', 'hopparrTitleRow',
                element('div', 'hopparrRowTitle', titleOf(movie)),
                button(texts().find, () => findReleases(movie), '', 'search')),
            ...movie.versions.map(version => versionRow(movie, version))));

    /** Without a TMDB ID the admin has to say which movie it is. */
    const findReleases = ({ tmdbId, imdbId, title, year }: LibraryMovieView) =>
        go(tmdbId === null ? { tab: 'search', query: imdbId ?? title } : { tab: 'search', movie: { tmdbId, title, year } });

    const versionRow = (movie: LibraryMovieView, version: LibraryVersion) => {
        const isPlayable = !NOT_PLAYABLE.includes(version.kind);
        const badges = [
            ...version.height === null ? [] : [badge(`${version.height}p`, 'primary')],
            ...version.sizeBytes === null ? [] : [badge(size(version.sizeBytes))],
        ];
        const buttons = CHANGEABLE.includes(version.kind) ? [element('div', 'hopparrButtons',
            actionButton(texts().delete, () => openDeletion(titleOf(movie), { itemId: movie.itemId, versionId: version.versionId },
                () => showPage(start), version.kind === 'BrokenLink'), 'hp-btn-ghost hp-error', 'delete'))] : [];
        return element('div', 'hopparrVersion',
            element('div', 'hopparrRowBody',
                ...badges.length > 0 ? [element('div', 'hopparrBadges', ...badges)] : [],
                element('div', 'hopparrFacts', ...languageFacts(version.audioLanguages, version.subtitleLanguages),
                    fact(isPlayable ? 'link' : 'error_outline', texts().fileKinds[version.kind], isPlayable ? '' : 'hopparrProblem')),
                element('div', 'hopparrPath', version.path)),
            ...buttons);
    };

    const root = element('div', 'hopparrStack hopparrLibrary', search.root, results.root);
    return {
        root,
        open: () => {
            if (loadedAfter !== changes) showPage(start);
        },
    };
}
