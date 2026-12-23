import { element } from '../dom';
import { language } from '../texts';
import { get, post, QUALITIES, type ReleaseView } from './api';
import { openDeletion, titleOf } from './deletion';
import { actionButton, latestContent, sortSelect } from './forms';
import { languageNames } from './languages';
import type { MovieToFind } from './navigation';
import { type Texts, texts } from './texts';
import { badge, confirmed, emptyState, icon, list, toast } from './ui';

const GIB = 2 ** 30;

export const size = (bytes: number) => `${new Intl.NumberFormat(language(), { maximumFractionDigits: 1 }).format(bytes / GIB)} GiB`;

/** One line about a movie or a file, with its icon in front. */
export const fact = (iconName: string, text: string, className = '') => element('div', `hopparrFact ${className}`, icon(iconName), element('span', '', text));

export const languageFacts = (audio: string[], subtitles: string[], isAudioGuessed = false) => [
    fact('volume_up', `${texts().audio} ${languageNames(audio)}${isAudioGuessed && audio.length > 0 ? ` ${texts().guessed}` : ''}`),
    fact('subtitles', `${texts().subtitles} ${languageNames(subtitles)}`),
];

type Sort = keyof Texts['releaseSorts'];

/** The container sends the best first. */
const ORDERS: Record<Sort, (a: ReleaseView, b: ReleaseView) => number> = {
    Best: () => 0,
    Seeders: (a, b) => b.seeders - a.seeders,
    Newest: (a, b) => Date.parse(b.uploadedAt) - Date.parse(a.uploadedAt),
    Smallest: (a, b) => a.sizeBytes - b.sizeBytes,
    Largest: (a, b) => b.sizeBytes - a.sizeBytes,
};

/**
 * Every release of a movie, each with what can be done with it. The choice of their order is for the movie's header; it works
 * once there is something to sort.
 */
export function releaseList(movie: MovieToFind, onDownload: () => void, onRemoved: () => void) {
    const results = latestContent();
    const sort = sortSelect<Sort>(texts().releaseSorts);

    /** @param otherWords To search for instead of the movie, if any. */
    const load = (otherWords: string) => {
        sort.select.disabled = true;
        return results.show(texts().searchingSite, async signal => {
            const releases = await get<ReleaseView[]>(`movies/${movie.tmdbId}/releases`, otherWords ? { q: otherWords } : {});
            if (signal.aborted) return [];
            if (releases.length === 0) return [emptyState(otherWords ? texts().noOtherReleases : texts().noReleases, 'search_off')];
            const rows = new Map(releases.map(release => [release, releaseRow(movie, release, onDownload, onRemoved)]));

            const group = (heading: string, members: ReleaseView[]) => members.length === 0 ? [] : [
                element('h3', 'hopparrHeading', `${heading} (${members.length})`),
                list(...members.map(release => rows.get(release)!)),
            ];
            const groups = element('div', 'hopparrStack');
            const show = () => {
                const sorted = releases.toSorted(ORDERS[sort.value()]);
                groups.replaceChildren(
                    ...group(texts().acceptable, sorted.filter(release => release.rejections.length === 0)),
                    ...group(texts().rejected, sorted.filter(release => release.rejections.length > 0)));
            };
            sort.select.addEventListener('change', show, { signal });
            sort.select.disabled = false;
            show();
            return [groups];
        });
    };
    return { root: results.root, sort: sort.root, load };
}

function releaseRow(movie: MovieToFind, release: ReleaseView, onDownload: () => void, onRemoved: () => void) {
    const { copy, isDownloading } = release;
    const reasons = release.rejections.map(reason => texts().rejections[reason]).join(', ');
    const download = async () => {
        if (reasons && !await confirmed(texts().downloadAnyway, `${release.name}: ${reasons}`, texts().download, 'primary')) return;
        await post(`movies/${movie.tmdbId}/download`, { torrentId: release.torrentId, name: release.name });
        toast(texts().downloadStarted);
        onDownload();
    };
    const action = copy
        ? actionButton(texts().remove, () => openDeletion(titleOf(movie), copy, onRemoved), 'hp-btn-ghost hp-error', 'delete')
        : actionButton(texts().download, download, reasons ? '' : 'hp-btn-primary', 'download');
    action.disabled = isDownloading;

    const name = element('a', 'hopparrReleaseName', release.name);
    name.href = release.detailsUrl;
    name.target = '_blank';
    name.rel = 'noreferrer';
    const uploadedAt = new Date(release.uploadedAt).toLocaleDateString(language(), { dateStyle: 'medium' });
    return element('div', `hp-list-row hopparrRelease ${copy || isDownloading ? 'hopparrOwned' : ''}`,
        element('div', 'hopparrRowBody',
            name,
            element('div', 'hopparrBadges',
                ...copy ? [badge(texts().alreadyInLibrary, 'success')] : [],
                ...isDownloading ? [badge(texts().statuses.Downloading, 'info')] : [],
                badge(QUALITIES[release.quality], 'primary'), badge(size(release.sizeBytes)), badge(`${texts().seeders} ${release.seeders}`),
                badge(`${texts().uploaded} ${uploadedAt}`)),
            element('div', 'hopparrFacts', ...languageFacts(release.audioLanguages, release.subtitleLanguages, release.isAudioGuessed))),
        element('div', 'hopparrReleaseAction', action, ...reasons ? [fact('block', reasons, 'hopparrProblem')] : []));
}
