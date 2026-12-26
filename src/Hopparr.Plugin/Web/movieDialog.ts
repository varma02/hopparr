import { findInLibrary, type MovieResult } from './api';
import { element } from './dom';
import { mediaDialog } from './mediaDialog';
import { quotaReminder } from './quota';
import { playableAction, requestAction } from './requestStatus';
import { text } from './texts';
import { subtitle } from './titles';

export function openMovieDialog(movie: MovieResult) {
    const { besidePoster, open, goTo } = mediaDialog({
        ...movie,
        subtitle: subtitle(movie),
        icon: 'movie',
        links: {
            ...movie.imdbId ? { IMDb: `https://www.imdb.com/title/${movie.imdbId}/` } : {},
            TMDB: `https://www.themoviedb.org/movie/${movie.tmdbId}`,
        },
    });
    const { status, choice, isRequestable } = requestAction(movie);
    besidePoster.append(element('div', 'hopparrAction',
        status, playableAction(movie, request => void goTo(findInLibrary(request), text('notInYourLibrary'))), choice, quotaReminder('movies', isRequestable)));
    open();
}
