import type { RequestStatus, RequestView } from '../api';
import { element } from '../dom';
import { duration } from '../duration';
import { blockText } from '../requestStatus';
import { fill, language, text } from '../texts';
import { type AdminRequestView, explain, get, post } from './api';
import { actionButton, field, type Section, textarea } from './forms';
import { fact } from './releases';
import { texts } from './texts';
import { badge, button, type Color, emptyState, list, modal, poster, problemAlert, progressBar } from './ui';

const POLL = 5_000;
const NEEDS_ADMIN: RequestStatus[] = ['WaitingForApproval', 'Failed', 'NotFound'];
const DONE: RequestStatus[] = ['Ready', 'Denied'];
const COLORS: Record<RequestStatus, Color> = {
    WaitingForApproval: 'warning', NotFound: 'warning', Failed: 'error', Searching: 'info', Downloading: 'info', Importing: 'info',
    Ready: 'success', Denied: 'neutral',
};

export interface MovieToFind {
    tmdbId: number;
    title: string;
    year: number;
}

export function requestsSection(searchManually: (movie: MovieToFind) => void, showCount: (needAdmin: number) => void): Section {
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
        const group = (title: string, belongs: (status: RequestStatus) => boolean) => {
            const members = views.filter(view => belongs(view.request.status));
            return members.length === 0 ? [] : [element('h2', 'hopparrHeading', title), list(...members.map(rowOf))];
        };
        const content = [
            ...group(texts().needsYou, status => NEEDS_ADMIN.includes(status)),
            ...group(texts().inProgress, status => !NEEDS_ADMIN.includes(status) && !DONE.includes(status)),
            ...group(texts().finished, status => DONE.includes(status)),
        ];
        root.replaceChildren(...content.length > 0 ? content : [emptyState(texts().noRequests, 'inbox')]);
        showCount(views.filter(view => NEEDS_ADMIN.includes(view.request.status)).length);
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
        const approve = async () => {
            await post(`requests/${request.id}/approve`);
            await refresh();
        };
        const buttons = [];
        if (request.status === 'WaitingForApproval') buttons.push(actionButton(texts().approve, approve, 'hp-btn-primary', 'check'));
        if (request.status !== 'Importing' && request.status !== 'Ready')
            buttons.push(actionButton(texts().searchManually, async () => searchManually(request), '', 'search'));
        if (NEEDS_ADMIN.includes(request.status)) buttons.push(button(texts().deny, () => askToDeny(request, refresh), 'hp-btn-ghost hp-error', 'close'));

        const requestedAt = new Date(request.createdAt).toLocaleDateString(language(), { dateStyle: 'medium' });
        return element('div', 'hp-list-row hopparrRequest',
            poster(request.posterUrl),
            element('div', 'hopparrRowBody',
                element('div', 'hopparrRowTitle', `${request.title} (${request.year})`),
                badge(texts().statuses[request.status], COLORS[request.status]),
                ...problem(view),
                ...request.status === 'Downloading' ? progress(request.progress, request.etaSeconds) : [],
                element('div', 'hopparrFacts',
                    fact('person', `${texts().requestedBy} ${view.requesters.map(requester => requester.userName).join(', ')} · ${requestedAt}`),
                    ...view.torrentName ? [fact('insert_drive_file', view.torrentName)] : [],
                    ...request.denialReason ? [fact('comment', `${texts().deniedBecause} ${request.denialReason}`)] : [],
                    ...request.block ? [fact('block', blockText(request.block))] : [],
                    ...view.replaces ? [fact('swap_horiz', `${texts().replaces} ${view.replaces}`)] : [])),
            element('div', 'hopparrButtons', ...buttons));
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
    dialog.show(`${texts().deny}: ${request.title} (${request.year})`, [field(texts().denyReason, reason, texts().denyReasonHelp)], [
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

function progress(done: number | null, etaSeconds: number | null) {
    const eta = fill(text('timeLeft'), { time: etaSeconds === null ? text('calculating') : duration(etaSeconds) });
    return [progressBar(done ?? 0, eta), element('div', 'hopparrHelp', eta)];
}
