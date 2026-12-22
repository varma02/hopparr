import { element } from '../dom';
import { get, type LibraryMovieView, type LibraryPage, type LibraryVersion } from './api';
import { openDeletion, titleOf } from './deletion';
import { actionButton, latestContent, searchForm, type Section } from './forms';
import { fact, languageFacts, releaseList, size } from './releases';
import { texts } from './texts';
import { alert, badge, emptyState, list, poster } from './ui';

/** The container decides how many movies are on a page. */
const PAGE_SIZE = 50;
const CHANGEABLE: LibraryVersion['kind'][] = ['Link', 'BrokenLink', 'RealFile'];
const NOT_PLAYABLE: LibraryVersion['kind'][] = ['BrokenLink', 'Missing'];

/** The movies Jellyfin has, to replace or delete by hand. */
export function librarySection(onDownload: () => void): Section {
    const results = latestContent();
    const search = searchForm(texts().movieTitle, () => showPage(0));
    let isOpened = false;
    let start = 0;

    const showPage = (from: number) => {
        start = from;
        const q = search.input.value.trim();
        void results.show('', async () => {
            const { movies, total } = await get<LibraryPage>('library/movies', { q, start: `${start}` });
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
            element('div', 'hopparrRowTitle', titleOf(movie)),
            ...movie.versions.map(version => versionRow(movie, version))));

    const versionRow = (movie: LibraryMovieView, version: LibraryVersion) => {
        const isPlayable = !NOT_PLAYABLE.includes(version.kind);
        const badges = [
            ...version.height === null ? [] : [badge(`${version.height}p`, 'primary')],
            ...version.sizeBytes === null ? [] : [badge(size(version.sizeBytes))],
        ];
        const buttons = CHANGEABLE.includes(version.kind) ? [element('div', 'hopparrButtons',
            actionButton(texts().replace, async () => showReleases(movie, version), '', 'swap_horiz'),
            actionButton(texts().delete, () => openDeletion(movie, version, () => showPage(start)), 'hp-btn-ghost hp-error', 'delete'))] : [];
        return element('div', 'hopparrVersion',
            element('div', 'hopparrRowBody',
                ...badges.length > 0 ? [element('div', 'hopparrBadges', ...badges)] : [],
                element('div', 'hopparrFacts', ...languageFacts(version.audioLanguages, version.subtitleLanguages),
                    fact(isPlayable ? 'link' : 'error_outline', texts().fileKinds[version.kind], isPlayable ? '' : 'hopparrProblem')),
                element('div', 'hopparrPath', version.path)),
            ...buttons);
    };

    const showReleases = (movie: LibraryMovieView, version: LibraryVersion) => {
        const path = `library/movies/${movie.itemId}`;
        const heading = [
            actionButton(texts().backToList, async () => showPage(start), 'hp-btn-ghost', 'arrow_back'),
            element('h2', 'hopparrHeading', `${texts().replace}: ${titleOf(movie)}`),
            element('p', 'hopparrPath', version.path),
            alert(texts().replaceHelp, 'info', 'info'),
        ];
        const releases = latestContent();
        results.root.replaceChildren(...heading, releases.root);
        root.scrollIntoView();
        void releases.show(texts().searchingSite, () =>
            releaseList(`${path}/releases`, `${path}/versions/${version.versionId}/replace`, () => {
                showPage(start);
                onDownload();
            }));
    };

    const root = element('div', 'hopparrStack hopparrLibrary', search.root, results.root);
    return {
        root,
        open: () => {
            if (!isOpened) showPage(0);
            isOpened = true;
        },
    };
}
