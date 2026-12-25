import { element } from '../dom';
import { reportedTitle } from '../reports';
import { fill } from '../texts';
import { type AdminReportView, type FixPreview, get, type OldVersions, post } from './api';
import { actionButton, choice } from './forms';
import { texts } from './texts';
import { alert, fact, harmlessButton, modal } from './ui';

type Problem = AdminReportView['report']['problem'];

/** What Hopparr can solve by itself. Which movie or series it is has to be known, and at least one of its folders must not be blocked. */
const FIXABLE: Problem[] = ['NoMedia', 'Quality', 'MissingEpisodes', 'MissingSeasons', 'Folder'];
const canBeFixed = ({ report: { problem, item }, finding }: AdminReportView) =>
    finding !== null && FIXABLE.includes(problem) && (item.tmdbId ?? item.tvdbId) !== null && (problem !== 'Folder' || finding.folder !== null);

export const isBeingFixed = ({ fix }: AdminReportView) => fix === 'Waiting' || fix === 'Running';

const start = (reports: AdminReportView[], oldVersions: OldVersions) =>
    post('reports/fix', { reports: reports.map(({ report }) => report.id), oldVersions });

/** Empty when Hopparr cannot solve this, or is at it. */
export function fixButton(view: AdminReportView, refresh: () => Promise<void>) {
    if (!canBeFixed(view) || isBeingFixed(view)) return [];
    const { id, problem, item } = view.report;
    return [actionButton(texts().fix, async () => {
        if (problem !== 'Folder' && problem !== 'Quality') {
            await start([view], 'Keep').finally(refresh);
            return;
        }
        const preview = await get<FixPreview>(`reports/${id}/fix`);
        const title = `${texts().fix}: ${reportedTitle(item)}`;
        if (problem === 'Folder') confirmFolders(title, [view], renamed(view, preview), refresh);
        else chooseOldVersions(title, [view], warningsOf(preview), refresh);
    }, 'hp-btn-primary', 'build')];
}

/** For the heading of a kind of problems: how many are being fixed, and a button for the others. */
export function fixAll(problem: Problem, reports: AdminReportView[], refresh: () => Promise<void>) {
    const running = reports.filter(isBeingFixed).length;
    const others = reports.filter(view => canBeFixed(view) && !isBeingFixed(view));
    const title = `${texts().fixAll}: ${texts().problems[problem]}`;
    const confirm = async () => {
        if (problem === 'Folder') confirmFolders(title, others, [element('p', '', count(texts().fixAllFolders))], refresh);
        else if (problem === 'Quality') chooseOldVersions(title, others, [element('p', '', count(texts().fixAllDownloads)), alert(texts().realFilesLost, 'warning', 'warning')], refresh);
        else confirmation(title, [element('p', '', count(texts().fixAllDownloads))], texts().download, () => start(others, 'Keep'), refresh);
    };
    const count = (text: string) => fill(text, { count: `${others.length}` });
    return [
        ...running === 0 ? [] : [fact('hourglass_empty', fill(texts().fixesRunning, { count: `${running}` }))],
        ...others.length < 2 ? [] : [actionButton(texts().fixAll, confirm, '', 'build')],
    ];
}

function confirmation(title: string, content: Node[], label: string, work: () => Promise<unknown>, refresh: () => Promise<void>) {
    const dialog = modal();
    dialog.show(title, content, [
        harmlessButton(texts().cancel, dialog.close),
        actionButton(label, async () => {
            await work().finally(refresh);
            dialog.close();
        }, 'hp-btn-primary'),
    ]);
    void dialog.open();
}

const confirmFolders = (title: string, reports: AdminReportView[], content: Node[], refresh: () => Promise<void>) =>
    confirmation(title, [...content, element('p', 'hopparrHelp', texts().renameHelp)], texts().rename, () => start(reports, 'Keep'), refresh);

function chooseOldVersions(title: string, reports: AdminReportView[], content: Node[], refresh: () => Promise<void>) {
    const choices = (['DeleteTorrents', 'KeepTorrents', 'Keep'] as const).map(value => ({ value, ...choice('hopparrOldVersions', texts().oldVersions[value]) }));
    choices[0]!.input.checked = true;
    confirmation(title, [
        ...content,
        element('h3', 'hp-label', texts().oldVersionsQuestion),
        ...choices.map(({ root }) => root),
    ], texts().download, () => start(reports, choices.find(({ input }) => input.checked)!.value), refresh);
}

const warningsOf = ({ realFiles, staying }: FixPreview) => [
    ...realFiles.length === 0 ? [] : [alert(texts().realFilesLost, 'warning', 'warning'), paths(realFiles)],
    ...staying.length === 0 ? [] : [element('p', '', texts().versionsStay), paths(staying)],
];

const paths = (items: string[]) => element('ul', 'hopparrPath', ...items.map(item => element('li', '', item)));

/** The folders, and the files that get another name. Those that only move with their folder would be a long list for a series. */
function renamed({ finding }: AdminReportView, { moves }: FixPreview) {
    const nameOf = (path: string) => path.slice(path.lastIndexOf('/') + 1);
    const files = moves.filter(({ from, to }) => nameOf(from) !== nameOf(to));
    return [
        ...folderNames(finding!.files, finding!.folder!),
        ...files.length === 0 ? [] : [
            element('h3', 'hp-label', texts().renamedFiles),
            paths(files.map(({ from, to }) => `${nameOf(from)} → ${nameOf(to)}`)),
        ],
    ];
}

/** Which folders become which one. */
export const folderNames = (wrong: string[], right: string) => [
    ...wrong.map(folder => element('div', 'hopparrPath', folder)),
    element('div', 'hopparrPath', `→ ${right}`),
];

/** How the latest attempt went, or is going. */
export function fixState(view: AdminReportView) {
    if (!view.fix) return [];
    return [isBeingFixed(view) ? fact('hourglass_empty', texts().beingFixed) : fact('warning', texts().fixProblems[view.fix as keyof ReturnType<typeof texts>['fixProblems']], 'hopparrProblem')];
}
