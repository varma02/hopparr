import { element } from '../dom';
import { changes, explain, get, type LibraryMovieView, type LibraryPage, type LibrarySort, type LibraryVersion } from './api';
import { openDeletion, titleOf } from './deletion';
import { actionButton, latestContent, searchForm, type Section, sortSelect } from './forms';
import { keptRows, listEnd, place } from './longList';
import type { View } from './navigation';
import { fact, languageFacts, size } from './releases';
import { texts } from './texts';
import { badge, button, emptyState, list, poster, toast } from './ui';

/** The container decides how many movies are on a page. */
const PAGE_SIZE = 50;
const CHANGEABLE: LibraryVersion['kind'][] = ['Link', 'BrokenLink', 'RealFile'];
const NOT_PLAYABLE: LibraryVersion['kind'][] = ['BrokenLink', 'Missing'];

/** The movies Jellyfin has, to delete them or to search for other versions. */
export function librarySection(go: (view: View) => void): Section {
    const results = latestContent();
    const sort = sortSelect<LibrarySort>(texts().librarySorts);
    const search = searchForm(texts().movieTitle, () => showMovies(), sort.root);
    search.root.classList.add('hp-card');
    sort.select.addEventListener('change', () => showMovies());
    let loadedAfter: number | undefined;

    /** From the start, and then page by page as the admin scrolls. */
    const showMovies = () => {
        loadedAfter = changes;
        window.scrollTo(0, 0);
        const [q, order] = [search.input.value.trim(), sort.value()];
        const load = (page: number) => get<LibraryPage>('library/movies', { q, sort: order, start: `${page * PAGE_SIZE}` });
        void results.show('', async () => {
            const pages = [await load(0)];
            const rows = list();
            const end = listEnd(async () => {
                const next = pages.length;
                pages[next] = await load(next);
                draw();
            });
            const content = element('div', 'hopparrStack');
            const refresh = async () => {
                const now = changes;
                try {
                    (await Promise.all(pages.map((_, page) => load(page)))).forEach((loaded, page) => { pages[page] = loaded; });
                    loadedAfter = now;
                    draw();
                } catch (error) {
                    toast(await explain(error), 'error');
                }
            };
            const rowOf = keptRows((movie: LibraryMovieView) => movie.itemId, movie => movieRow(movie, refresh));
            const draw = () => {
                const { total } = pages[0]!;
                place(rows, pages.flatMap(({ movies }) => movies.map(rowOf)));
                place(content, total > 0 ? [rows, end.root] : [emptyState(q ? texts().noLibraryMovies : texts().emptyLibrary, q ? 'search_off' : 'movie')]);
                end.update(pages.length * PAGE_SIZE < total);
            };
            draw();
            return [content];
        });
    };

    const movieRow = (movie: LibraryMovieView, onDeleted: () => Promise<void>) => {
        const [first, ...others] = movie.versions;
        // The only version needs no line of its own for them.
        const badges = first && others.length === 0 ? versionBadges(first) : [];
        return element('div', 'hp-list-row hopparrLibraryMovie',
            poster(posterOf(movie, 240)),
            element('div', 'hopparrRowBody',
                element('div', 'hopparrTitleRow',
                    element('div', 'hopparrTitleBadges', element('div', 'hopparrRowTitle', titleOf(movie)), ...badges),
                    button(texts().find, () => findReleases(movie), '', 'search')),
                ...movie.versions.map(version => versionRow(movie, version, onDeleted))));
    };

    const posterOf = ({ itemId }: LibraryMovieView, maxHeight: number) => ApiClient.getUrl(`Items/${itemId}/Images/Primary`, { maxHeight: `${maxHeight}` });

    /** Without a TMDB ID the admin has to say which movie it is. */
    const findReleases = (movie: LibraryMovieView) => {
        const { tmdbId, imdbId, title, year } = movie;
        go(tmdbId === null ? { tab: 'search', query: imdbId ?? title } : { tab: 'search', movie: { tmdbId, title, year, posterUrl: posterOf(movie, 480) } });
    };

    const versionRow = (movie: LibraryMovieView, version: LibraryVersion, onDeleted: () => Promise<void>) => {
        const isPlayable = !NOT_PLAYABLE.includes(version.kind);
        const badges = movie.versions.length > 1 ? versionBadges(version) : [];
        const buttons = CHANGEABLE.includes(version.kind) ? [element('div', 'hopparrButtons',
            actionButton(texts().delete, () => openDeletion(titleOf(movie), { itemId: movie.itemId, versionId: version.versionId },
                () => void onDeleted(), version.kind === 'BrokenLink'), 'hp-btn-ghost hp-error', 'delete'))] : [];
        return element('div', 'hopparrVersion',
            element('div', 'hopparrRowBody',
                ...badges.length > 0 ? [element('div', 'hopparrBadges', ...badges)] : [],
                element('div', 'hopparrFacts', ...languageFacts(version.audioLanguages, version.subtitleLanguages),
                    fact(isPlayable ? 'link' : 'error_outline', texts().fileKinds[version.kind], isPlayable ? '' : 'hopparrProblem')),
                element('div', 'hopparrPath', version.path)),
            ...buttons);
    };

    return {
        root: element('div', 'hopparrStack', search.root, results.root),
        open: () => {
            if (loadedAfter !== changes) showMovies();
        },
    };
}

const versionBadges = ({ resolution, sizeBytes }: LibraryVersion) => [
    ...resolution === null ? [] : [badge(resolution === 480 ? 'SD' : `${resolution}p`, 'primary')],
    ...sizeBytes === null ? [] : [badge(size(sizeBytes))],
];
