import { element } from '../dom';
import { get, type KindLimits, put, type RequestLimit, type RequestLimits, type UserLimitMode } from './api';
import { field, loadedSection, longForm, numberInput, select } from './forms';
import { texts } from './texts';
import { badge, card, toast } from './ui';

const MODES: UserLimitMode[] = ['Global', 'Custom', 'Unlimited', 'Blocked'];

export const usersSection = () => loadedSection(async () => {
    const [everybody, limits] = await Promise.all([ApiClient.getUsers(), get<RequestLimits>('users/limits')]);
    const users = everybody.filter(user => !user.Policy.IsAdministrator);
    const administrators = everybody.filter(user => user.Policy.IsAdministrator);
    const movies = kindEditors(texts().movies, texts().movieCount, limits.movies, users);
    const series = kindEditors(texts().series, texts().seasonCount, limits.series, users);

    return [longForm(
        async () => {
            const sent: RequestLimits = { movies: movies.value(), series: series.value() };
            await put('users/limits', sent);
            movies.onSaved(sent.movies);
            series.onSaved(sent.series);
            toast(texts().saved);
        },
        card('speed', texts().globalLimit,
            element('p', 'hopparrHelp', texts().globalLimitHelp),
            element('div', 'hopparrLimit', movies.global, series.global)),
        card('group', texts().tabs.users,
            ...users.map((user, i) => userRow(user.Name, movies.own[i]!, series.own[i]!)),
            ...administrators.map(user => userRow(user.Name, badge(texts().administrator)))))];
});

/** The editors of the limits for movies, or for series: the global one, and each user's own, which is sent only when it was changed. */
function kindEditors(label: string, countLabel: string, { global, users: known }: KindLimits, users: JellyfinUser[]) {
    const globalEditor = limitEditor(label, countLabel, [['Unlimited', texts().noLimit], ['Custom', texts().limited]], global ? 'Custom' : 'Unlimited', global);
    const editors = users.map(({ Id, Name }) => {
        const userId = dashed(Id);
        const { mode, limit } = known.find(limit => limit.userId === userId) ?? { mode: 'Global', limit: null };
        const { root, value } = limitEditor(label, countLabel, MODES.map(mode => [mode, texts().limitModes[mode]]), mode, limit, `${Name}: ${label}`);
        return { root, value: () => ({ userId, ...value() }) };
    });
    const own = () => editors.map(({ value }) => value());
    /** By user. */
    const saved = new Map(own().map(limit => [limit.userId, JSON.stringify(limit)]));
    return {
        global: globalEditor.root,
        own: editors.map(({ root }) => root),
        value: (): KindLimits => ({
            global: globalEditor.value().limit,
            users: own().filter(limit => JSON.stringify(limit) !== saved.get(limit.userId)),
        }),
        onSaved: (sent: KindLimits) => sent.users.forEach(limit => saved.set(limit.userId, JSON.stringify(limit))),
    };
}

/**
 * The numbers only show, and only count, with the mode "Custom".
 * @param name For those who can't see which row it is in.
 */
function limitEditor(
    label: string, countLabel: string, options: [mode: UserLimitMode, label: string][], mode: UserLimitMode, limit: RequestLimit | null, name = label) {
    const modes = select(options, mode);
    modes.ariaLabel = name;
    const count = numberInput(limit?.count ?? 5, 0);
    const days = numberInput(limit?.days ?? 7, 1);
    const numbers = element('div', 'hopparrLimitNumbers', field(countLabel, count), field(texts().days, days));
    const isCustom = () => modes.value === 'Custom';
    const update = () => {
        numbers.classList.toggle('hide', !isCustom());
        // A hidden field must not keep the form from being saved.
        for (const number of [count, days]) {
            number.required = isCustom();
            number.disabled = !isCustom();
        }
    };
    modes.addEventListener('change', update);
    update();
    return {
        root: element('div', 'hopparrLimitEditor', field(label, modes), numbers),
        value: () => ({ mode: modes.value as UserLimitMode, limit: isCustom() ? { count: count.valueAsNumber, days: days.valueAsNumber } : null }),
    };
}

function userRow(name: string, ...content: Node[]) {
    const avatar = element('span', 'hp-avatar', [...name][0]?.toUpperCase() ?? '');
    avatar.ariaHidden = 'true';
    return element('div', 'hopparrLimit', element('div', 'hopparrUser', avatar, element('span', 'hopparrUserName', name)), ...content);
}

/** Jellyfin writes IDs without dashes, the container with them. */
const dashed = (id: string) => id.replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5');
