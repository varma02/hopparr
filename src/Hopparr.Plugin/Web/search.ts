import { type MovieResult, searchMovies } from './api';
import { card } from './card';
import { element } from './dom';
import { openMovieDialog, subtitle } from './movieDialog';
import { refreshRequests } from './requests';
import { briefStatus, requestAction, spinner } from './requestStatus';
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
    target.replaceChildren(spinner('searching'));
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
        element('div', 'itemsContainer vertical-wrap padded-left padded-right', ...movies.map(movieCard)),
    ];
}

function movieCard(movie: MovieResult) {
    const onOpen = () => openMovieDialog(movie);
    const { status, choice } = requestAction(movie, briefStatus, onOpen);
    status.classList.add('cardText', 'cardTextCentered');
    return card({ title: movie.title, subtitle: subtitle(movie), posterUrl: movie.posterUrl, onOpen, overlay: choice, status });
}
