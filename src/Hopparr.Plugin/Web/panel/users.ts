import { element } from '../dom';
import { get, put, type RequestLimit, saveSettings, type ServerSettings, type UserLimit, type UserLimitMode } from './api';
import { field, form, loadedSection, numberInput, select } from './forms';
import { texts } from './texts';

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
        return { userId, root: editor.root, value: editor.value, saved: JSON.stringify(editor.value()) };
    });
    const administrators = users.filter(user => user.Policy.IsAdministrator).map(user =>
        element('p', '', `${user.Name}: ${texts().administrator}`));

    return [form(texts().globalLimit, texts().save,
        async () => {
            await saveSettings({ globalLimit: global.value().limit });
            for (const editor of editors) {
                const value = JSON.stringify(editor.value());
                if (value === editor.saved) continue;
                await put('users/limits', { userId: editor.userId, ...editor.value() });
                editor.saved = value;
            }
            Dashboard.alert(texts().saved);
        },
        element('p', 'fieldDescription', texts().globalLimitHelp),
        global.root,
        element('h2', 'sectionTitle', texts().tabs.users),
        ...editors.map(editor => editor.root),
        ...administrators)];
});

/** The numbers only show, and only count, with the mode "Custom". */
function limitEditor<M extends UserLimitMode>(label: string, options: [mode: M, label: string][], mode: M, limit: RequestLimit | null) {
    const modes = select(label, options, mode);
    const movies = numberInput(texts().movies, limit?.movies ?? 5, 0);
    const days = numberInput(texts().days, limit?.days ?? 7, 1);
    const numbers = element('div', 'hopparrLimitNumbers', field(movies), field(days));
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
        root: element('div', 'hopparrLimit', field(modes), numbers),
        value: () => ({
            mode: modes.value as M,
            limit: isCustom() ? { movies: movies.valueAsNumber, days: days.valueAsNumber } : null,
        }),
    };
}

/** Jellyfin writes IDs without dashes, the container with them. */
const dashed = (id: string) => id.replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5');
