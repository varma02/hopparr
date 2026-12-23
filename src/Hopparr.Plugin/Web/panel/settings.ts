import { element } from '../dom';
import { type DiscordView, get, type LibraryView, post, put, saveSettings, sendDiscordTest, type ServerSettings, type SiteView } from './api';
import { type Configuration, saveConfiguration, savedConfiguration, testConnection } from './connection';
import { actionButton, checkbox, field, form, input, loadedSection, numberInput, select } from './forms';
import { languageName } from './languages';
import { texts, TRANSLATIONS } from './texts';
import { alert, card, confirmed, toast } from './ui';

/** The connection stays usable when the container can't be reached; the rest needs the container. */
export function settingsSection(onChange: () => void) {
    const container = loadedSection(() => containerSettings(onChange));
    const connection = loadedSection(async () => [connectionForm(await savedConfiguration(), () => {
        container.open();
        onChange();
    })]);
    return {
        root: element('div', 'hopparrSettings', connection.root, container.root),
        open: () => {
            connection.open();
            container.open();
        },
    };
}

/** How things are now, with a dot in the color of good or bad. */
function statusLine() {
    const root = element('p', 'hp-status');
    root.role = 'status';
    const show = (message: string, isGood: boolean) => {
        root.textContent = message;
        root.classList.toggle('hp-success', isGood);
        root.classList.toggle('hp-error', !isGood);
    };
    return { root, show };
}

function connectionForm(saved: Configuration, onSave: () => void) {
    const url = input('url', saved.ContainerUrl);
    const secret = input('password', saved.Secret);
    secret.autocomplete = 'new-password';
    url.required = secret.required = true;
    const typed = () => ({ ContainerUrl: url.value.trim(), Secret: secret.value });
    const result = statusLine();
    return form('lan', texts().connection, texts().save,
        async () => {
            await saveConfiguration(typed());
            toast(texts().saved);
            onSave();
        },
        [field(texts().containerUrl, url, texts().containerUrlHelp), field(texts().secret, secret, texts().secretHelp), result.root],
        [actionButton(texts().testConnection, async () => {
            const connection = await testConnection(typed());
            result.show(texts().connections[connection], connection === 'Connected');
        })]);
}

async function containerSettings(onChange: () => void) {
    const [site, discord, settings, library, encoding] = await Promise.all([
        get<SiteView>('site'), get<DiscordView>('discord'), get<ServerSettings>('settings'), get<LibraryView>('library'), encodingOptions(),
    ]);
    return [siteForm(site, onChange), discordForm(discord, settings, onChange), retryForm(settings), denialForm(settings), watchingForm(settings, encoding), torrentForm(settings), libraryPart(library)];
}

function siteForm(site: SiteView, onChange: () => void) {
    let savedName: string | null;
    const status = statusLine();
    const userName = input('text', site.userName ?? '');
    userName.autocomplete = 'off';
    userName.required = true;
    const password = input('password');
    password.autocomplete = 'new-password';
    const passwordField = field(texts().password, password, texts().passwordHelp);
    const code = input('text');
    code.autocomplete = 'one-time-code';
    code.inputMode = 'numeric';

    /** The saved password only fits the saved user name. */
    const askForPassword = () => {
        password.required = userName.value.trim() !== savedName;
        passwordField.lastElementChild!.classList.toggle('hide', password.required);
    };
    userName.addEventListener('input', askForPassword);
    const show = (current: SiteView) => {
        savedName = current.userName;
        askForPassword();
        if (savedName === null) status.show(texts().credentialsMissing, false);
        else status.show(texts().siteStatuses[current.status], current.status === 'Ok');
    };
    show(site);

    return form('travel_explore', 'nCore', texts().logIn,
        async () => {
            try {
                if (password.value) show(await put<SiteView>('site/credentials', { userName: userName.value.trim(), password: password.value }));
                show(await post<SiteView>('site/login', { twoFactorCode: code.value.trim() || null }));
                password.value = '';
                toast(texts().loggedIn);
            } catch (error) {
                // The error itself says more than one about asking for the status.
                await get<SiteView>('site').then(show, () => {});
                throw error;
            } finally {
                // It can be used only once.
                code.value = '';
                onChange();
            }
        },
        [status.root, field(texts().userName, userName), passwordField, field(texts().twoFactorCode, code, texts().twoFactorHelp)]);
}

function discordForm(discord: DiscordView, settings: ServerSettings, onChange: () => void) {
    const webhook = input('url');
    webhook.autocomplete = 'off';
    const state = statusLine();
    const sendTest = actionButton(texts().sendTest, async () => {
        await sendDiscordTest();
        toast(texts().testSent);
    });
    const remove = actionButton(texts().removeWebhook, async () => {
        if (await confirmed(`${texts().removeWebhook}?`, [element('p', '', texts().webhookMissing)], texts().removeWebhook, 'error')) {
            await saveWebhook(null);
            toast(texts().saved);
        }
    }, 'hp-btn-ghost hp-error');
    const show = ({ isWebhookSet }: DiscordView) => {
        state.show(isWebhookSet ? texts().webhookSet : texts().webhookMissing, isWebhookSet);
        sendTest.disabled = !isWebhookSet;
        remove.classList.toggle('hide', !isWebhookSet);
    };
    show(discord);
    const saveWebhook = async (webhookUrl: string | null) => {
        show(await put<DiscordView>('discord', { webhookUrl }));
        webhook.value = '';
        onChange();
    };
    const messageLanguage = select(TRANSLATIONS.map(code => [code, languageName(code)]), settings.alertLanguage);
    const missingDays = numberInput(settings.missingEpisodeDays, 1);
    missingDays.required = true;
    return form('notifications', 'Discord', texts().save,
        async () => {
            const typed = webhook.value.trim();
            if (typed) await saveWebhook(typed);
            await saveSettings({ alertLanguage: messageLanguage.value, missingEpisodeDays: missingDays.valueAsNumber });
            toast(texts().saved);
        },
        [state.root, field(texts().webhook, webhook), field(texts().alertLanguage, messageLanguage),
            field(texts().missingEpisodeDays, missingDays, texts().missingEpisodeDaysHelp)],
        [sendTest, remove]);
}

function retryForm(settings: ServerSettings) {
    const hours = numberInput(settings.retryHours, 1);
    hours.required = true;
    return form('schedule', texts().automaticSearch, texts().save,
        async () => {
            await saveSettings({ retryHours: hours.valueAsNumber });
            toast(texts().saved);
        },
        [field(texts().retryHours, hours, texts().retryHoursHelp)]);
}

function denialForm(settings: ServerSettings) {
    const days = numberInput(settings.denialDays, 0);
    days.max = '36500';
    return form('block', texts().deniedRequests, texts().save,
        async () => {
            await saveSettings({ denialDays: days.value === '' ? null : days.valueAsNumber });
            toast(texts().saved);
        },
        [field(texts().denialDays, days, texts().denialDaysHelp)]);
}

/** Jellyfin's own options for converting movies; only what Hopparr needs. */
interface EncodingOptions {
    EnableThrottling: boolean;
    EnableSegmentDeletion: boolean;
}

const encodingOptions = () => ApiClient.getNamedConfiguration<EncodingOptions>('encoding');

function watchingForm(settings: ServerSettings, encoding: EncodingOptions) {
    const percent = numberInput(settings.watchablePercent, 1);
    percent.max = '99';
    let readsAhead = !encoding.EnableThrottling || !encoding.EnableSegmentDeletion;
    const warning = element('div', 'hopparrStack',
        alert(texts().readsAhead, 'warning', 'warning'),
        actionButton(texts().turnOnInJellyfin, async () => {
            await ApiClient.updateNamedConfiguration('encoding', { ...await encodingOptions(), EnableThrottling: true, EnableSegmentDeletion: true });
            readsAhead = false;
            showWarning(settings);
            toast(texts().turnedOnInJellyfin);
        }));
    const showWarning = ({ watchablePercent }: ServerSettings) => warning.classList.toggle('hide', !readsAhead || watchablePercent === null);
    showWarning(settings);
    return form('play_circle', texts().watching, texts().save,
        async () => {
            showWarning(await saveSettings({ watchablePercent: percent.value === '' ? null : percent.valueAsNumber }));
            toast(texts().saved);
        },
        [field(texts().watchablePercent, percent, texts().watchablePercentHelp), warning]);
}

function torrentForm(settings: ServerSettings) {
    const reconnects = checkbox(texts().reconnectsFaster, texts().reconnectsFasterHelp);
    reconnects.input.checked = settings.addsUnreachablePeer;
    return form('swap_vert', 'qBittorrent', texts().save,
        async () => {
            await saveSettings({ addsUnreachablePeer: reconnects.input.checked });
            toast(texts().saved);
        },
        [reconnects.root]);
}

function libraryPart(library: LibraryView) {
    const result = statusLine();
    const detail = element('p', 'hopparrPath');
    const show = (checked: LibraryView) => {
        result.show(texts().libraryStatuses[checked.status], checked.status === 'Ok');
        detail.textContent = [checked.folder, checked.detail].filter(Boolean).join(': ');
    };
    show(library);
    const root = card('folder', texts().library,
        result.root,
        detail,
        element('div', 'hp-card-actions', actionButton(texts().checkAgain, async () => show(await get<LibraryView>('library')))));
    root.classList.add('hopparrForm');
    return root;
}
