import { type MovieResult, searchMovies } from '../api';
import { element, poster } from '../dom';
import { subtitle } from '../movieDialog';
import { language } from '../texts';
import { explain, get, post, QUALITIES, type ReleaseView } from './api';
import { actionButton, field, input, run, type Section } from './forms';
import { languageName } from './languages';
import type { MovieToFind } from './requests';
import { texts } from './texts';

const GIB = 2 ** 30;

export function manualSearchSection(onDownload: () => void): Section & { find(movie: MovieToFind): void } {
    const results = element('div', '');
    const title = input('search', texts().movieTitle);
    title.required = true;
    const submit = element('button', 'raised button-submit emby-button', texts().find);
    submit.type = 'submit';
    const form = element('form', 'hopparrSearchForm', field(title), submit);

    /** Only the latest answer is shown: the site can take long, and meanwhile the admin may look for something else. */
    let latest = 0;
    const show = async (waitingFor: string, load: () => Promise<Node[]>) => {
        const mine = ++latest;
        results.replaceChildren(element('p', 'hopparrWaiting', element('span', 'hopparrSpinner'), waitingFor));
        const content = await load().catch(async error => [element('p', '', await explain(error))]);
        if (mine === latest) results.replaceChildren(...content);
    };

    form.addEventListener('submit', event => {
        event.preventDefault();
        void show('', async () => {
            const movies = await searchMovies(title.value, language());
            return movies.length > 0 ? movies.map(movieRow) : [element('p', '', texts().noMovies)];
        });
    });

    const movieRow = (movie: MovieResult) => element('div', 'listItem-border hopparrRow',
        element('div', 'hopparrRowPoster', poster(movie.posterUrl)),
        element('div', 'hopparrRowText',
            element('div', '', movie.title),
            element('div', 'secondary', ...subtitle(movie)),
            element('div', 'hopparrButtons', actionButton(texts().showReleases, async () => find(movie)))));

    const find = (movie: MovieToFind) => {
        title.value = movie.title;
        void show(texts().searchingSite, async () => {
            const releases = await get<ReleaseView[]>(`movies/${movie.tmdbId}/releases`);
            const group = (heading: string, members: ReleaseView[]) => members.length === 0 ? [] : [
                element('h3', '', `${heading} (${members.length})`),
                ...members.map(release => releaseRow(movie, release)),
            ];
            return [
                element('h2', 'sectionTitle', `${movie.title} (${movie.year})`),
                ...releases.length === 0 ? [element('p', '', texts().noReleases)] : [],
                ...group(texts().acceptable, releases.filter(release => release.rejections.length === 0)),
                ...group(texts().rejected, releases.filter(release => release.rejections.length > 0)),
            ];
        });
    };

    const releaseRow = (movie: MovieToFind, release: ReleaseView) => {
        const reasons = release.rejections.map(reason => texts().rejections[reason]).join(', ');
        const download = async () => {
            await post(`movies/${movie.tmdbId}/download`, { torrentId: release.torrentId, name: release.name });
            Dashboard.alert(texts().downloadStarted);
            onDownload();
        };
        const downloadButton = actionButton(texts().download, async () => {
            if (!reasons) return download();
            Dashboard.confirm(`${release.name}: ${reasons}`, texts().downloadAnyway, isConfirmed => {
                if (isConfirmed) void run(downloadButton, download);
            });
        }, reasons ? '' : 'button-submit');

        const name = element('a', 'emby-button button-link hopparrReleaseName', release.name);
        name.href = release.detailsUrl;
        name.target = '_blank';
        name.rel = 'noreferrer';
        const size = new Intl.NumberFormat(language(), { maximumFractionDigits: 1 }).format(release.sizeBytes / GIB);
        return element('div', 'listItem-border hopparrRow hopparrRelease',
            element('div', 'hopparrRowText',
                name,
                element('div', '', `${QUALITIES[release.quality]} · ${size} GiB · ${texts().seeders} ${release.seeders}`),
                element('div', 'secondary',
                    `${texts().audio} ${languages(release.audioLanguages)} · ${texts().subtitles} ${languages(release.subtitleLanguages)}`),
                ...reasons ? [element('div', 'hopparrProblem', reasons)] : []),
            downloadButton);
    };

    return { root: element('div', '', form, results), open: () => undefined, find };
}

const languages = (codes: string[]) => codes.map(languageName).join(', ') || texts().unknownLanguages;
