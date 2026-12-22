import { type MovieResult, searchMovies } from '../api';
import { element, poster } from '../dom';
import { subtitle } from '../movieDialog';
import { language } from '../texts';
import { actionButton, latestContent, searchForm, type Section } from './forms';
import { releaseList } from './releases';
import type { MovieToFind } from './requests';
import { texts } from './texts';

export function manualSearchSection(onDownload: () => void): Section & { find(movie: MovieToFind): void } {
    const results = latestContent();
    const search = searchForm(texts().movieTitle, title => void results.show('', async () => {
        const movies = await searchMovies(title, language());
        return movies.length > 0 ? movies.map(movieRow) : [element('p', '', texts().noMovies)];
    }));
    search.input.required = true;

    const movieRow = (movie: MovieResult) => element('div', 'listItem-border hopparrRow',
        element('div', 'hopparrRowPoster', poster(movie.posterUrl)),
        element('div', 'hopparrRowText',
            element('div', '', movie.title),
            element('div', 'secondary', ...subtitle(movie)),
            element('div', 'hopparrButtons', actionButton(texts().showReleases, async () => find(movie)))));

    const find = (movie: MovieToFind) => {
        search.input.value = movie.title;
        void results.show(texts().searchingSite, async () => [
            element('h2', 'sectionTitle', `${movie.title} (${movie.year})`),
            ...await releaseList(`movies/${movie.tmdbId}/releases`, `movies/${movie.tmdbId}/download`, onDownload),
        ]);
    };

    return { root: element('div', '', search.root, results.root), open: () => undefined, find };
}
