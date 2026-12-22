import { REQUESTS_ROUTE } from './requestsPage';
import { text } from './texts';

/** Jellyfin rebuilds its menus on login, logout and layout changes, and may switch language after building them. */
export function keepMenuEntry() {
    const update = () => {
        updateEntry('#app-user-menu', 'a[href*="mypreferencesmenu"]');
        updateEntry('.mainDrawer', '.btnSettings');
    };
    new MutationObserver(update).observe(document.body, { childList: true, subtree: true });
    new MutationObserver(update).observe(document.documentElement, { attributeFilter: ['lang'] });
}

function updateEntry(menuSelector: string, settingsSelector: string) {
    const menu = document.querySelector(menuSelector);
    const settings = menu?.querySelector<HTMLAnchorElement>(settingsSelector);
    if (!menu || !settings) return;
    const entry = menu.querySelector('.hopparrMenuEntry') ?? addEntry(menu, settings);
    const label = entry.querySelector('.MuiTypography-root, .navMenuOptionText')!;
    // Setting an unchanged text would wake the observer again, forever.
    if (label.textContent !== text('myRequests')) label.textContent = text('myRequests');
}

/** Copies the menu's own "Settings" entry, so ours looks right in the modern menu and in the legacy drawer. */
function addEntry(menu: Element, settings: HTMLAnchorElement) {
    const entry = settings.cloneNode(true) as HTMLAnchorElement;
    entry.classList.remove('btnSettings');
    entry.classList.add('hopparrMenuEntry');
    entry.href = REQUESTS_ROUTE;
    const icon = document.createElement('span');
    icon.className = 'material-icons navMenuOptionIcon playlist_add_check';
    entry.querySelector('svg, .navMenuOptionIcon')!.replaceWith(icon);
    // The modern menu closes when its backdrop is clicked; the drawer closes by itself.
    entry.addEventListener('click', () => menu.querySelector<HTMLElement>('.MuiBackdrop-root')?.click());
    settings.before(entry);
    return entry;
}
