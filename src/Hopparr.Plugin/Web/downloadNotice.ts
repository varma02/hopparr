import { getDownloads, getEpisodeDownloads, type RequestView } from './api';
import { element, progressBar } from './dom';
import { watchWarning } from './requestStatus';
import { fill, language, percent, text } from './texts';

const POLL = 5_000;
let latest = 0;

type Download = Pick<RequestView, 'progress' | 'isPaused' | 'waitSeconds'>;

/** Says on the own page of a movie or an episode that it is still downloading: people also find it through the library itself. */
export async function showDownloadNotice(page: HTMLElement) {
    const mine = ++latest;
    page.querySelector('.hopparrNotice')?.remove();
    const itemId = new URLSearchParams(location.hash.split('?')[1]).get('id')!;
    const item = await ApiClient.getItem(ApiClient.getCurrentUserId()!, itemId);
    let download = await findDownload(item).catch(() => undefined);
    const notice = element('div', 'hopparrNotice');
    // Jellyfin keeps pages it no longer shows, and may show another item on the same one.
    while (download && mine === latest && page.offsetParent) {
        notice.replaceChildren(...content(download));
        if (!notice.isConnected) page.querySelector('.detailPagePrimaryContent')!.prepend(notice);
        await new Promise(resolve => setTimeout(resolve, POLL));
        const last = download;
        if (!document.hidden) download = await findDownload(item).catch(() => last);
    }
    notice.remove();
}

async function findDownload({ Type, ProviderIds, SeriesId, ParentIndexNumber, IndexNumber }: JellyfinItem): Promise<Download | undefined> {
    if (Type === 'Movie') {
        return (await getDownloads(language())).find(({ tmdbId, imdbId }) => ProviderIds.Tmdb === `${tmdbId}` || isSame(ProviderIds.Imdb, imdbId));
    }
    if (Type !== 'Episode') return undefined;
    const episodes = (await getEpisodeDownloads()).filter(({ season, episode }) => season === ParentIndexNumber && episode === IndexNumber);
    if (episodes.length === 0) return undefined;
    const series = (await ApiClient.getItem(ApiClient.getCurrentUserId()!, SeriesId!)).ProviderIds;
    return episodes.find(({ tvdbId, imdbId }) => series.Tvdb === `${tvdbId}` || isSame(series.Imdb, imdbId));
}

const isSame = (known: string | undefined, imdbId: string | null) => imdbId !== null && known === imdbId;

function content(download: Download) {
    const progress = download.progress ?? 0;
    return [
        element('div', '', `${fill(text('stillDownloading'), { percent: percent(progress) })}${download.isPaused ? ` · ${text('paused')}` : ''}`),
        progressBar(progress),
        ...watchWarning(download),
    ];
}
