import { element } from '../dom';
import { language } from '../texts';
import { QUALITIES, type ReleaseView } from './api';
import { actionButton, latestContent, sortSelect } from './forms';
import { languageFacts } from './languages';
import { type Texts, texts } from './texts';
import { alert, badge, confirmed, emptyState, fact, list, toast } from './ui';

type Sort = keyof Texts['releaseSorts'];

/** The container sends the best first. */
const ORDERS: Record<Sort, (a: ReleaseView, b: ReleaseView) => number> = {
    Best: () => 0,
    Seeders: (a, b) => b.seeders - a.seeders,
    Newest: (a, b) => Date.parse(b.uploadedAt) - Date.parse(a.uploadedAt),
    Smallest: (a, b) => a.sizeBytes - b.sizeBytes,
    Largest: (a, b) => b.sizeBytes - a.sizeBytes,
};

/** What can be done with what was found: a release of a movie or a season. */
export interface ReleaseUse<R extends { release: ReleaseView }> {
    /** Says how much of it is in the library, and what it has. */
    badges(found: R): Node[];
    /** With what else there is to say about it. */
    size(found: R): string;
    /** Undefined for one that is not in the library. */
    removal(found: R): (() => Promise<void>) | undefined;
    /** What else the admin has to know before downloading it. */
    warnings(found: R): string[];
    download(release: ReleaseView): Promise<unknown>;
    onDownload(): void;
}

/**
 * Every release that a search finds, each with what can be done with it. The choice of their order is for the header above them;
 * it works once there is something to sort.
 */
export function releaseList<R extends { release: ReleaseView }>(use: ReleaseUse<R>) {
    const results = latestContent();
    const sort = sortSelect<Sort>(texts().releaseSorts);

    const load = (find: () => Promise<R[]>, nothingFound: string) => {
        sort.select.disabled = true;
        return results.show(texts().searchingSite, async signal => {
            const releases = await find();
            if (signal.aborted) return [];
            if (releases.length === 0) return [emptyState(nothingFound, 'search_off')];
            const rows = new Map(releases.map(found => [found, releaseRow(found, use)]));

            const group = (heading: string, members: R[]) => members.length === 0 ? [] : [
                element('h3', 'hopparrHeading', `${heading} (${members.length})`),
                list(...members.map(found => rows.get(found)!)),
            ];
            const groups = element('div', 'hopparrStack');
            const show = () => {
                const order = ORDERS[sort.value()];
                const sorted = releases.toSorted((a, b) => order(a.release, b.release));
                groups.replaceChildren(
                    ...group(texts().acceptable, sorted.filter(({ release }) => release.rejections.length === 0)),
                    ...group(texts().rejected, sorted.filter(({ release }) => release.rejections.length > 0)));
            };
            sort.select.addEventListener('change', show, { signal });
            sort.select.disabled = false;
            show();
            return [groups];
        });
    };
    return { root: results.root, sort: sort.root, load };
}

function releaseRow<R extends { release: ReleaseView }>(found: R, use: ReleaseUse<R>) {
    const { release } = found;
    const { isDownloading } = release;
    const removal = use.removal(found);
    const reasons = release.rejections.map(reason => texts().rejections[reason]).join(', ');
    const download = async () => {
        const warnings = use.warnings(found);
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
                ...use.badges(found),
                badge(QUALITIES[release.quality], 'primary'), badge(use.size(found)), badge(`${texts().seeders} ${release.seeders}`),
                badge(`${texts().uploaded} ${uploadedAt}`)),
            element('div', 'hopparrFacts', ...languageFacts(release.audioLanguages, release.subtitleLanguages, release.isAudioGuessed))),
        element('div', 'hopparrReleaseAction', action, ...reasons ? [fact('block', reasons, 'hopparrProblem')] : []));
}
