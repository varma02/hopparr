import { findInLibrary, type MovieResult } from './api';
import { element } from './dom';
import { mediaDialog } from './mediaDialog';
import { playableAction, requestAction } from './requestStatus';
import { text } from './texts';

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
    const { status, choice } = requestAction(movie);
    besidePoster.append(element('div', 'hopparrAction',
        status, playableAction(movie, request => void goTo(findInLibrary(request), text('notInYourLibrary'))), choice));
    open();
}

/** The year, and the original title when it differs. */
export const subtitle = ({ title, originalTitle, year }: { title: string; originalTitle: string; year: number | null }) =>
    [year, originalTitle !== title && originalTitle].filter(Boolean).join(' · ');
