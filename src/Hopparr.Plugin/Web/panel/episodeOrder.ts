import { element } from '../dom';
import { fill } from '../texts';
import { seasonName } from '../titles';
import { type EpisodeOrderSetting, type EpisodeOrderView, get, put } from './api';
import { field, form, select } from './forms';
import { episodeCount } from './mediaFiles';
import { texts } from './texts';
import { button, toast } from './ui';

/** Lets the admin say how nCore numbers the episodes of a series. Stays empty when TVDB has only one order of them. */
export function episodeOrder(tvdbId: number) {
    const root = element('div', '');
    const path = `series/${tvdbId}/episode-order`;
    // The page is complete without it: an older container doesn't know it, and TVDB may not answer.
    void get<EpisodeOrderSetting>(path).then(setting => {
        if (setting.orders.length > 1) root.append(orderForm(setting, type => put(path, { type })));
    }, () => {});
    return root;
}

function orderForm({ choice, automatic, orders }: EpisodeOrderSetting, save: (type: string | null) => Promise<unknown>) {
    let saved = choice ?? '';
    const found = orders.find(({ type }) => type === automatic);
    const chosen = select([
        ['', found ? fill(texts().automaticOrder, { order: nameOf(found) }) : texts().automaticOrderUnknown],
        ...orders.map((order): [string, string] => [order.type, nameOf(order)]),
    ], saved);
    const seasons = element('div', 'hopparrOrderSeasons');
    const showSeasons = () => {
        const order = orders.find(({ type }) => type === (chosen.value || automatic));
        seasons.replaceChildren(...order?.seasons.map(({ number, episodes }) => element('div', 'hopparrOrderSeason',
            element('strong', '', seasonName(number)), element('span', 'hopparrMuted', episodeCount(episodes)))) ?? []);
    };
    chosen.addEventListener('change', showSeasons);
    showSeasons();
    return form('format_list_numbered', texts().episodeOrder, texts().save, async () => {
        const type = chosen.value;
        await save(type || null);
        saved = type;
        toast(texts().saved);
    }, [field(texts().order, chosen), seasons], [button(texts().reset, () => {
        chosen.value = saved;
        showSeasons();
    })]);
}

/** For example "DVD order, 2 seasons", or "Alternate order (Netflix Order), 5 seasons". */
function nameOf({ type, name, seasons }: EpisodeOrderView) {
    const kind = (texts().orderTypes as Record<string, string>)[type] ?? type;
    const count = seasons.length === 1 ? texts().oneSeason : fill(texts().manySeasons, { count: `${seasons.length}` });
    return `${name ? `${kind} (${name})` : kind}, ${count}`;
}
