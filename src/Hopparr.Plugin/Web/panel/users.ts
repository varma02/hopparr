import { element } from '../dom';
import {
    get, put, type RequestLimit, saveSettings, type SeasonLimit, type ServerSettings, type UserLimit, type UserLimitMode,
} from './api';
import { field, loadedSection, longForm, numberInput, select } from './forms';
import { texts } from './texts';
import { badge, card, toast } from './ui';

const MODES: UserLimitMode[] = ['Global', 'Custom', 'Unlimited', 'Blocked'];

/** Movies and series have separate limits, which only differ in what they count. */
interface Kind<L extends RequestLimit | SeasonLimit> {
    /** Of the users' own limits. */
    path: string;
    label: string;
    countLabel: string;
    countOf: (limit: L) => number;
    limitOf: (count: number, days: number) => L;
}

export const usersSection = () => loadedSection(async () => {
    const movies: Kind<RequestLimit> = {
        path: 'users/limits', label: texts().movies, countLabel: texts().movieCount,
        countOf: limit => limit.movies, limitOf: (movies, days) => ({ movies, days }),
    };
    const series: Kind<SeasonLimit> = {
        path: 'users/series-limits', label: texts().series, countLabel: texts().seasonCount,
        countOf: limit => limit.seasons, limitOf: (seasons, days) => ({ seasons, days }),
    };
    const [users, settings, ownMovies, ownSeries] = await Promise.all([
        ApiClient.getUsers(), get<ServerSettings>('settings'), userLimits(movies), userLimits(series),
    ]);

    const [globalMovies, globalSeries] = [globalLimit(movies, settings.globalLimit), globalLimit(series, settings.globalSeriesLimit)];
    const editors = users.filter(user => !user.Policy.IsAdministrator).map(user => {
        const limits = [ownMovies(user.Id, user.Name), ownSeries(user.Id, user.Name)];
        return { limits, root: userRow(user.Name, ...limits.map(limit => limit.root)) };
    });
    const administrators = users.filter(user => user.Policy.IsAdministrator).map(user => userRow(user.Name, badge(texts().administrator)));

    return [longForm(
        async () => {
            await saveSettings({ globalLimit: globalMovies.value().limit, globalSeriesLimit: globalSeries.value().limit });
            for (const limit of editors.flatMap(editor => editor.limits)) await limit.save();
            toast(texts().saved);
        },
        card('speed', texts().globalLimit,
            element('p', 'hopparrHelp', texts().globalLimitHelp),
            element('div', 'hopparrLimit', globalMovies.root, globalSeries.root)),
        card('group', texts().tabs.users, ...editors.map(editor => editor.root), ...administrators))];
});

const globalLimit = <L extends RequestLimit | SeasonLimit>(kind: Kind<L>, limit: L | null) =>
    limitEditor(kind, [['Unlimited', texts().noLimit], ['Custom', texts().limited]], limit ? 'Custom' : 'Unlimited', limit);

/** Makes the editor of a user's own limit, which is sent only when it was changed. */
async function userLimits<L extends RequestLimit | SeasonLimit>(kind: Kind<L>) {
    const known = await get<UserLimit<L>[]>(kind.path);
    return (id: string, name: string) => {
        const userId = dashed(id);
        const { mode, limit } = known.find(limit => limit.userId === userId) ?? { mode: 'Global', limit: null };
        const { root, value } = limitEditor(kind, MODES.map(mode => [mode, texts().limitModes[mode]]), mode, limit, `${name}: ${kind.label}`);
        let saved = JSON.stringify(value());
        const save = async () => {
            const now = JSON.stringify(value());
            if (now === saved) return;
            await put(kind.path, { userId, ...value() });
            saved = now;
        };
        return { root, save };
    };
}

/**
 * The numbers only show, and only count, with the mode "Custom".
 * @param name For those who can't see which row it is in.
 */
function limitEditor<L extends RequestLimit | SeasonLimit>(
    { label, countLabel, countOf, limitOf }: Kind<L>, options: [mode: UserLimitMode, label: string][], mode: UserLimitMode, limit: L | null, name = label) {
    const modes = select(options, mode);
    modes.ariaLabel = name;
    const count = numberInput(limit ? countOf(limit) : 5, 0);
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
        value: () => ({ mode: modes.value as UserLimitMode, limit: isCustom() ? limitOf(count.valueAsNumber, days.valueAsNumber) : null }),
    };
}

function userRow(name: string, ...content: Node[]) {
    const avatar = element('span', 'hp-avatar', [...name][0]?.toUpperCase() ?? '');
    avatar.ariaHidden = 'true';
    return element('div', 'hopparrLimit', element('div', 'hopparrUser', avatar, element('span', 'hopparrUserName', name)), ...content);
}

/** Jellyfin writes IDs without dashes, the container with them. */
const dashed = (id: string) => id.replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5');
