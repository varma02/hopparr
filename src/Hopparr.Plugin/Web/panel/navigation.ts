import type { MediaKey } from './api';
import type { Tab } from './texts';

/** The manual search of a movie, or of a season. */
export interface SearchToOpen {
    season?: number;
}

/** What the panel shows. Among the movies and the series it may be the page of one. */
export interface View {
    tab: Tab;
    media?: MediaKey;
    /** Opens the manual search on the page. The way back does not open it again. */
    search?: SearchToOpen;
}

const viewOfEntry = () => (history.state as { hopparr?: View } | null)?.hopparr;
const isSame = (a: View, b: View | undefined) => JSON.stringify(a) === JSON.stringify(b);

/**
 * Makes each view an entry of the browser's history. The address stays the same, because Jellyfin builds a second panel for
 * another one. Its dialogs have entries as well, which carry no view.
 * @returns What goes to a view.
 */
export function navigation(page: HTMLElement, show: (view: View, isBack: boolean) => void) {
    let shown: View | undefined;
    const showNow = ({ search, ...view }: View, isBack: boolean) => {
        shown = view;
        show({ ...view, search }, isBack);
    };
    /** The panel's link in Jellyfin's menu replaces the entry with one that has no view. */
    const ensureView = (view: View) => {
        if (!viewOfEntry()) history.replaceState({ ...history.state, hopparr: view }, '');
    };
    const follow = () => {
        const view = viewOfEntry();
        if (view && !isSame(view, shown)) showNow(view, true);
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
        const { search, ...kept } = view;
        if (!isSame(kept, shown)) {
            if (shown) ensureView(shown);
            history.pushState({ ...history.state, hopparr: kept }, '');
            window.scrollTo(0, 0);
        }
        showNow(view, false);
    };
}
