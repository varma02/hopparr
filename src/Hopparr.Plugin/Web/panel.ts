import { element } from './dom';
import { attentionList } from './panel/attention';
import type { Section } from './panel/forms';
import { librarySection } from './panel/library';
import { manualSearchSection } from './panel/manualSearch';
import panelCss from './panel/panel.css' with { type: 'text' };
import { profileSection } from './panel/profile';
import { requestsSection } from './panel/requests';
import { settingsSection } from './panel/settings';
import { type Tab, texts } from './panel/texts';
import { icon, problemAlert, toasts } from './panel/ui';
import { usersSection } from './panel/users';

const ICONS: Record<Tab, string> = {
    requests: 'inbox', search: 'search', library: 'movie', profile: 'high_quality', users: 'group', settings: 'settings',
};

/** Jellyfin calls this with the panel's page each time it is opened. */
export default function (page: HTMLElement) {
    const attention = attentionList(() => open('settings'));
    const manualSearch = manualSearchSection(() => open('requests'), () => open('library'));
    // The headings on the tab say the same in words.
    const count = element('span', 'hp-badge hp-warning hopparrCount hide');
    count.ariaHidden = 'true';
    const sections: Record<Tab, Section> = {
        requests: requestsSection(movie => {
            manualSearch.find(movie);
            open('search');
        }, needAdmin => {
            count.textContent = `${needAdmin}`;
            count.classList.toggle('hide', needAdmin === 0);
        }),
        search: manualSearch,
        library: librarySection((movie, version) => {
            manualSearch.replace(movie, version);
            open('search');
        }),
        profile: profileSection(),
        users: usersSection(),
        settings: settingsSection(() => void attention.refresh()),
    };

    const tabs = Object.keys(sections) as Tab[];
    const buttons = tabs.map(tab => {
        const created = element('button', 'hp-tab', icon(ICONS[tab]), texts().tabs[tab], ...tab === 'requests' ? [count] : []);
        created.type = 'button';
        created.addEventListener('click', () => open(tab));
        return created;
    });
    const open = (opened: Tab) => {
        tabs.forEach((tab, i) => {
            buttons[i]!.ariaCurrent = `${tab === opened}`;
            sections[tab].root.classList.toggle('hide', tab !== opened);
        });
        // On a phone the tabs scroll sideways.
        buttons[tabs.indexOf(opened)]!.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        sections[opened].open();
        void attention.refresh();
    };

    const isScriptLoaded = document.querySelector('script[src*="Hopparr/main.js"]') !== null;
    page.querySelector('.hopparrPanelContent')!.append(
        element('style', '', panelCss),
        element('header', 'hopparrBrand', icon('playlist_add_check'), element('h1', '', 'Hopparr')),
        ...isScriptLoaded ? [] : [problemAlert(texts().scriptMissing)],
        attention.root,
        element('nav', 'hp-tabs hopparrTabs', ...buttons),
        ...tabs.map(tab => sections[tab].root),
        toasts);
    open('requests');
}
