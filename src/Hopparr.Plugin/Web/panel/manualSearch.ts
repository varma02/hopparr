import { type MovieResult, searchMovies } from '../api';
import { element } from '../dom';
import { subtitle } from '../movieDialog';
import { language } from '../texts';
import { actionButton, latestContent, searchForm, type Section } from './forms';
import { releaseList } from './releases';
import type { MovieToFind } from './requests';
import { texts } from './texts';
import { emptyState, list, poster } from './ui';

export function manualSearchSection(onDownload: () => void): Section & { find(movie: MovieToFind): void } {
    const results = latestContent();
    const search = searchForm(texts().movieTitle, title => void results.show('', async () => {
        const movies = await searchMovies(title, language());
        return [movies.length > 0 ? list(...movies.map(movieRow)) : emptyState(texts().noMovies, 'search_off')];
    }));
    search.input.required = true;

    const movieRow = (movie: MovieResult) => element('div', 'hp-list-row hopparrRequest',
        poster(movie.posterUrl),
        element('div', 'hopparrRowBody',
            element('div', 'hopparrRowTitle', movie.title),
            element('div', 'hopparrMuted', ...subtitle(movie))),
        element('div', 'hopparrButtons', actionButton(texts().showReleases, async () => find(movie), '', 'search')));

    const find = (movie: MovieToFind) => {
        search.input.value = movie.title;
        void results.show(texts().searchingSite, async () => [
            element('h2', 'hopparrHeading', `${movie.title} (${movie.year})`),
            ...await releaseList(`movies/${movie.tmdbId}/releases`, `movies/${movie.tmdbId}/download`, onDownload),
        ]);
    };

    return { root: element('div', 'hopparrStack', search.root, results.root), open: () => undefined, find };
}
