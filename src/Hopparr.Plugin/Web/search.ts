import { type MovieResult, searchMovies } from './api';
import { element, poster } from './dom';
import { openMovieDialog, subtitle } from './movieDialog';
import { refreshRequests } from './requests';
import { requestAction } from './requestStatus';
import { language, text } from './texts';

/** The same delay as Jellyfin's own search. */
const DEBOUNCE = 500;

let section: HTMLElement | undefined;
let timer: number | undefined;
/** The query whose results are shown; undefined when the last search failed. */
let shownQuery: string | undefined;

export function showSearchSection(searchPage: HTMLElement) {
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
        if (currentQuery() !== shownQuery) void search();
    }, DEBOUNCE);
}

/** The search page keeps its query and library filter in the URL. */
function currentQuery() {
    const parameters = new URLSearchParams(location.hash.split('?')[1]);
    const library = parameters.get('collectionType') ?? 'movies';
    return library === 'movies' ? (parameters.get('query') ?? '').trim() : '';
}

async function search() {
    const target = section!;
    const query = currentQuery();
    if (!query) {
        shownQuery = query;
        target.replaceChildren();
        return;
    }
    const movies = await searchMovies(query, language()).catch(() => undefined);
    if (query !== currentQuery()) return;
    shownQuery = movies ? query : undefined;
    target.replaceChildren(...movies ? results(movies) : [
        element('p', 'hopparrNote secondary padded-left padded-right', text('unavailable')),
    ]);
}

function results(movies: MovieResult[]) {
    if (movies.length === 0) return [];
    return [
        element('h2', 'sectionTitle sectionTitle-cards padded-left padded-right', text('notInLibrary')),
        element('div', 'itemsContainer vertical-wrap padded-left padded-right', ...movies.map(card)),
    ];
}

function card(movie: MovieResult) {
    const openDetails = () => openMovieDialog(movie);
    const image = element('button', 'cardImageContainer coveredImage cardContent hopparrCardPoster', poster(movie.PosterUrl));
    image.type = 'button';
    image.setAttribute('aria-label', movie.Title);
    image.addEventListener('click', openDetails);
    return element('div', 'card portraitCard hopparrCard',
        element('div', 'cardBox cardBox-bottompadded',
            element('div', 'cardScalable', element('div', 'cardPadder cardPadder-portrait'), image),
            element('div', 'cardText cardTextCentered cardText-first', movie.Title),
            element('div', 'cardText cardTextCentered cardText-secondary', ...subtitle(movie)),
            requestAction(movie, openDetails)));
}
