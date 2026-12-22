import { element } from '../dom';
import { language } from '../texts';
import { get, post, QUALITIES, type ReleaseView } from './api';
import { actionButton } from './forms';
import { languageNames } from './languages';
import { texts } from './texts';
import { badge, confirmed, emptyState, icon, list, toast } from './ui';

const GIB = 2 ** 30;

export const size = (bytes: number) => `${new Intl.NumberFormat(language(), { maximumFractionDigits: 1 }).format(bytes / GIB)} GiB`;

/** One line about a movie or a file, with its icon in front. */
export const fact = (iconName: string, text: string, className = '') => element('div', `hopparrFact ${className}`, icon(iconName), element('span', '', text));

export const languageFacts = (audio: string[], subtitles: string[]) => [
    fact('volume_up', `${texts().audio} ${languageNames(audio)}`),
    fact('subtitles', `${texts().subtitles} ${languageNames(subtitles)}`),
];

/** Every release of a movie, each with its download button. */
export async function releaseList(releasesPath: string, downloadPath: string, onDownload: () => void) {
    const releases = await get<ReleaseView[]>(releasesPath);
    if (releases.length === 0) return [emptyState(texts().noReleases, 'search_off')];
    const group = (heading: string, members: ReleaseView[]) => members.length === 0 ? [] : [
        element('h3', 'hopparrHeading', `${heading} (${members.length})`),
        list(...members.map(release => releaseRow(release, downloadPath, onDownload))),
    ];
    return [
        ...group(texts().acceptable, releases.filter(release => release.rejections.length === 0)),
        ...group(texts().rejected, releases.filter(release => release.rejections.length > 0)),
    ];
}

function releaseRow(release: ReleaseView, downloadPath: string, onDownload: () => void) {
    const reasons = release.rejections.map(reason => texts().rejections[reason]).join(', ');
    const downloadButton = actionButton(texts().download, async () => {
        if (reasons && !await confirmed(texts().downloadAnyway, `${release.name}: ${reasons}`, texts().download, 'primary')) return;
        await post(downloadPath, { torrentId: release.torrentId, name: release.name });
        toast(texts().downloadStarted);
        onDownload();
    }, reasons ? '' : 'hp-btn-primary', 'download');

    const name = element('a', 'hopparrReleaseName', release.name);
    name.href = release.detailsUrl;
    name.target = '_blank';
    name.rel = 'noreferrer';
    return element('div', 'hp-list-row hopparrRelease',
        element('div', 'hopparrRowBody',
            name,
            element('div', 'hopparrBadges',
                badge(QUALITIES[release.quality], 'primary'), badge(size(release.sizeBytes)), badge(`${texts().seeders} ${release.seeders}`)),
            element('div', 'hopparrFacts', ...languageFacts(release.audioLanguages, release.subtitleLanguages)),
            ...reasons ? [fact('block', reasons, 'hopparrProblem')] : []),
        element('div', 'hopparrButtons', downloadButton));
}
