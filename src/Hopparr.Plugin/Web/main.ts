import css from './hopparr.css' with { type: 'text' };
import { showDownloadNotice } from './downloadNotice';
import { keepMenuEntry } from './menu';
import { showReportButton } from './reports';
import { showRequestMore } from './requestMore';
import { startPolling } from './requests';
import { REQUESTS_ROUTE, showRequestsPage } from './requestsPage';
import { searchIfChanged, showSearchSection } from './search';
import { showTrending } from './trending';

const style = document.createElement('style');
style.textContent = css;
document.head.append(style);

// Jellyfin fires this for every page it opens, just before it reads the page's title.
document.addEventListener('viewbeforeshow', event => {
    const page = event.target as HTMLElement;
    if (page.id === 'indexPage') showTrending(page);
    if (page.id === 'searchPage') showSearchSection(page);
    if (page.id === 'fallbackPage' && location.hash === REQUESTS_ROUTE && window.ApiClient?.getCurrentUserId()) showRequestsPage(page);
});
document.addEventListener('viewshow', event => {
    const page = event.target as HTMLElement;
    if (page.id !== 'itemDetailPage') return;
    const item = ApiClient.getItem(ApiClient.getCurrentUserId()!, new URLSearchParams(location.hash.split('?')[1]).get('id')!);
    void showDownloadNotice(page, item);
    void showReportButton(page, item);
    void showRequestMore(page, item);
});
document.addEventListener('input', searchIfChanged);
window.addEventListener('popstate', searchIfChanged);

keepMenuEntry();
startPolling();
