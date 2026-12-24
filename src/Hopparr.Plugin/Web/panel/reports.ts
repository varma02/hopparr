import type { ReportStatus } from '../api';
import { element } from '../dom';
import { posterOf, reportedTitle } from '../reports';
import { language } from '../texts';
import { type AdminReports, type AdminReportView, get, post } from './api';
import { actionButton, type Section } from './forms';
import { groupedList } from './groupedList';
import type { View } from './navigation';
import { texts } from './texts';
import { badge, button, type Color, fact, poster } from './ui';

const COLORS: Record<ReportStatus, Color> = { Open: 'warning', Resolved: 'success', Ignored: 'neutral' };

export function reportsSection(go: (view: View) => void, showCount: (open: number) => void): Section {
    const section = groupedList({
        load: async closed => {
            const { reports, hasMore } = await get<AdminReports>('reports', { closed: `${closed}` });
            return { items: reports, hasMore };
        },
        groups: (['openReports', 'closedReports'] as const).map(name => ({ name, heading: texts()[name] })),
        groupOf: ({ report }) => report.status === 'Open' ? 'openReports' : 'closedReports',
        idOf: ({ report }) => report.id,
        rowOf: (view, refresh) => reportRow(view, go, refresh),
        empty: { message: texts().noReports, icon: 'flag' },
        showCount,
    });
    // For the number on the tab, before it is opened.
    void section.refresh();
    return section;
}

function reportRow({ report, reporter }: AdminReportView, go: (view: View) => void, refresh: () => Promise<void>) {
    const { id, item, problem, message, status, createdAt } = report;
    const { tmdbId, title, year } = item;
    const link = element('a', '', reportedTitle(item));
    link.href = `#/details?id=${item.itemId}&serverId=${ApiClient.serverId()}`;
    const reportedAt = new Date(createdAt).toLocaleDateString(language(), { dateStyle: 'medium' });
    const close = async (action: 'resolve' | 'ignore') => {
        // Also when it was closed elsewhere, the list is outdated.
        await post(`reports/${id}/${action}`).finally(refresh);
    };
    return element('div', 'hp-list-row',
        poster(posterOf(item)),
        element('div', 'hopparrRowBody',
            element('div', 'hopparrRowTitle', link),
            element('div', 'hopparrBadges',
                badge(texts().problems[problem], 'info'),
                ...status === 'Open' ? [] : [badge(texts().reportStatuses[status], COLORS[status])]),
            ...message ? [element('div', 'hopparrMessage', message)] : [],
            element('div', 'hopparrFacts', fact('person', `${texts().reportedBy} ${reporter.userName} · ${reportedAt}`))),
        element('div', 'hopparrButtons', ...status !== 'Open' ? [] : [
            actionButton(texts().resolve, () => close('resolve'), 'hp-btn-primary', 'check'),
            ...tmdbId === null ? [] : [button(texts().searchManually,
                () => go({ tab: 'search', movie: { tmdbId, title, year, posterUrl: posterOf(item) } }), '', 'search')],
            actionButton(texts().ignore, () => close('ignore'), 'hp-btn-ghost', 'close'),
        ]));
}
