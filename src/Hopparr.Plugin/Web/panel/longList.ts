import { element } from '../dom';
import { explain } from './api';
import { texts } from './texts';
import { button, problemAlert, waiting } from './ui';

/** How far below the screen the end of a list may be before more is loaded. */
const AHEAD = '800px';

/** Draws an item's row again only when the item has changed, so that posters don't reload and buttons stay the same. */
export function keptRows<T>(idOf: (item: T) => string, draw: (item: T) => HTMLElement) {
    const rows = new Map<string, { state: string; row: HTMLElement }>();
    return (item: T) => {
        const state = JSON.stringify(item);
        const known = rows.get(idOf(item));
        if (known?.state === state) return known.row;
        const row = draw(item);
        rows.set(idOf(item), { state, row });
        return row;
    };
}

/** Like replaceChildren, but leaves alone what is in its place already: moving it would drop the focus and the scroll position. */
export function place(parent: Element, children: Node[]) {
    const kept = new Set(children);
    for (const child of [...parent.childNodes]) if (!kept.has(child)) child.remove();
    children.forEach((child, i) => {
        const current = parent.childNodes[i];
        if (current !== child) parent.insertBefore(child, current ?? null);
    });
}

/** Goes below a list, and loads more of it each time the admin comes near. */
export function listEnd(loadMore: () => Promise<void>) {
    const root = element('div', 'hopparrStack hopparrListEnd');
    const load = async () => {
        observer.disconnect();
        root.replaceChildren(waiting());
        try {
            await loadMore();
        } catch (error) {
            root.replaceChildren(problemAlert(await explain(error)), button(texts().tryAgain, () => void load(), '', 'refresh'));
        }
    };
    const observer = new IntersectionObserver(entries => {
        if (entries.at(-1)!.isIntersecting) void load();
    }, { rootMargin: `0px 0px ${AHEAD}` });
    return {
        root,
        /** After every change of the list. Observing anew reports at once, so a list that ends on the screen keeps loading. */
        update: (hasMore: boolean) => {
            observer.disconnect();
            root.replaceChildren();
            if (hasMore) observer.observe(root);
        },
    };
}
