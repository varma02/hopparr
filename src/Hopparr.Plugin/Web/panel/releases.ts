import { element } from '../dom';
import { language } from '../texts';
import { QUALITIES, type ReleaseView } from './api';
import { actionButton, latestContent, sortSelect } from './forms';
import { languageNames } from './languages';
import { type Texts, texts } from './texts';
import { alert, badge, confirmed, emptyState, icon, list, toast } from './ui';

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

/** What can be done with a release of a movie or a season. */
export interface ReleaseUse<R extends ReleaseView> {
    /** Says how much of it is in the library, and what it has. */
    badges(release: R): Node[];
    /** With what else there is to say about it. */
    size(release: R): string;
    /** Undefined for one that is not in the library. */
    removal(release: R): (() => Promise<void>) | undefined;
    /** What else the admin has to know before downloading it. */
    warnings(release: R): string[];
    download(release: R): Promise<unknown>;
    onDownload(): void;
}

/**
 * Every release that a search finds, each with what can be done with it. The choice of their order is for the header above them;
 * it works once there is something to sort.
 */
export function releaseList<R extends ReleaseView>(use: ReleaseUse<R>) {
    const results = latestContent();
    const sort = sortSelect<Sort>(texts().releaseSorts);

    const load = (find: () => Promise<R[]>, nothingFound: string) => {
        sort.select.disabled = true;
        return results.show(texts().searchingSite, async signal => {
            const releases = await find();
            if (signal.aborted) return [];
            if (releases.length === 0) return [emptyState(nothingFound, 'search_off')];
            const rows = new Map(releases.map(release => [release, releaseRow(release, use)]));

            const group = (heading: string, members: R[]) => members.length === 0 ? [] : [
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

function releaseRow<R extends ReleaseView>(release: R, use: ReleaseUse<R>) {
    const { isDownloading } = release;
    const removal = use.removal(release);
    const reasons = release.rejections.map(reason => texts().rejections[reason]).join(', ');
    const download = async () => {
        const warnings = use.warnings(release);
        const isSure = !reasons && warnings.length === 0 || await confirmed(texts().downloadAnyway, [
            element('p', '', reasons ? `${release.name}: ${reasons}` : release.name),
            ...warnings.map(warning => alert(warning, 'warning', 'warning')),
        ], texts().download, 'primary');
        if (!isSure) return;
        await use.download(release);
        toast(texts().downloadStarted);
        use.onDownload();
    };
    const action = removal
        ? actionButton(texts().remove, removal, 'hp-btn-ghost hp-error', 'delete')
        : actionButton(texts().download, download, reasons ? '' : 'hp-btn-primary', 'download');
    action.disabled = isDownloading;

    const name = element('a', 'hopparrReleaseName', release.name);
    name.href = release.detailsUrl;
    name.target = '_blank';
    name.rel = 'noreferrer';
    const uploadedAt = new Date(release.uploadedAt).toLocaleDateString(language(), { dateStyle: 'medium' });
    return element('div', `hp-list-row hopparrRelease ${removal || isDownloading ? 'hopparrOwned' : ''}`,
        element('div', 'hopparrRowBody',
            name,
            element('div', 'hopparrBadges',
                ...isDownloading ? [badge(texts().statuses.Downloading, 'info')] : [],
                ...use.badges(release),
                badge(QUALITIES[release.quality], 'primary'), badge(use.size(release)), badge(`${texts().seeders} ${release.seeders}`),
                badge(`${texts().uploaded} ${uploadedAt}`)),
            element('div', 'hopparrFacts', ...languageFacts(release.audioLanguages, release.subtitleLanguages, release.isAudioGuessed))),
        element('div', 'hopparrReleaseAction', action, ...reasons ? [fact('block', reasons, 'hopparrProblem')] : []));
}
