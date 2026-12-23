import type { Tab } from './texts';

export interface MovieToFind {
    tmdbId: number;
    title: string;
    year: number | null;
    posterUrl: string | null;
}

export interface SeriesToFind {
    tvdbId: number;
    imdbId: string | null;
    title: string;
    year: number | null;
    posterUrl: string | null;
}

/** What the panel shows. In the manual search it may be the result of a search, or the releases of a movie or series found by it. */
export interface View {
    tab: Tab;
    query?: string;
    movie?: MovieToFind;
    series?: SeriesToFind;
    /** Of the series. */
    season?: number;
}

const viewOfEntry = () => (history.state as { hopparr?: View } | null)?.hopparr;
const isSame = (a: View, b: View | undefined) => JSON.stringify(a) === JSON.stringify(b);

/**
 * Makes each view an entry of the browser's history. The address stays the same, because Jellyfin builds a second panel for
 * another one. Its dialogs have entries as well, which carry no view.
 * @returns What goes to a view.
 */
export function navigation(page: HTMLElement, show: (view: View) => void) {
    let shown: View | undefined;
    const showNow = (view: View) => {
        shown = view;
        show(view);
    };
    /** The panel's link in Jellyfin's menu replaces the entry with one that has no view. */
    const ensureView = (view: View) => {
        if (!viewOfEntry()) history.replaceState({ ...history.state, hopparr: view }, '');
    };
    const follow = () => {
        const view = viewOfEntry();
        if (view && !isSame(view, shown)) showNow(view);
    };
    const onPopState = () => {
        if (!page.isConnected) window.removeEventListener('popstate', onPopState);
        // Jellyfin keeps the last pages. A hidden one catches up when it is shown again.
        else if (!page.classList.contains('hide')) follow();
    };
    window.addEventListener('popstate', onPopState);
    page.addEventListener('viewshow', () => {
        ensureView({ tab: 'requests' });
        follow();
    });
    return (view: View) => {
        if (!isSame(view, shown)) {
            if (shown) ensureView(shown);
            history.pushState({ ...history.state, hopparr: view }, '');
            window.scrollTo(0, 0);
        }
        showNow(view);
    };
}
