import { element } from '../dom';
import { language } from '../texts';
import { get, post, QUALITIES, type ReleaseView } from './api';
import { actionButton, run } from './forms';
import { languageNames } from './languages';
import { texts } from './texts';

const GIB = 2 ** 30;

export const size = (bytes: number) => `${new Intl.NumberFormat(language(), { maximumFractionDigits: 1 }).format(bytes / GIB)} GiB`;

/** Every release of a movie, each with its download button. */
export async function releaseList(releasesPath: string, downloadPath: string, onDownload: () => void) {
    const releases = await get<ReleaseView[]>(releasesPath);
    if (releases.length === 0) return [element('p', '', texts().noReleases)];
    const group = (heading: string, members: ReleaseView[]) => members.length === 0 ? [] : [
        element('h3', '', `${heading} (${members.length})`),
        ...members.map(release => releaseRow(release, downloadPath, onDownload)),
    ];
    return [
        ...group(texts().acceptable, releases.filter(release => release.rejections.length === 0)),
        ...group(texts().rejected, releases.filter(release => release.rejections.length > 0)),
    ];
}

function releaseRow(release: ReleaseView, downloadPath: string, onDownload: () => void) {
    const reasons = release.rejections.map(reason => texts().rejections[reason]).join(', ');
    const download = async () => {
        await post(downloadPath, { torrentId: release.torrentId, name: release.name });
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
    return element('div', 'listItem-border hopparrRow hopparrRelease',
        element('div', 'hopparrRowText',
            name,
            element('div', '', `${QUALITIES[release.quality]} · ${size(release.sizeBytes)} · ${texts().seeders} ${release.seeders}`),
            element('div', 'secondary',
                `${texts().audio} ${languageNames(release.audioLanguages)} · ${texts().subtitles} ${languageNames(release.subtitleLanguages)}`),
            ...reasons ? [element('div', 'hopparrProblem', reasons)] : []),
        downloadButton);
}
