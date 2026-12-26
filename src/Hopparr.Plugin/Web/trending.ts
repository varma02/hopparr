import {
    findInLibrary, findSeriesInLibrary, getTrendingMovies, getTrendingSeries, type SeriesResult, type TrendingMovie,
} from './api';
import { card } from './card';
import { button, element } from './dom';
import { showItem } from './mediaDialog';
import { openMovieDialog } from './movieDialog';
import { refreshRequests } from './requests';
import { requestAction, statusLine } from './requestStatus';
import { openSeries } from './seriesDialog';
import { text } from './texts';

/** Set in a browser where the rows were shown the last time. */
const SHOWN = 'hopparr-trending';

/** Where the rows go: after the last section that the first of these finds. */
const PLACES = [
    // KefinTweaks hides Jellyfin's sections, and adds its own where there is something in them.
    '[data-section-id="nextUp"], [data-section-id="continueWatchingAndNextUp"]',
    '[data-section-id^="continue"]',
    '[data-section-id^="my-media"]',
    // Jellyfin's sections are only numbered. "Next Up" and "Continue Watching" follow the same events, but their titles are built differently.
    '.verticalSection:has(> .sectionTitleContainer):has([data-monitor="videoplayback,markplayed"])',
    '.verticalSection:has([data-monitor$="markplayed"])',
];

/** Two rows on the home screen. Jellyfin builds the whole page again each time it is opened, also for another user. */
export function showTrending(homePage: HTMLElement) {
    const sections = homePage.querySelector<HTMLElement>('#homeTab > .sections')!;
    const rows = element('div', 'hopparrTrending');
    // Keeps the place free until the answer is there, so that nothing below moves. Only where an answer is likely:
    // without the container, there would be a gap that closes again.
    if (localStorage.getItem(SHOWN)) rows.append(emptyRow(), emptyRow());
    localStorage.removeItem(SHOWN);

    // The sections are not there yet, and can be replaced or added later.
    const observer = new MutationObserver(() => place(sections, rows));
    observer.observe(sections, { childList: true });
    void trendingRows().then(shown => {
        rows.replaceChildren(...shown);
        if (shown.length > 0) localStorage.setItem(SHOWN, 'true');
    });
}

function place(sections: HTMLElement, rows: HTMLElement) {
    if (sections.childElementCount === 0) return;
    const before = PLACES.map(place => [...sections.querySelectorAll<HTMLElement>(`:scope > :is(${place})`)].at(-1)).find(found => found);
    if (before ? before.nextElementSibling === rows : sections.firstElementChild === rows) return;
    // Jellyfin adds new ones to a row each time it is put into the page.
    for (const buttons of rows.querySelectorAll('.emby-scrollbuttons')) buttons.remove();
    // KefinTweaks sorts its sections by this.
    rows.style.order = before?.style.order ?? '';
    if (before) before.after(rows);
    else sections.prepend(rows);
}

/** Without what fails or is empty: the home screen is complete without it. */
async function trendingRows() {
    const [movies, series] = await Promise.all([getTrendingMovies().catch(() => []), getTrendingSeries().catch(() => [])]);
    // What was polled last can be older than this answer, or belong to whoever was logged in before.
    if (movies.some(({ movie }) => movie.request)) void refreshRequests();
    return [
        ...movies.length > 0 ? [row(text('trendingMovies'), movies.map(movieCard))] : [],
        ...series.length > 0 ? [row(text('trendingSeries'), series.map(seriesCard))] : [],
    ];
}

/** Like Jellyfin's own, whose scripts for the scrolling take care of it. */
function row(title: string, cards: HTMLElement[]) {
    const items = element('div', 'itemsContainer scrollSlider focuscontainer-x', ...cards);
    // Jellyfin calls this for all of these when the home screen is left.
    Object.assign(items, { pause: () => {} });
    const scroller = element('div', 'padded-top-focusscale padded-bottom-focusscale', items);
    scroller.setAttribute('is', 'emby-scroller');
    scroller.dataset.centerfocus = 'true';
    return element('div', 'verticalSection',
        element('div', 'sectionTitleContainer sectionTitleContainer-cards padded-left', element('h2', 'sectionTitle sectionTitle-cards', title)),
        scroller);
}

/** Invisible, and as high as a real one. */
function emptyRow() {
    const blank = '\u00a0';
    const created = row(blank, [trendingCard({
        title: blank, subtitle: blank, posterUrl: null, icon: 'movie', onOpen: () => {}, overlay: element('div', ''), status: element('div', 'hopparrStatus'),
    })]);
    created.classList.add('hopparrReserved');
    return created;
}

function trendingCard(content: Parameters<typeof card>[0], isInLibrary = false) {
    content.status.classList.add('cardText', 'cardTextCentered', 'cardText-secondary');
    const created = card({ ...content, shape: 'overflowPortrait' });
    // Not a check mark, with which Jellyfin says that something has been watched.
    if (isInLibrary) created.querySelector('.cardScalable')!.append(
        element('div', 'cardIndicators', element('div', 'countIndicator indicator', element('span', 'material-icons indicatorIcon video_library'))));
    return created;
}

const inLibrary = () => element('div', 'hopparrStatus', text('InLibrary'));

function movieCard({ movie, isInLibrary }: TrendingMovie) {
    const openDialog = () => openMovieDialog(movie);
    const { status, choice } = isInLibrary
        ? { status: inLibrary(), choice: element('div', '') }
        : requestAction(movie, request => [statusLine(request)], openDialog);
    return trendingCard({
        title: movie.title,
        subtitle: `${movie.year}`,
        posterUrl: movie.posterUrl,
        icon: 'movie',
        onOpen: isInLibrary ? () => void openItem(findInLibrary(movie), openDialog) : openDialog,
        overlay: choice,
        status,
    }, isInLibrary);
}

function seriesCard(series: SeriesResult) {
    const openDialog = () => void openSeries(series.tvdbId);
    return trendingCard({
        title: series.title,
        subtitle: `${series.year ?? ''}`,
        posterUrl: series.posterUrl,
        icon: 'tv',
        onOpen: series.isInLibrary ? () => void openItem(findSeriesInLibrary(series), openDialog) : openDialog,
        overlay: series.isInLibrary ? element('div', '') : element('div', 'hopparrChoice', button('button-submit', text('request'), openDialog)),
        status: series.isInLibrary ? inLibrary() : element('div', 'hopparrStatus'),
    }, series.isInLibrary);
}

/** The container knows the whole library, of which this user may not see everything. */
async function openItem(finding: Promise<string[]>, openDialog: () => void) {
    Dashboard.showLoadingMsg();
    const [itemId] = await finding.catch(() => []);
    Dashboard.hideLoadingMsg();
    if (itemId) showItem(itemId);
    else openDialog();
}
