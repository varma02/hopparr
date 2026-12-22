import css from './hopparr.css' with { type: 'text' };
import { keepMenuEntry } from './menu';
import { startPolling } from './requests';
import { REQUESTS_ROUTE, showRequestsPage } from './requestsPage';
import { searchAfterTyping, showSearchSection } from './search';

const style = document.createElement('style');
style.textContent = css;
document.head.append(style);

// Jellyfin fires this for every page it opens, just before it reads the page's title.
document.addEventListener('viewbeforeshow', event => {
    const page = event.target as HTMLElement;
    if (page.id === 'searchPage') showSearchSection(page);
    if (page.id === 'fallbackPage' && location.hash === REQUESTS_ROUTE && window.ApiClient?.getCurrentUserId()) showRequestsPage(page);
});
document.addEventListener('input', searchAfterTyping);
window.addEventListener('popstate', searchAfterTyping);

keepMenuEntry();
startPolling();
