import type { RequestStatus, RequestView } from '../api';
import { element } from '../dom';
import { blockText, downloadTimes } from '../requestStatus';
import { language, percent } from '../texts';
import { type AdminRequests, type AdminRequestView, explain, get, post } from './api';
import { titleOf } from './deletion';
import { actionButton, checkbox, field, type Section, textarea } from './forms';
import { chooseFile } from './importFile';
import { keptRows, listEnd, place } from './longList';
import type { MovieToFind, View } from './navigation';
import { fact, size } from './releases';
import { texts } from './texts';
import { badge, button, type Color, emptyState, harmlessButton, list, modal, poster, problemAlert, progressBar } from './ui';

const POLL = 5_000;
/** How many more finished requests are loaded each time the admin comes near the end. */
const STEP = 50;
const NEEDS_ADMIN: RequestStatus[] = ['WaitingForApproval', 'Failed', 'NotFound', 'Stopped'];
const DONE: RequestStatus[] = ['Ready', 'Denied'];
const COLORS: Record<RequestStatus, Color> = {
    WaitingForApproval: 'warning', NotFound: 'warning', Failed: 'error', Stopped: 'neutral', Searching: 'info', Downloading: 'info', Importing: 'info',
    Ready: 'success', Denied: 'neutral',
};

const GROUPS = ['needsYou', 'inProgress', 'deniedMovies', 'finished'] as const;

function groupOf({ status, block }: RequestView): typeof GROUPS[number] {
    if (NEEDS_ADMIN.includes(status)) return 'needsYou';
    if (block) return 'deniedMovies';
    return DONE.includes(status) ? 'finished' : 'inProgress';
}

export function requestsSection(go: (view: View) => void, showCount: (needAdmin: number) => void): Section {
    const problems = element('div', 'hopparrAlerts');
    const content = element('div', 'hopparrStack');
    const root = element('div', 'hopparrStack', problems, content);
    let finished = STEP;
    const groups = GROUPS.map(name => ({ name, heading: element('h2', 'hopparrHeading', texts()[name]), rows: list() }));
    const end = listEnd(() => {
        finished += STEP;
        return load();
    });
    let latest = 0;
    let timer: number | undefined;

    const load = async () => {
        const mine = ++latest;
        const answer = await get<AdminRequests>('requests', { finished: `${finished}` });
        // An earlier answer may arrive after a later one, and have fewer.
        if (mine === latest) draw(answer);
    };

    const refresh = () => load().catch(async error => problems.replaceChildren(problemAlert(await explain(error))));

    const draw = ({ requests, hasMore }: AdminRequests) => {
        const filled = groups.filter(({ name, rows }) => {
            place(rows, requests.filter(view => groupOf(view.request) === name).map(rowOf));
            return rows.hasChildNodes();
        });
        problems.replaceChildren();
        place(content, filled.length > 0 ? [...filled.flatMap(({ heading, rows }) => [heading, rows]), end.root] : [emptyState(texts().noRequests, 'inbox')]);
        end.update(hasMore);
        showCount(requests.filter(view => groupOf(view.request) === 'needsYou').length);
    };

    const rowOf = keptRows((view: AdminRequestView) => view.request.id, view => {
        const { request } = view;
        const requestedAt = new Date(request.createdAt).toLocaleDateString(language(), { dateStyle: 'medium' });
        return element('div', 'hp-list-row hopparrRequest',
            poster(request.posterUrl),
            element('div', 'hopparrRowBody',
                element('div', 'hopparrRowTitle', titleOf(request)),
                element('div', 'hopparrBadges',
                    request.isPaused ? badge(texts().paused, 'warning') : badge(texts().statuses[request.status], COLORS[request.status]),
                    ...view.isExtra ? [badge(texts().extraVersion)] : [],
                    ...view.sizeBytes === null ? [] : [badge(size(view.sizeBytes))]),
                ...problem(view),
                ...request.status === 'Downloading' ? progress(request) : [],
                element('div', 'hopparrFacts',
                    fact('person', `${texts().requestedBy} ${view.requesters.map(requester => requester.userName).join(', ')} · ${requestedAt}`),
                    ...view.torrentName ? [fact('insert_drive_file', view.torrentName)] : [],
                    ...request.denialReason ? [fact('comment', `${texts().deniedBecause} ${request.denialReason}`)] : [],
                    ...request.block ? [fact('block', blockText(request.block))] : [])),
            element('div', 'hopparrButtons', ...buttonsOf(view)));
    });

    const buttonsOf = ({ request, importFailure, torrentHash }: AdminRequestView) => {
        const { status, tmdbId, title, year, posterUrl } = request;
        const movie: MovieToFind = { tmdbId, title, year, posterUrl };
        const act = async (action: 'approve' | 'pause' | 'resume' | 'allow') => {
            await post(`requests/${request.id}/${action}`);
            await refresh();
        };
        const buttons = [];
        if (status === 'WaitingForApproval') buttons.push(actionButton(texts().approve, () => act('approve'), 'hp-btn-primary', 'check'));
        if (importFailure && torrentHash) {
            buttons.push(actionButton(texts().chooseFile, async () => {
                if (await chooseFile(movie, torrentHash)) await refresh();
            }, 'hp-btn-primary', 'drive_file_move'));
        }
        if (status === 'Stopped' || status === 'Failed') buttons.push(actionButton(texts().searchAgain, () => act('approve'), '', 'refresh'));
        if (request.block) buttons.push(actionButton(texts().allowAgain, () => act('allow'), '', 'lock_open'));
        if (status !== 'Importing' && status !== 'Ready')
            buttons.push(button(texts().searchManually, () => go({ tab: 'search', movie }), '', 'search'));
        if (status === 'Downloading') {
            buttons.push(element('div', 'hopparrPair',
                request.isPaused
                    ? actionButton(texts().resume, () => act('resume'), '', 'play_arrow')
                    : actionButton(texts().pause, () => act('pause'), '', 'pause'),
                button(texts().stop, () => askToStop(request, refresh), 'hp-error', 'stop')));
        }
        if (NEEDS_ADMIN.includes(status)) buttons.push(button(texts().deny, () => askToDeny(request, refresh), 'hp-btn-ghost hp-error', 'close'));
        return buttons;
    };

    return {
        root,
        open: () => {
            void refresh();
            clearInterval(timer);
            timer = window.setInterval(() => {
                if (!root.isConnected) clearInterval(timer);
                // Without a layout box, another tab or page is shown.
                else if (!document.hidden && root.offsetParent) void refresh();
            }, POLL);
        },
    };
}

/** The admin may tell the requesters why. */
function askToDeny(request: RequestView, onDenied: () => Promise<void>) {
    const dialog = modal();
    const reason = textarea('');
    reason.maxLength = 500;
    reason.autofocus = true;
    dialog.show(`${texts().deny}: ${titleOf(request)}`, [field(texts().denyReason, reason, texts().denyReasonHelp)], [
        button(texts().cancel, dialog.close),
        actionButton(texts().deny, async () => {
            await post(`requests/${request.id}/deny`, { reason: reason.value });
            dialog.close();
            await onDenied();
        }, 'hp-btn-error', 'close'),
    ]);
    void dialog.open();
}

function askToStop(request: RequestView, onStopped: () => Promise<void>) {
    const dialog = modal();
    const deleteFiles = checkbox(texts().deleteFiles, texts().deleteFilesHelp);
    deleteFiles.input.checked = true;
    dialog.show(texts().reallyStop, [
        element('p', 'hopparrRowTitle', titleOf(request)),
        element('p', '', texts().stopHelp),
        deleteFiles.root,
    ], [
        harmlessButton(texts().cancel, dialog.close),
        actionButton(texts().stop, async () => {
            await post(`requests/${request.id}/stop`, { deleteFiles: deleteFiles.input.checked });
            dialog.close();
            await onStopped();
        }, 'hp-btn-error', 'stop'),
    ]);
    void dialog.open();
}

function problem({ failure, importFailure, failureDetail }: AdminRequestView) {
    if (!failure) return [];
    return [
        fact('error_outline', importFailure ? texts().importFailures[importFailure] : texts().failures[failure], 'hopparrProblem'),
        ...failureDetail ? [element('div', 'hopparrPath', failureDetail)] : [],
    ];
}

function progress(request: RequestView) {
    const share = request.progress ?? 0;
    const { watching, timeLeft } = downloadTimes(request);
    const times = [watching, timeLeft].filter(Boolean).join(' · ');
    return [
        element('div', 'hopparrProgress', progressBar(share, times || texts().paused), element('span', '', percent(share))),
        ...times ? [element('div', 'hopparrHelp', times)] : [],
    ];
}
