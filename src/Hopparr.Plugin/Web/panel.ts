import { element } from './dom';
import { attentionList } from './panel/attention';
import type { Section } from './panel/forms';
import { libraryMoviesSection } from './panel/libraryMovies';
import { librarySeriesSection } from './panel/librarySeries';
import { manualSearchSection } from './panel/manualSearch';
import { navigation, type View } from './panel/navigation';
import panelCss from './panel/panel.css' with { type: 'text' };
import { profileSection } from './panel/profile';
import { reportsSection } from './panel/reports';
import { requestsSection } from './panel/requests';
import { settingsSection } from './panel/settings';
import { type Tab, texts } from './panel/texts';
import { icon, problemAlert, toasts } from './panel/ui';
import { usersSection } from './panel/users';

const ICONS: Record<Tab, string> = {
    requests: 'inbox', reports: 'flag', search: 'search', movies: 'movie', series: 'tv', profile: 'high_quality', users: 'group',
    settings: 'settings',
};

/** Jellyfin calls this with the panel's page each time it is opened. */
export default function (page: HTMLElement) {
    const attention = attentionList(() => go({ tab: 'settings' }));
    const requestCount = tabCount();
    const reportCount = tabCount();
    const sections: Record<Tab, Section> = {
        requests: requestsSection(view => go(view), requestCount.show),
        reports: reportsSection(view => go(view), reportCount.show),
        search: manualSearchSection(view => go(view)),
        movies: libraryMoviesSection(view => go(view)),
        series: librarySeriesSection(view => go(view)),
        profile: profileSection(),
        users: usersSection(),
        settings: settingsSection(() => void attention.refresh()),
    };

    const tabs = Object.keys(sections) as Tab[];
    const counts: Partial<Record<Tab, HTMLElement>> = { requests: requestCount.root, reports: reportCount.root };
    let lastSearch: View = { tab: 'search' };
    const buttons = tabs.map(tab => {
        const created = element('button', 'hp-tab', icon(ICONS[tab]), texts().tabs[tab], ...counts[tab] ? [counts[tab]] : []);
        created.type = 'button';
        created.addEventListener('click', () => go(tab === 'search' ? lastSearch : { tab }));
        return created;
    });
    const go = navigation(page, view => {
        const opened = view.tab;
        if (opened === 'search') lastSearch = view;
        tabs.forEach((tab, i) => {
            buttons[i]!.ariaCurrent = `${tab === opened}`;
            sections[tab].root.classList.toggle('hide', tab !== opened);
        });
        // On a phone the tabs scroll sideways.
        buttons[tabs.indexOf(opened)]!.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        sections[opened].open(view);
        void attention.refresh();
    });

    const isScriptLoaded = document.querySelector('script[src*="Hopparr/main.js"]') !== null;
    page.querySelector('.hopparrPanelContent')!.append(
        element('style', '', panelCss),
        element('header', 'hopparrBrand', icon('playlist_add_check'), element('h1', '', 'Hopparr')),
        ...isScriptLoaded ? [] : [problemAlert(texts().scriptMissing)],
        attention.root,
        element('nav', 'hp-tabs hopparrTabs', ...buttons),
        ...tabs.map(tab => sections[tab].root),
        toasts);
}

/** On a tab: how much in it waits for the admin. */
function tabCount() {
    const root = element('span', 'hp-badge hp-warning hopparrCount hide');
    // The headings on the tab say the same in words.
    root.ariaHidden = 'true';
    return {
        root,
        show: (count: number) => {
            root.textContent = `${count}`;
            root.classList.toggle('hide', count === 0);
        },
    };
}
