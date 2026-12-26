import { element } from '../dom';
import { fill } from '../texts';
import { type EpisodeOrderSetting, type EpisodeOrderView, get, put } from './api';
import { field, form, select } from './forms';
import { texts } from './texts';
import { toast } from './ui';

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
    const found = orders.find(({ type }) => type === automatic);
    const chosen = select([
        ['', found ? fill(texts().automaticOrder, { order: nameOf(found) }) : texts().automaticOrderUnknown],
        ...orders.map((order): [string, string] => [order.type, `${nameOf(order)}: ${order.episodes.join(', ')}`]),
    ], choice ?? '');
    // Again in full: a phone cuts the choice off, and Automatic doesn't say it.
    const seasons = element('p', 'hopparrMuted');
    const describe = () => {
        const order = orders.find(({ type }) => type === (chosen.value || automatic));
        seasons.textContent = order ? fill(texts().episodesPerSeason, { episodes: order.episodes.join(', ') }) : '';
    };
    chosen.addEventListener('change', describe);
    describe();
    return form('format_list_numbered', texts().episodeOrder, texts().save, async () => {
        await save(chosen.value || null);
        toast(texts().saved);
    }, [field(texts().order, chosen, texts().episodeOrderHelp), seasons]);
}

/** For example "DVD order", or "Alternate order (Netflix Order)". */
function nameOf({ type, name }: EpisodeOrderView) {
    const kind = (texts().orderTypes as Record<string, string>)[type] ?? type;
    return name ? `${kind} (${name})` : kind;
}
