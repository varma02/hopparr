import type { RequestStatus, RequestView } from '../api';
import { element } from '../dom';
import { duration } from '../duration';
import { blockText } from '../requestStatus';
import { fill, language, text } from '../texts';
import { type AdminRequestView, explain, get, post } from './api';
import { titleOf } from './deletion';
import { actionButton, field, type Section, textarea } from './forms';
import { chooseFile } from './importFile';
import type { MovieToFind, View } from './navigation';
import { fact } from './releases';
import { texts } from './texts';
import { badge, button, type Color, confirmed, emptyState, list, modal, poster, problemAlert, progressBar } from './ui';

const POLL = 5_000;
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
    const root = element('div', 'hopparrStack');
    /** By request, so that posters don't reload and buttons stay the same while nothing changes. */
    const rows = new Map<string, { state: string; row: HTMLElement }>();
    let timer: number | undefined;

    const refresh = async () => {
        try {
            draw(await get<AdminRequestView[]>('requests'));
        } catch (error) {
            root.replaceChildren(problemAlert(await explain(error)));
        }
    };

    const draw = (views: AdminRequestView[]) => {
        const content = GROUPS.flatMap(group => {
            const members = views.filter(view => groupOf(view.request) === group);
            return members.length === 0 ? [] : [element('h2', 'hopparrHeading', texts()[group]), list(...members.map(rowOf))];
        });
        root.replaceChildren(...content.length > 0 ? content : [emptyState(texts().noRequests, 'inbox')]);
        showCount(views.filter(view => groupOf(view.request) === 'needsYou').length);
    };

    const rowOf = (view: AdminRequestView) => {
        const state = JSON.stringify(view);
        const known = rows.get(view.request.id);
        if (known?.state === state) return known.row;
        const row = drawRow(view);
        rows.set(view.request.id, { state, row });
        return row;
    };

    const drawRow = (view: AdminRequestView) => {
        const { request } = view;
        const requestedAt = new Date(request.createdAt).toLocaleDateString(language(), { dateStyle: 'medium' });
        return element('div', 'hp-list-row hopparrRequest',
            poster(request.posterUrl),
            element('div', 'hopparrRowBody',
                element('div', 'hopparrRowTitle', titleOf(request)),
                element('div', 'hopparrBadges',
                    request.isPaused ? badge(texts().paused, 'warning') : badge(texts().statuses[request.status], COLORS[request.status]),
                    ...view.isExtra ? [badge(texts().extraVersion)] : []),
                ...problem(view),
                ...request.status === 'Downloading' ? progress(request) : [],
                element('div', 'hopparrFacts',
                    fact('person', `${texts().requestedBy} ${view.requesters.map(requester => requester.userName).join(', ')} · ${requestedAt}`),
                    ...view.torrentName ? [fact('insert_drive_file', view.torrentName)] : [],
                    ...request.denialReason ? [fact('comment', `${texts().deniedBecause} ${request.denialReason}`)] : [],
                    ...request.block ? [fact('block', blockText(request.block))] : [])),
            element('div', 'hopparrButtons', ...buttonsOf(view)));
    };

    const buttonsOf = ({ request, importFailure, torrentHash }: AdminRequestView) => {
        const { status, tmdbId, title, year } = request;
        const movie: MovieToFind = { tmdbId, title, year };
        const act = async (action: 'approve' | 'pause' | 'resume' | 'stop' | 'allow') => {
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
        if (status === 'Downloading') {
            buttons.push(request.isPaused
                ? actionButton(texts().resume, () => act('resume'), '', 'play_arrow')
                : actionButton(texts().pause, () => act('pause'), '', 'pause'));
        }
        if (request.block) buttons.push(actionButton(texts().allowAgain, () => act('allow'), '', 'lock_open'));
        if (status !== 'Importing' && status !== 'Ready')
            buttons.push(button(texts().searchManually, () => go({ tab: 'search', movie }), '', 'search'));
        if (status === 'Downloading') {
            buttons.push(actionButton(texts().stop, async () => {
                if (await confirmed(texts().reallyStop, `${titleOf(movie)}: ${texts().stopHelp}`, texts().stop, 'error')) await act('stop');
            }, 'hp-btn-ghost hp-error', 'stop'));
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

function problem({ failure, importFailure, failureDetail }: AdminRequestView) {
    if (!failure) return [];
    return [
        fact('error_outline', importFailure ? texts().importFailures[importFailure] : texts().failures[failure], 'hopparrProblem'),
        ...failureDetail ? [element('div', 'hopparrPath', failureDetail)] : [],
    ];
}

function progress({ progress, etaSeconds, isPaused }: RequestView) {
    if (isPaused) return [progressBar(progress ?? 0, texts().paused)];
    const eta = fill(text('timeLeft'), { time: etaSeconds === null ? text('calculating') : duration(etaSeconds) });
    return [progressBar(progress ?? 0, eta), element('div', 'hopparrHelp', eta)];
}
