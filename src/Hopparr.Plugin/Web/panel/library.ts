import { element, type PosterIcon } from '../dom';
import { changes, explain, get, type LibrarySort, type LibraryVersion } from './api';
import { latestContent, searchForm, type Section, sortSelect } from './forms';
import { languageFacts } from './languages';
import { keptRows, listEnd, place } from './longList';
import { size } from './size';
import { texts } from './texts';
import { badge, emptyState, fact, list, toast } from './ui';

/** The container decides how many there are on a page. */
const PAGE_SIZE = 50;
const NOT_PLAYABLE: LibraryVersion['kind'][] = ['BrokenLink', 'Missing'];

interface Content<T, P extends { total: number }> {
    path: string;
    icon: PosterIcon;
    itemsOf: (page: P) => T[];
    /** What to say when nothing matches the search, and when there is nothing at all. */
    noMatch: string;
    empty: string;
    /** @param onDeleted Loads again what is shown. */
    rowOf: (item: T, onDeleted: () => Promise<void>) => HTMLElement;
    /** Before the list is loaded from the start. */
    onReload?: () => void;
}

/** The movies or the series that Jellyfin has. */
export function librarySection<T extends { itemId: string }, P extends { total: number }>({ path, icon, itemsOf, noMatch, empty, rowOf, onReload }: Content<T, P>): Section {
    const results = latestContent();
    const sort = sortSelect<LibrarySort>(texts().librarySorts);
    const search = searchForm(texts().titleOrId, () => showItems(), sort.root);
    search.root.classList.add('hp-card');
    sort.select.addEventListener('change', () => showItems());
    let loadedAfter: number | undefined;

    /** From the start, and then page by page as the admin scrolls. */
    const showItems = () => {
        loadedAfter = changes;
        onReload?.();
        window.scrollTo(0, 0);
        const [q, order] = [search.input.value.trim(), sort.value()];
        const load = (page: number) => get<P>(path, { q, sort: order, start: `${page * PAGE_SIZE}` });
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
            const keptRowOf = keptRows((item: T) => item.itemId, item => rowOf(item, refresh));
            const draw = () => {
                const { total } = pages[0]!;
                place(rows, pages.flatMap(page => itemsOf(page).map(keptRowOf)));
                place(content, total > 0 ? [rows, end.root] : [emptyState(q ? noMatch : empty, q ? 'search_off' : icon)]);
                end.update(pages.length * PAGE_SIZE < total);
            };
            draw();
            return [content];
        });
    };

    return {
        root: element('div', 'hopparrStack', search.root, results.root),
        open: () => {
            if (loadedAfter !== changes) showItems();
        },
    };
}

export const itemPoster = (itemId: string, maxHeight: number) => ApiClient.getUrl(`Items/${itemId}/Images/Primary`, { maxHeight: `${maxHeight}` });

export const resolutionBadge = (resolution: NonNullable<LibraryVersion['resolution']>) => badge(resolution === 480 ? 'SD' : `${resolution}p`, 'primary');

export const versionBadges = ({ resolution, sizeBytes }: LibraryVersion) => [
    ...resolution === null ? [] : [resolutionBadge(resolution)],
    ...sizeBytes === null ? [] : [badge(size(sizeBytes))],
];

/** Its languages, what kind of file it is, and where. */
export function versionDetails({ kind, path, audioLanguages, subtitleLanguages }: LibraryVersion) {
    const isPlayable = !NOT_PLAYABLE.includes(kind);
    return [
        element('div', 'hopparrFacts', ...languageFacts(audioLanguages, subtitleLanguages),
            fact(isPlayable ? 'link' : 'error_outline', texts().fileKinds[kind], isPlayable ? '' : 'hopparrProblem')),
        element('div', 'hopparrPath', path),
    ];
}
