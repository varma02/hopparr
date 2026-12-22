import { findInLibrary, type MovieResult, type RequestView } from './api';
import { element, poster } from './dom';
import { playableAction, requestAction } from './requestStatus';
import { text } from './texts';

export function openMovieDialog(movie: MovieResult) {
    // Closing a dialog goes back to the address it was opened from. KefinTweaks sets the outdated "#/search.html",
    // which Jellyfin would redirect, rebuilding the search page and losing the scroll position.
    history.replaceState(history.state, '', location.href.replace('#/search.html', '#/search'));

    const { createDialog, open, close } = Dashboard.dialogHelper;
    const dialog = createDialog({ removeOnClose: true, scrollY: true });
    dialog.classList.add('hopparrDialog');
    const closeButton = element('button', 'hopparrDialogClose', element('span', 'material-icons close'));
    closeButton.type = 'button';
    closeButton.setAttribute('is', 'paper-icon-button-light');
    closeButton.title = closeButton.ariaLabel = text('close');
    closeButton.addEventListener('click', () => close(dialog));

    const goToMovie = async (request: RequestView) => {
        const [itemId] = await findInLibrary(request).catch(() => []);
        if (!itemId) {
            Dashboard.alert(text('notInYourLibrary'));
            return;
        }
        close(dialog);
        // Closing goes one step back in the history, which has to happen before the next step forward.
        await closed;
        showItem(itemId);
    };
    const { status, choice } = requestAction(movie);
    dialog.append(closeButton, element('div', 'hopparrDialogContent',
        element('div', 'hopparrDialogPoster', poster(movie.posterUrl)),
        element('div', 'hopparrDialogText',
            element('h2', '', movie.title),
            element('div', 'secondary', subtitle(movie)),
            element('div', 'hopparrLinks',
                ...movie.imdbId ? [link('IMDb', `https://www.imdb.com/title/${movie.imdbId}/`)] : [],
                link('TMDB', `https://www.themoviedb.org/movie/${movie.tmdbId}`)),
            element('p', '', movie.overview || text('noOverview')),
            element('div', 'hopparrAction', status, playableAction(movie, request => void goToMovie(request)), choice))));
    const closed = open(dialog);
}

export function showItem(itemId: string) {
    location.hash = `#/details?id=${itemId}&serverId=${ApiClient.serverId()}`;
}

function link(label: string, address: string) {
    const created = element('a', 'button-link emby-button', label);
    created.href = address;
    created.target = '_blank';
    created.rel = 'noreferrer';
    return created;
}

/** The year, and the original title when it differs. */
export const subtitle = (movie: Pick<MovieResult, 'title' | 'originalTitle' | 'year'>) =>
    movie.originalTitle === movie.title ? `${movie.year}` : `${movie.year} · ${movie.originalTitle}`;
