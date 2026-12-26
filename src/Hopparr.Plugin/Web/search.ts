import { type MovieResult, searchMovies, searchSeries, type SeriesResult } from './api';
import { card } from './card';
import { button, element, isTv } from './dom';
import { openMovieDialog } from './movieDialog';
import { refreshRequests } from './requests';
import { briefStatus, requestAction, spinner } from './requestStatus';
import { openSeries } from './seriesDialog';
import { text } from './texts';
import { subtitle } from './titles';

/** The same delay as Jellyfin's own search. */
const DEBOUNCE = 500;

/** Of movies, and of series. */
const MAX_RESULTS = 16;

/** Listed separately, as Jellyfin lists its own results. */
const KINDS = [
    { title: 'movies', library: 'movies', find: async (query: string) => (await searchMovies(query)).slice(0, MAX_RESULTS).map(movieCard) },
    { title: 'series', library: 'tvshows', find: async (query: string) => (await searchSeries(query)).slice(0, MAX_RESULTS).map(seriesCard) },
] as const;

let section: HTMLElement | undefined;
/** Jellyfin's page around it. */
let page: HTMLElement | undefined;
let timer: number | undefined;
/** The address of the search whose results are shown; undefined when a part of it failed. */
let shown: string | undefined;

export function showSearchSection(searchPage: HTMLElement) {
    page = searchPage;
    section = element('div', 'hopparrSearch');
    searchPage.append(section);
    void refreshRequests();
    void search();
}

/** Runs after typing, and after going back, which also happens each time a dialog closes. */
export function searchIfChanged() {
    if (!section?.isConnected) return;
    clearTimeout(timer);
    timer = window.setTimeout(() => {
        if (currentSearch().address !== shown) void search();
    }, DEBOUNCE);
}

/** The search page keeps its query and library filter in the URL. */
function currentSearch() {
    const parameters = new URLSearchParams(location.hash.split('?')[1]);
    const query = (parameters.get('query') ?? '').trim();
    const library = parameters.get('collectionType');
    return { address: `${library}?${query}`, query, kinds: query ? KINDS.filter(kind => !library || library === kind.library) : [] };
}

async function search() {
    const { address, query, kinds } = currentSearch();
    if (kinds.length === 0) {
        shown = address;
        section!.replaceChildren();
        hideNoMatches(false);
        return;
    }
    const heading = element('h2', 'sectionTitle sectionTitle-cards padded-left padded-right', text('notInLibrary'));
    // Each says at its own place that it is still being searched.
    const lists = kinds.map(({ title }) => element('div', '',
        element('h3', 'hopparrKind secondary padded-left padded-right', text(title)),
        element('div', 'hopparrSearching padded-left padded-right', spinner('searching'))));
    const outcome = element('div', '');
    // A newer search replaces all of this, and what this one still finds is not seen.
    section!.replaceChildren(heading, ...lists, outcome);
    hideNoMatches(true);
    const answers = await Promise.all(kinds.map(async ({ find }, i) => {
        const cards = await find(query).catch(() => undefined);
        if (cards?.length) lists[i]!.lastElementChild!.replaceWith(element('div', `itemsContainer vertical-wrap padded-left padded-right ${isTv() ? 'itemsContainer-tv' : ''}`, ...cards));
        else lists[i]!.remove();
        return cards;
    }));
    heading.classList.toggle('hide', !answers.some(cards => cards?.length));
    if (heading.isConnected) hideNoMatches(answers.some(cards => cards?.length));
    const failures = answers.filter(cards => !cards).length;
    outcome.replaceChildren(...failures ? [
        element('p', 'hopparrNote secondary padded-left padded-right', text(failures === kinds.length ? 'unavailable' : 'partlySearched')),
    ] : []);
    if (address === currentSearch().address) shown = failures ? undefined : address;
}

/** Jellyfin's message that the library has no match: there may be, or are, some to request. */
const hideNoMatches = (isHidden: boolean) => page!.classList.toggle('hopparrFinds', isHidden);

function movieCard(movie: MovieResult) {
    const onOpen = () => openMovieDialog(movie);
    const { status, choice } = requestAction(movie, briefStatus, onOpen);
    status.classList.add('cardText', 'cardTextCentered');
    return card({ title: movie.title, subtitle: subtitle(movie), posterUrl: movie.posterUrl, icon: 'movie', onOpen, overlay: choice, status });
}

/** Its button opens the dialog too: that is where the seasons are chosen. */
function seriesCard(series: SeriesResult) {
    const onOpen = () => void openSeries(series.tvdbId);
    return card({
        title: series.title,
        subtitle: subtitle(series),
        posterUrl: series.posterUrl,
        icon: 'tv',
        onOpen,
        overlay: element('div', 'hopparrChoice', button('button-submit', text('request'), onOpen)),
        status: element('div', 'hopparrStatus cardText cardTextCentered', series.isInLibrary ? text('partlyInLibrary') : ''),
    });
}
