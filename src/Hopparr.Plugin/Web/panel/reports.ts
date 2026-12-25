import type { ReportedItem, ReportStatus } from '../api';
import { element } from '../dom';
import { posterOf, reportedTitle } from '../reports';
import { language } from '../texts';
import { seasonName } from '../titles';
import { type AdminReports, type AdminReportView, get, post, type ScanFinding } from './api';
import { episodeNames } from './episodes';
import { fixAll, fixButton, fixState, folderNames, isBeingFixed } from './fixes';
import { actionButton, type Section } from './forms';
import { groupedList } from './groupedList';
import type { View } from './navigation';
import { scanCard } from './scan';
import { texts } from './texts';
import { badge, button, type Color, fact, poster } from './ui';

const COLORS: Record<ReportStatus, Color> = { Open: 'warning', Resolved: 'success', Ignored: 'neutral' };

/** What only the scan finds, in the order of the list. */
const SCANNED = ['NoMedia', 'Quality', 'WrongTitle', 'MissingEpisodes', 'MissingSeasons', 'Folder'] as const;

type Group = 'reported' | typeof SCANNED[number] | 'closed';

const groupOf = ({ report: { status, problem }, finding }: AdminReportView): Group =>
    status !== 'Open' ? 'closed' : finding ? problem as typeof SCANNED[number] : 'reported';

export function reportsSection(go: (view: View) => void, showCount: (open: number) => void): Section {
    const scan = scanCard(() => section.refresh());
    const section = groupedList({
        load: async closed => {
            // Before the reports, so that these have everything of a scan that is done.
            await scan.update();
            const { reports, hasMore } = await get<AdminReports>('reports', { closed: `${closed}` });
            return { items: reports, hasMore };
        },
        groups: [
            { name: 'reported', heading: texts().openReports, isWaiting: true },
            ...SCANNED.map(problem => ({
                name: problem,
                heading: texts().problems[problem],
                isWaiting: true,
                actions: (reports: AdminReportView[], refresh: () => Promise<void>) => fixAll(problem, reports, refresh),
            })),
            { name: 'closed', heading: texts().closedReports },
        ],
        groupOf,
        idOf: ({ report }) => report.id,
        rowOf: (view, refresh) => reportRow(view, go, refresh),
        empty: { message: texts().noReports, icon: 'flag' },
        showCount,
    });
    // For the number on the tab, before it is opened.
    void section.refresh();
    return { root: element('div', 'hopparrStack', scan.root, section.root), open: section.open };
}

function reportRow(view: AdminReportView, go: (view: View) => void, refresh: () => Promise<void>) {
    const { report, reporter, finding } = view;
    const { id, item, problem, message, status, createdAt } = report;
    const release = placeToSearch(item, finding);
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
            ...finding ? findingDetails(problem, finding) : [],
            ...status === 'Open' ? fixState(view) : [],
            element('div', 'hopparrFacts', reporter
                ? fact('person', `${texts().reportedBy} ${reporter.userName} · ${reportedAt}`)
                : fact('search', `${texts().foundByScan} · ${reportedAt}`))),
        element('div', 'hopparrButtons', ...status !== 'Open' ? [] : [
            // A scan resolves what it has found by itself.
            ...finding ? fixButton(view, refresh) : [actionButton(texts().resolve, () => close('resolve'), 'hp-btn-primary', 'check')],
            ...release ? [button(texts().searchManually, () => go({ tab: 'search', ...release }), '', 'search')] : [],
            ...isBeingFixed(view) ? [] : [actionButton(texts().ignore, () => close('ignore'), 'hp-btn-ghost', 'close')],
        ]));
}

/** Null when it isn't known which movie or series it is. */
function placeToSearch(item: ReportedItem, finding: ScanFinding | null): Omit<View, 'tab'> | null {
    const { tmdbId, tvdbId, imdbId, title, year } = item;
    const posterUrl = posterOf(item);
    if (tmdbId) return { movie: { tmdbId, title, year, posterUrl } };
    // Of several missing seasons, the first one.
    const season = item.season ?? finding?.numbers[0];
    return tvdbId && season ? { series: { tvdbId, imdbId, title, year, posterUrl }, season } : null;
}

function findingDetails(problem: AdminReportView['report']['problem'], { numbers, files, rejections, folder, blocked }: ScanFinding) {
    const missing = problem === 'MissingSeasons' ? numbers.map(seasonName).join(', ') : episodeNames(numbers);
    const explanation = problem === 'WrongTitle' ? texts().anotherTitle : rejections.map(reason => texts().rejections[reason]).join(', ');
    return [
        ...[missing, explanation].filter(Boolean).map(line => element('div', 'hopparrMessage', line)),
        ...folder ? folderNames(files, folder) : files.map(file => element('div', 'hopparrPath', file)),
        ...blocked.flatMap(({ path, reason }) => [element('div', 'hopparrMessage', texts().folderObstacles[reason]), element('div', 'hopparrPath', path)]),
    ];
}
