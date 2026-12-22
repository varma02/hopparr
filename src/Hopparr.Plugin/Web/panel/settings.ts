import { element } from '../dom';
import { type DiscordView, get, type LibraryView, post, put, saveSettings, sendDiscordTest, type ServerSettings, type SiteView } from './api';
import { type Configuration, saveConfiguration, savedConfiguration, testConnection } from './connection';
import { actionButton, field, form, input, loadedSection, numberInput, run, type Section } from './forms';
import { texts } from './texts';

/** The connection stays usable when the container can't be reached; the rest needs the container. */
export function settingsSection(onChange: () => void): Section {
    const container = loadedSection(() => containerSettings(onChange));
    const connection = loadedSection(async () => [connectionForm(await savedConfiguration(), () => {
        container.open();
        onChange();
    })]);
    return {
        root: element('div', '', connection.root, container.root),
        open: () => {
            connection.open();
            container.open();
        },
    };
}

function connectionForm(saved: Configuration, onSave: () => void) {
    const url = input('url', texts().containerUrl, saved.ContainerUrl);
    const secret = input('password', texts().secret, saved.Secret);
    secret.autocomplete = 'new-password';
    url.required = secret.required = true;
    const typed = () => ({ ContainerUrl: url.value.trim(), Secret: secret.value });
    const result = element('p', '');
    result.role = 'status';
    return form(texts().connection, texts().save,
        async () => {
            await saveConfiguration(typed());
            Dashboard.alert(texts().saved);
            onSave();
        },
        field(url, texts().containerUrlHelp),
        field(secret, texts().secretHelp),
        actionButton(texts().testConnection, async () => {
            result.textContent = texts().connections[await testConnection(typed())];
        }),
        result);
}

async function containerSettings(onChange: () => void) {
    const [site, discord, settings, library] = await Promise.all([
        get<SiteView>('site'), get<DiscordView>('discord'), get<ServerSettings>('settings'), get<LibraryView>('library'),
    ]);
    return [...siteForms(site, onChange), discordForm(discord, onChange), retryForm(settings), libraryPart(library)];
}

function siteForms(site: SiteView, onChange: () => void) {
    const status = element('p', '');
    const userName = input('text', texts().userName, site.userName ?? '');
    userName.autocomplete = 'off';
    userName.required = true;
    const password = input('password', texts().password);
    password.autocomplete = 'new-password';
    password.required = true;
    const code = input('text', texts().twoFactorCode);
    code.autocomplete = 'one-time-code';
    code.inputMode = 'numeric';

    const show = (changed: SiteView) => {
        status.textContent = changed.userName === null ? texts().credentialsMissing : texts().siteStatuses[changed.status];
    };
    show(site);

    return [
        form('nCore', texts().save,
            async () => {
                show(await put<SiteView>('site/credentials', { userName: userName.value.trim(), password: password.value }));
                password.value = '';
                Dashboard.alert(texts().saved);
                onChange();
            },
            status,
            field(userName),
            field(password, texts().passwordHelp)),
        form(texts().siteLogin, texts().logIn,
            async () => {
                show(await post<SiteView>('site/login', { twoFactorCode: code.value.trim() || null }));
                code.value = '';
                Dashboard.alert(texts().loggedIn);
                onChange();
            },
            field(code, texts().twoFactorHelp)),
    ];
}

function discordForm(discord: DiscordView, onChange: () => void) {
    const webhook = input('url', texts().webhook);
    webhook.autocomplete = 'off';
    webhook.required = true;
    const state = element('p', '');
    const sendTest = actionButton(texts().sendTest, async () => {
        await sendDiscordTest();
        Dashboard.alert(texts().testSent);
    });
    const remove = actionButton(texts().removeWebhook, async () => {
        Dashboard.confirm(texts().webhookMissing, `${texts().removeWebhook}?`, isConfirmed => {
            if (isConfirmed) void run(remove, () => save(null));
        });
    });
    const show = ({ isWebhookSet }: DiscordView) => {
        state.textContent = isWebhookSet ? texts().webhookSet : texts().webhookMissing;
        sendTest.disabled = !isWebhookSet;
        remove.classList.toggle('hide', !isWebhookSet);
    };
    show(discord);
    const save = async (webhookUrl: string | null) => {
        show(await put<DiscordView>('discord', { webhookUrl }));
        webhook.value = '';
        Dashboard.alert(texts().saved);
        onChange();
    };
    return form('Discord', texts().save,
        () => save(webhook.value.trim()),
        state,
        field(webhook),
        element('div', 'hopparrButtons', sendTest, remove));
}

function retryForm(settings: ServerSettings) {
    const hours = numberInput(texts().retryHours, settings.retryHours, 1);
    hours.required = true;
    return form(texts().automaticSearch, texts().save,
        async () => {
            await saveSettings({ retryHours: hours.valueAsNumber });
            Dashboard.alert(texts().saved);
        },
        field(hours, texts().retryHoursHelp));
}

function libraryPart(library: LibraryView) {
    const result = element('p', '');
    const detail = element('p', 'secondary');
    const show = (checked: LibraryView) => {
        result.textContent = texts().libraryStatuses[checked.status];
        detail.textContent = checked.detail;
    };
    show(library);
    return element('div', 'hopparrForm',
        element('h2', 'sectionTitle', texts().library),
        result,
        detail,
        actionButton(texts().checkAgain, async () => show(await get<LibraryView>('library'))));
}
