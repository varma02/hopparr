import { element } from '../dom';
import { explain } from './api';
import { type Section, whileShown } from './forms';
import { keptRows, listEnd, place } from './longList';
import { emptyState, list, problemAlert } from './ui';

/** How many more finished items of each kind are loaded each time the admin comes near the end. */
const STEP = 50;

interface Content<T, G extends string> {
    /** Newest first: all that are not finished, and this many of the finished ones. */
    load(finished: number): Promise<{ items: T[]; hasMore: boolean }>;
    /** In this order. The first one's items wait for the admin. */
    groups: { name: G; heading: string }[];
    groupOf(item: T): G;
    idOf(item: T): string;
    /** @param refresh Loads again what is shown. */
    rowOf(item: T, refresh: () => Promise<void>): HTMLElement;
    /** What to say when there is nothing at all. */
    empty: { message: string; icon: string };
    showCount(waiting: number): void;
}

/** A tab with a list in groups, which stays up to date while it is on screen, and gets longer as the admin scrolls. */
export function groupedList<T, G extends string>({ load, groups, groupOf, idOf, rowOf, empty, showCount }: Content<T, G>): Section & { refresh(): Promise<void> } {
    const problems = element('div', 'hopparrAlerts');
    const content = element('div', 'hopparrStack');
    const root = element('div', 'hopparrStack', problems, content);
    const parts = groups.map(({ name, heading }) => ({ name, heading: element('h2', 'hopparrHeading', heading), rows: list() }));
    let finished = STEP;
    let latest = 0;

    const update = async () => {
        const mine = ++latest;
        const answer = await load(finished);
        // An earlier answer may arrive after a later one, and have fewer.
        if (mine === latest) draw(answer);
    };
    const refresh = () => update().catch(async error => problems.replaceChildren(problemAlert(await explain(error))));
    const end = listEnd(() => {
        finished += STEP;
        return update();
    });
    const keptRowOf = keptRows(idOf, item => rowOf(item, refresh));

    const draw = ({ items, hasMore }: { items: T[]; hasMore: boolean }) => {
        const filled = parts.filter(({ name, rows }) => {
            place(rows, items.filter(item => groupOf(item) === name).map(keptRowOf));
            return rows.hasChildNodes();
        });
        problems.replaceChildren();
        place(content, filled.length > 0 ? [...filled.flatMap(({ heading, rows }) => [heading, rows]), end.root] : [emptyState(empty.message, empty.icon)]);
        end.update(hasMore);
        showCount(items.filter(item => groupOf(item) === groups[0]!.name).length);
    };

    return { root, open: whileShown(root, refresh), refresh };
}
