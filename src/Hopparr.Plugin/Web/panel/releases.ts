import { element } from '../dom';
import { language } from '../texts';
import { get, post, QUALITIES, type ReleaseView } from './api';
import { actionButton, sortSelect } from './forms';
import { languageNames } from './languages';
import { type Texts, texts } from './texts';
import { badge, confirmed, emptyState, icon, list, toast } from './ui';

const GIB = 2 ** 30;

export const size = (bytes: number) => `${new Intl.NumberFormat(language(), { maximumFractionDigits: 1 }).format(bytes / GIB)} GiB`;

/** One line about a movie or a file, with its icon in front. */
export const fact = (iconName: string, text: string, className = '') => element('div', `hopparrFact ${className}`, icon(iconName), element('span', '', text));

export const languageFacts = (audio: string[], subtitles: string[]) => [
    fact('volume_up', `${texts().audio} ${languageNames(audio)}`),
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

/** Every release of a movie, each with its download button, and the choice of their order. */
export async function releaseList(releasesPath: string, downloadPath: string, onDownload: () => void) {
    const releases = await get<ReleaseView[]>(releasesPath);
    if (releases.length === 0) return [emptyState(texts().noReleases, 'search_off')];
    const rows = new Map(releases.map(release => [release, releaseRow(release, downloadPath, onDownload)]));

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
    const sort = sortSelect<Sort>(texts().releaseSorts, show);
    show();
    return [element('div', 'hopparrSort', sort.root), groups];
}

function releaseRow(release: ReleaseView, downloadPath: string, onDownload: () => void) {
    const reasons = release.rejections.map(reason => texts().rejections[reason]).join(', ');
    const downloadButton = actionButton(texts().download, async () => {
        if (reasons && !await confirmed(texts().downloadAnyway, `${release.name}: ${reasons}`, texts().download, 'primary')) return;
        await post(downloadPath, { torrentId: release.torrentId, name: release.name });
        toast(texts().downloadStarted);
        onDownload();
    }, reasons ? '' : 'hp-btn-primary', 'download');
    downloadButton.disabled = release.isInLibrary;

    const name = element('a', 'hopparrReleaseName', release.name);
    name.href = release.detailsUrl;
    name.target = '_blank';
    name.rel = 'noreferrer';
    return element('div', `hp-list-row hopparrRelease ${release.isInLibrary ? 'hopparrOwned' : ''}`,
        element('div', 'hopparrRowBody',
            name,
            element('div', 'hopparrBadges',
                ...release.isInLibrary ? [badge(texts().alreadyInLibrary, 'success')] : [],
                badge(QUALITIES[release.quality], 'primary'), badge(size(release.sizeBytes)), badge(`${texts().seeders} ${release.seeders}`)),
            element('div', 'hopparrFacts', ...languageFacts(release.audioLanguages, release.subtitleLanguages)),
            ...reasons ? [fact('block', reasons, 'hopparrProblem')] : []),
        element('div', 'hopparrButtons', downloadButton));
}
