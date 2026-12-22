import { element } from '../dom';
import { get, type LibraryMovieView, type LibraryPage, type LibraryVersion } from './api';
import { openDeletion, titleOf } from './deletion';
import { actionButton, latestContent, searchForm, type Section } from './forms';
import { languageNames } from './languages';
import { releaseList, size } from './releases';
import { texts } from './texts';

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
            if (total === 0) return [element('p', '', q ? texts().noLibraryMovies : texts().emptyLibrary)];
            // Deleting the last movie of the last page leaves that page empty.
            if (movies.length === 0) {
                showPage(Math.max(0, start - PAGE_SIZE));
                return [];
            }
            return [...movies.map(movieRow), pager(start, movies.length, total)];
        });
    };

    const pager = (from: number, count: number, total: number) => {
        const turn = (label: string, to: number, isPossible: boolean) => {
            const created = actionButton(label, async () => {
                showPage(to);
                root.scrollIntoView();
            });
            created.disabled = !isPossible;
            return created;
        };
        return element('div', 'hopparrPager',
            turn(texts().previous, from - PAGE_SIZE, from > 0),
            element('span', '', `${from + 1}–${from + count} / ${total}`),
            turn(texts().next, from + PAGE_SIZE, from + count < total));
    };

    const movieRow = (movie: LibraryMovieView) => element('div', 'listItem-border hopparrLibraryMovie',
        element('div', 'hopparrMovieTitle', titleOf(movie)),
        ...movie.versions.map(version => versionRow(movie, version)));

    const versionRow = (movie: LibraryMovieView, version: LibraryVersion) => {
        const facts = [
            ...version.height === null ? [] : [`${version.height}p`],
            ...version.sizeBytes === null ? [] : [size(version.sizeBytes)],
            `${texts().audio} ${languageNames(version.audioLanguages)}`,
            `${texts().subtitles} ${languageNames(version.subtitleLanguages)}`,
        ];
        const buttons = CHANGEABLE.includes(version.kind) ? [element('div', 'hopparrButtons',
            actionButton(texts().replace, async () => showReleases(movie, version)),
            actionButton(texts().delete, () => openDeletion(movie, version, () => showPage(start))))] : [];
        return element('div', 'hopparrVersion',
            element('div', '', facts.join(' · ')),
            element('div', 'secondary', version.path),
            element('div', NOT_PLAYABLE.includes(version.kind) ? 'hopparrProblem' : 'secondary', texts().fileKinds[version.kind]),
            ...buttons);
    };

    const showReleases = (movie: LibraryMovieView, version: LibraryVersion) => {
        const path = `library/movies/${movie.itemId}`;
        const heading = [
            actionButton(texts().backToList, async () => showPage(start)),
            element('h2', 'sectionTitle', `${texts().replace}: ${titleOf(movie)}`),
            element('p', 'secondary', version.path),
            element('p', '', texts().replaceHelp),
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

    const root = element('div', 'hopparrLibrary', search.root, results.root);
    return {
        root,
        open: () => {
            if (!isOpened) showPage(0);
            isOpened = true;
        },
    };
}
