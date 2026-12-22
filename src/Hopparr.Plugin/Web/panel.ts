import { element } from './dom';
import sharedCss from './hopparr.css' with { type: 'text' };
import { attentionList } from './panel/attention';
import type { Section } from './panel/forms';
import { librarySection } from './panel/library';
import { manualSearchSection } from './panel/manualSearch';
import panelCss from './panel/panel.css' with { type: 'text' };
import { profileSection } from './panel/profile';
import { requestsSection } from './panel/requests';
import { settingsSection } from './panel/settings';
import { type Tab, texts } from './panel/texts';
import { usersSection } from './panel/users';

/** Jellyfin calls this with the panel's page each time it is opened. */
export default function (page: HTMLElement) {
    const attention = attentionList(() => open('settings'));
    const manualSearch = manualSearchSection(() => open('requests'));
    const sections: Record<Tab, Section> = {
        requests: requestsSection(movie => {
            manualSearch.find(movie);
            open('search');
        }),
        search: manualSearch,
        library: librarySection(() => open('requests')),
        profile: profileSection(),
        users: usersSection(),
        settings: settingsSection(() => void attention.refresh()),
    };

    const tabs = Object.keys(sections) as Tab[];
    const buttons = tabs.map(tab => {
        const created = element('button', 'emby-button emby-tab-button', texts().tabs[tab]);
        created.type = 'button';
        created.addEventListener('click', () => open(tab));
        return created;
    });
    const open = (opened: Tab) => {
        tabs.forEach((tab, i) => {
            buttons[i]!.classList.toggle('emby-tab-button-active', tab === opened);
            sections[tab].root.classList.toggle('hide', tab !== opened);
        });
        // On a phone the tabs scroll sideways.
        buttons[tabs.indexOf(opened)]!.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        sections[opened].open();
        void attention.refresh();
    };

    const isScriptLoaded = document.querySelector('script[src*="Hopparr/main.js"]') !== null;
    page.querySelector('.content-primary')!.append(
        // Its own copy: without File Transformation, the script that normally adds these styles is missing.
        element('style', '', sharedCss, panelCss),
        ...isScriptLoaded ? [] : [element('p', 'infoBanner', texts().scriptMissing)],
        attention.root,
        element('div', 'hopparrTabs', ...buttons),
        ...tabs.map(tab => sections[tab].root));
    open('requests');
}
