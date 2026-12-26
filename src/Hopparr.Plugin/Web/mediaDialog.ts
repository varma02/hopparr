import { closeButton, element, isTv, poster, type PosterIcon } from './dom';
import { text } from './texts';

interface Media {
    title: string;
    subtitle: string;
    posterUrl: string | null;
    icon: PosterIcon;
    /** Addresses by what they are called. */
    links: Record<string, string>;
    overview: string | null;
}

/** The dialog of a movie or a series. The caller adds what can be done with it, next to the poster or below it, and opens it. */
export function mediaDialog({ title, subtitle, posterUrl, icon, links, overview }: Media) {
    // Closing a dialog goes back to the address it was opened from. KefinTweaks sets the outdated "#/search.html",
    // which Jellyfin would redirect, rebuilding the search page and losing the scroll position.
    history.replaceState(history.state, '', location.href.replace('#/search.html', '#/search'));

    const { createDialog, open, close } = Dashboard.dialogHelper;
    const dialog = createDialog({ removeOnClose: true, scrollY: true });
    dialog.classList.add('hopparrDialog');
    const besidePoster = element('div', 'hopparrDialogText',
        element('h2', '', title),
        element('div', 'secondary', subtitle),
        // From a TV's app there is no way back from another site.
        element('div', 'hopparrLinks', ...isTv() ? [] : Object.entries(links).map(([label, address]) => link('button-link emby-button', label, address))),
        element('p', '', overview || text('noOverview')));
    dialog.append(closeButton(() => close(dialog)), element('div', 'hopparrDialogContent',
        element('div', 'hopparrDialogPoster', poster(posterUrl, icon)),
        besidePoster));

    let closed: Promise<unknown>;
    return {
        dialog,
        besidePoster,
        open: () => {
            // With a remote, the first thing to do has the focus, not the X.
            const first = isTv() && dialog.querySelector<HTMLElement>('.hopparrSeason:not(.hide) > input:not([hidden]), .hopparrAction button:not(.hide)');
            if (first) first.autofocus = true;
            closed = open(dialog);
        },
        /** Leaves for the first of these items' own page, or says what is missing. */
        goTo: async (itemIds: Promise<string[]>, missing: string) => {
            const [itemId] = await itemIds.catch(() => []);
            if (!itemId) {
                Dashboard.alert(missing);
                return;
            }
            close(dialog);
            // Closing goes one step back in the history, which has to happen before the next step forward.
            await closed;
            showItem(itemId);
        },
    };
}

export function showItem(itemId: string) {
    location.hash = `#/details?id=${itemId}&serverId=${ApiClient.serverId()}`;
}

export function link(className: string, label: string, address: string) {
    const created = element('a', className, label);
    created.href = address;
    created.target = '_blank';
    created.rel = 'noreferrer';
    // It would lead out of the TV's app, and take the focus on the way to a button.
    if (isTv()) created.tabIndex = -1;
    return created;
}
