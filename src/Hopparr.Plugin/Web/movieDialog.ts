import type { MovieResult } from './api';
import { element, poster } from './dom';
import { requestAction } from './requestStatus';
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
            element('div', 'hopparrAction', status, choice))));
    void open(dialog);
}

function link(label: string, address: string) {
    const created = element('a', 'button-link emby-button', label);
    created.href = address;
    created.target = '_blank';
    created.rel = 'noreferrer';
    return created;
}

/** The year, and the original title when it differs. */
export const subtitle = (movie: MovieResult) =>
    movie.originalTitle === movie.title ? `${movie.year}` : `${movie.year} · ${movie.originalTitle}`;
