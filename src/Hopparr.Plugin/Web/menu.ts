import { element, isTv } from './dom';
import { REQUESTS_ROUTE } from './requestsPage';
import { text } from './texts';

/** "My requests" goes right after Jellyfin's own entry with this address, as a copy of it, so that it looks right everywhere. */
const PLACES = [
    // The top bar, and the drawer that takes its place on a narrow screen: after "Favorites".
    { menu: '.MuiToolbar-root', neighbor: 'a[href="#/home?tab=1"]' },
    { menu: '.MuiDrawer-root', neighbor: 'li:has(> a[href="#/home?tab=1"])' },
    // The drawer of the legacy layout: after "Home".
    { menu: '.mainDrawer', neighbor: 'a[href="#/home"]' },
];

/** TVs have no menu, only buttons at the top. Called for each page: the first one can come before the login. */
export function showTvMenuEntry() {
    const neighbor = document.querySelector('.skinHeader .headerSearchButton');
    if (!neighbor) return;
    let entry = document.querySelector<HTMLElement>('.hopparrTvEntry');
    if (!entry) {
        entry = neighbor.cloneNode() as HTMLElement;
        entry.classList.remove('headerSearchButton');
        entry.classList.add('hopparrTvEntry');
        entry.append(element('span', 'material-icons playlist_add_check'));
        entry.addEventListener('click', () => { location.hash = REQUESTS_ROUTE; });
        neighbor.before(entry);
    }
    entry.title = text('myRequests');
    entry.classList.toggle('hide', !window.ApiClient?.getCurrentUserId());
}

/** Jellyfin rebuilds its menus on login, logout and layout changes, and may switch language after building them. */
export function keepMenuEntry() {
    // On TVs none of these is there, and looking for them after each change would cost time.
    const update = () => !isTv() && PLACES.forEach(place => updateEntry(place.menu, place.neighbor));
    new MutationObserver(update).observe(document.body, { childList: true, subtree: true });
    new MutationObserver(update).observe(document.documentElement, { attributeFilter: ['lang'] });
}

function updateEntry(menuSelector: string, neighborSelector: string) {
    for (const menu of document.querySelectorAll(menuSelector)) {
        const neighbor = menu.querySelector(neighborSelector);
        if (!neighbor) continue;
        const entry = menu.querySelector('.hopparrMenuEntry') ?? addEntry(neighbor);
        const label = entry.querySelector('.hopparrMenuLabel')!;
        // Setting an unchanged text would wake the observer again, forever.
        if (label.textContent !== text('myRequests')) label.textContent = text('myRequests');
    }
}

function addEntry(neighbor: Element) {
    const entry = neighbor.cloneNode(true) as HTMLElement;
    entry.classList.add('hopparrMenuEntry');
    const link = entry.matches('a') ? entry as HTMLAnchorElement : entry.querySelector('a')!;
    link.classList.remove('Mui-selected', 'navMenuOption-selected');
    link.href = REQUESTS_ROUTE;

    const icon = document.createElement('span');
    icon.className = 'material-icons navMenuOptionIcon playlist_add_check';
    link.querySelector('svg, .navMenuOptionIcon')!.replaceWith(icon);

    // The text is either an element's or, in the top bar, the link's own.
    const ownText = [...link.childNodes].find(node => node.nodeType === Node.TEXT_NODE && node.textContent!.trim());
    const label = link.querySelector('.MuiTypography-root, .navMenuOptionText') ?? document.createElement('span');
    label.classList.add('hopparrMenuLabel');
    ownText?.replaceWith(label);
    neighbor.after(entry);
    return entry;
}
