import type { MovieResult } from './api';
import { button, element, poster } from './dom';
import { requestAction } from './requestStatus';
import { text } from './texts';

export function openMovieDialog(movie: MovieResult) {
    const { createDialog, open, close } = Dashboard.dialogHelper;
    const dialog = createDialog({ removeOnClose: true, scrollY: true });
    dialog.classList.add('hopparrDialog');
    dialog.append(element('div', 'hopparrDialogContent',
        element('div', 'hopparrDialogPoster', poster(movie.PosterUrl)),
        element('div', 'hopparrDialogText',
            element('h2', '', movie.Title),
            element('div', 'secondary', ...subtitle(movie)),
            element('p', '', movie.Overview || text('noOverview')),
            element('div', 'hopparrDialogButtons',
                requestAction(movie),
                button('button-cancel', text('close'), () => close(dialog))))));
    void open(dialog);
}

/** The year, and the original title when it differs. */
export function subtitle(movie: MovieResult) {
    return movie.OriginalTitle === movie.Title ? [`${movie.Year}`] : [`${movie.Year} · ${movie.OriginalTitle}`];
}
