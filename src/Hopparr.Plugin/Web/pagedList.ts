import { button, element } from './dom';
import { text } from './texts';

const PAGE_SIZE = 5;

/** A list that starts with its first five rows and has a button for more. A row, with its poster, is only made when it is shown. */
export function pagedList<T extends { id: string }>(rowOf: (item: T) => HTMLElement) {
    const list = element('div', 'itemsContainer vertical-list');
    const more = button('hopparrLoadMore hide', text('loadMore'), () => {
        const next = limit;
        limit += PAGE_SIZE;
        draw();
        // The button may be gone now.
        (list.children[next] as HTMLElement).focus();
    });
    const rows = new Map<string, HTMLElement>();
    let limit = PAGE_SIZE;
    let all: T[] = [];
    let shown: string | undefined;
    const draw = () => {
        more.classList.toggle('hide', all.length <= limit);
        const items = all.slice(0, limit);
        // Rows stay while the list is the same, so that posters don't reload and clicks are not swallowed.
        const now = items.map(item => item.id).join();
        if (now === shown) return;
        shown = now;
        for (const item of items) if (!rows.has(item.id)) rows.set(item.id, rowOf(item));
        list.replaceChildren(...items.map(item => rows.get(item.id)!));
    };
    return {
        root: element('div', '', list, more),
        show: (items: T[]) => {
            all = items;
            draw();
        },
    };
}
