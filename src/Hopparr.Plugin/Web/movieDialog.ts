import type { MovieResult } from './api';
import { button, element, poster } from './dom';
import { requestAction } from './requestStatus';
import { text } from './texts';

export function openMovieDialog(movie: MovieResult) {
    // Closing a dialog goes back to the address it was opened from. KefinTweaks sets the outdated "#/search.html",
    // which Jellyfin would redirect, rebuilding the search page and losing the scroll position.
    history.replaceState(history.state, '', location.href.replace('#/search.html', '#/search'));

    const { createDialog, open, close } = Dashboard.dialogHelper;
    const dialog = createDialog({ removeOnClose: true, scrollY: true });
    dialog.classList.add('hopparrDialog');
    dialog.append(element('div', 'hopparrDialogContent',
        element('div', 'hopparrDialogPoster', poster(movie.posterUrl)),
        element('div', 'hopparrDialogText',
            element('h2', '', movie.title),
            element('div', 'secondary', ...subtitle(movie)),
            element('p', '', movie.overview || text('noOverview')),
            element('div', 'hopparrDialogButtons',
                requestAction(movie),
                button('button-cancel', text('close'), () => close(dialog))))));
    void open(dialog);
}

/** The year, and the original title when it differs. */
export function subtitle(movie: MovieResult) {
    return movie.originalTitle === movie.title ? [`${movie.year}`] : [`${movie.year} · ${movie.originalTitle}`];
}
