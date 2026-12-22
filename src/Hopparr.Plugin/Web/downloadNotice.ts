import { getDownloads, type RequestView } from './api';
import { element, progressBar } from './dom';
import { watchWarning } from './requestStatus';
import { fill, language, text } from './texts';

const POLL = 5_000;
let latest = 0;

/** Says on a movie's own page that it is still downloading: people also find it through the library itself. */
export async function showDownloadNotice(page: HTMLElement) {
    const mine = ++latest;
    page.querySelector('.hopparrNotice')?.remove();
    const itemId = new URLSearchParams(location.hash.split('?')[1]).get('id')!;
    let downloads = await getDownloads(language()).catch(() => []);
    if (downloads.length === 0) return;

    const { Type, ProviderIds } = await ApiClient.getItem(ApiClient.getCurrentUserId()!, itemId);
    const isThisMovie = ({ tmdbId, imdbId }: RequestView) =>
        Type === 'Movie' && (ProviderIds.Tmdb === `${tmdbId}` || imdbId !== null && ProviderIds.Imdb === imdbId);
    const notice = element('div', 'hopparrNotice');
    // Jellyfin keeps pages it no longer shows, and may show another item on the same one.
    while (mine === latest && page.offsetParent) {
        const download = downloads.find(isThisMovie);
        if (!download) break;
        notice.replaceChildren(...content(download));
        if (!notice.isConnected) page.querySelector('.detailPagePrimaryContent')!.prepend(notice);
        await new Promise(resolve => setTimeout(resolve, POLL));
        if (!document.hidden) downloads = await getDownloads(language()).catch(() => downloads);
    }
    notice.remove();
}

function content(download: RequestView) {
    const progress = download.progress ?? 0;
    const percent = new Intl.NumberFormat(language(), { style: 'percent' }).format(progress);
    return [
        element('div', '', `${fill(text('stillDownloading'), { percent })}${download.isPaused ? ` · ${text('paused')}` : ''}`),
        progressBar(progress),
        ...watchWarning(download),
    ];
}
