import type { ReportStatus } from '../api';
import { element } from '../dom';
import { posterOf, reportedTitle } from '../reports';
import { language } from '../texts';
import { type AdminReports, type AdminReportView, explain, get, post } from './api';
import { actionButton, type Section, whileShown } from './forms';
import { keptRows, listEnd, place } from './longList';
import type { View } from './navigation';
import { fact } from './releases';
import { texts } from './texts';
import { badge, button, type Color, emptyState, list, poster, problemAlert } from './ui';

/** How many more closed reports are loaded each time the admin comes near the end. */
const STEP = 50;
const COLORS: Record<ReportStatus, Color> = { Open: 'warning', Resolved: 'success', Ignored: 'neutral' };

export function reportsSection(go: (view: View) => void, showCount: (open: number) => void): Section {
    const problems = element('div', 'hopparrAlerts');
    const content = element('div', 'hopparrStack');
    const root = element('div', 'hopparrStack', problems, content);
    const groups = (['openReports', 'closedReports'] as const).map(name =>
        ({ isOpen: name === 'openReports', heading: element('h2', 'hopparrHeading', texts()[name]), rows: list() }));
    let closed = STEP;
    let latest = 0;

    const load = async () => {
        const mine = ++latest;
        const answer = await get<AdminReports>('reports', { closed: `${closed}` });
        // An earlier answer may arrive after a later one, and have fewer.
        if (mine === latest) draw(answer);
    };
    const refresh = () => load().catch(async error => problems.replaceChildren(problemAlert(await explain(error))));
    const end = listEnd(() => {
        closed += STEP;
        return load();
    });

    const draw = ({ reports, hasMore }: AdminReports) => {
        const isOpen = ({ report }: AdminReportView) => report.status === 'Open';
        const filled = groups.filter(group => {
            place(group.rows, reports.filter(view => isOpen(view) === group.isOpen).map(rowOf));
            return group.rows.hasChildNodes();
        });
        problems.replaceChildren();
        place(content, filled.length > 0 ? [...filled.flatMap(({ heading, rows }) => [heading, rows]), end.root] : [emptyState(texts().noReports, 'flag')]);
        end.update(hasMore);
        showCount(reports.filter(isOpen).length);
    };

    const rowOf = keptRows((view: AdminReportView) => view.report.id, ({ report, reporter }) => {
        const { item, problem, message, status, createdAt } = report;
        const title = element('a', '', reportedTitle(item));
        title.href = `#/details?id=${item.itemId}&serverId=${ApiClient.serverId()}`;
        const reportedAt = new Date(createdAt).toLocaleDateString(language(), { dateStyle: 'medium' });
        return element('div', 'hp-list-row',
            poster(posterOf(item)),
            element('div', 'hopparrRowBody',
                element('div', 'hopparrRowTitle', title),
                element('div', 'hopparrBadges',
                    badge(texts().problems[problem], 'info'),
                    ...status === 'Open' ? [] : [badge(texts().reportStatuses[status], COLORS[status])]),
                ...message ? [element('div', 'hopparrMessage', message)] : [],
                element('div', 'hopparrFacts', fact('person', `${texts().reportedBy} ${reporter.userName} · ${reportedAt}`))),
            element('div', 'hopparrButtons', ...status === 'Open' ? buttonsOf({ report, reporter }) : []));
    });

    const buttonsOf = ({ report: { id, item } }: AdminReportView) => {
        const close = async (action: 'resolve' | 'ignore') => {
            // Also when it was closed elsewhere, the list is outdated.
            await post(`reports/${id}/${action}`).finally(refresh);
        };
        const { tmdbId, title, year } = item;
        return [
            actionButton(texts().resolve, () => close('resolve'), 'hp-btn-primary', 'check'),
            ...tmdbId === null ? [] : [button(texts().searchManually,
                () => go({ tab: 'search', movie: { tmdbId, title, year, posterUrl: posterOf(item) } }), '', 'search')],
            actionButton(texts().ignore, () => close('ignore'), 'hp-btn-ghost', 'close'),
        ];
    };

    // For the number on the tab, before it is opened.
    void refresh();
    return { root, open: whileShown(root, refresh) };
}
