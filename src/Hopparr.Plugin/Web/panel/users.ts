import { element } from '../dom';
import { get, put, type RequestLimit, saveSettings, type ServerSettings, type UserLimit, type UserLimitMode } from './api';
import { field, loadedSection, longForm, numberInput, select } from './forms';
import { texts } from './texts';
import { badge, card, toast } from './ui';

const MODES: UserLimitMode[] = ['Global', 'Custom', 'Unlimited', 'Blocked'];

export const usersSection = () => loadedSection(async () => {
    const [users, settings, limits] = await Promise.all([
        ApiClient.getUsers(), get<ServerSettings>('settings'), get<UserLimit[]>('users/limits'),
    ]);

    const global = limitEditor(texts().limit, [['Unlimited', texts().noLimit], ['Custom', texts().limited]],
        settings.globalLimit ? 'Custom' : 'Unlimited', settings.globalLimit);
    const editors = users.filter(user => !user.Policy.IsAdministrator).map(user => {
        const userId = dashed(user.Id);
        const own = limits.find(limit => limit.userId === userId) ?? { mode: 'Global', limit: null };
        const editor = limitEditor(user.Name, MODES.map(mode => [mode, texts().limitModes[mode]]), own.mode, own.limit);
        return { userId, root: element('div', 'hopparrLimit', avatar(user.Name), ...editor.fields), value: editor.value, saved: JSON.stringify(editor.value()) };
    });
    const administrators = users.filter(user => user.Policy.IsAdministrator).map(user =>
        element('div', 'hopparrLimit', avatar(user.Name), element('span', 'hopparrUserName', user.Name), badge(texts().administrator)));

    return [longForm(
        async () => {
            await saveSettings({ globalLimit: global.value().limit });
            for (const editor of editors) {
                const value = JSON.stringify(editor.value());
                if (value === editor.saved) continue;
                await put('users/limits', { userId: editor.userId, ...editor.value() });
                editor.saved = value;
            }
            toast(texts().saved);
        },
        card('speed', texts().globalLimit,
            element('p', 'hopparrHelp', texts().globalLimitHelp),
            element('div', 'hopparrLimit', ...global.fields)),
        card('group', texts().tabs.users, ...editors.map(editor => editor.root), ...administrators))];
});

/** The numbers only show, and only count, with the mode "Custom". */
function limitEditor<M extends UserLimitMode>(label: string, options: [mode: M, label: string][], mode: M, limit: RequestLimit | null) {
    const modes = select(options, mode);
    const movies = numberInput(limit?.movies ?? 5, 0);
    const days = numberInput(limit?.days ?? 7, 1);
    const numbers = element('div', 'hopparrLimitNumbers', field(texts().movies, movies), field(texts().days, days));
    const isCustom = () => modes.value === 'Custom';
    const update = () => {
        numbers.classList.toggle('hide', !isCustom());
        // A hidden field must not keep the form from being saved.
        for (const number of [movies, days]) {
            number.required = isCustom();
            number.disabled = !isCustom();
        }
    };
    modes.addEventListener('change', update);
    update();
    return {
        fields: [field(label, modes), numbers],
        value: () => ({
            mode: modes.value as M,
            limit: isCustom() ? { movies: movies.valueAsNumber, days: days.valueAsNumber } : null,
        }),
    };
}

function avatar(name: string) {
    const created = element('span', 'hp-avatar', [...name][0]?.toUpperCase() ?? '');
    created.ariaHidden = 'true';
    return created;
}

/** Jellyfin writes IDs without dashes, the container with them. */
const dashed = (id: string) => id.replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5');
