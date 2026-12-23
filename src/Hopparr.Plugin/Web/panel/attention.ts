import { element } from '../dom';
import { type DiscordView, explain, get, type LibraryView, type SiteView } from './api';
import { savedConfiguration, testConnection } from './connection';
import { texts } from './texts';
import { icon } from './ui';

/** The problems only the admin can solve, shown above every tab. */
export function attentionList(openSettings: () => void) {
    const root = element('div', 'hopparrAlerts');
    let latest = 0;
    const refresh = async () => {
        const mine = ++latest;
        const problems = await findProblems().catch(async error => [await explain(error)]);
        // An earlier check may finish after a later one.
        if (mine !== latest) return;
        root.replaceChildren(...problems.map(problem => {
            const banner = element('button', 'hp-alert hp-warning hopparrAttention', icon('warning'), element('span', '', problem), icon('chevron_right'));
            banner.type = 'button';
            banner.addEventListener('click', openSettings);
            return banner;
        }));
    };
    return { root, refresh };
}

async function findProblems() {
    const connection = await testConnection(await savedConfiguration());
    if (connection !== 'Connected') return [texts().connections[connection]];

    const [site, discord, library] = await Promise.all([
        get<SiteView>('site'), get<DiscordView>('discord'), get<LibraryView>('library'),
    ]);
    const problems = [];
    if (site.userName === null) problems.push(texts().credentialsMissing);
    // Without them, a needed login is no problem of its own.
    if (site.status === 'LayoutChanged' || (site.status === 'LoginRequired' && site.userName !== null))
        problems.push(texts().siteStatuses[site.status]);
    if (library.status !== 'Ok') problems.push([texts().libraryStatuses[library.status], ...library.folder ? [`(${library.folder})`] : []].join(' '));
    if (!discord.isWebhookSet) problems.push(texts().webhookMissing);
    return problems;
}
