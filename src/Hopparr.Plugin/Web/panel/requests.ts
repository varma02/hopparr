import type { RequestStatus } from '../api';
import { element, poster, progressBar } from '../dom';
import { duration } from '../duration';
import { language, text } from '../texts';
import { type AdminRequestView, explain, get, post } from './api';
import { actionButton, type Section } from './forms';
import { texts } from './texts';

const POLL = 5_000;
const NEEDS_ADMIN: RequestStatus[] = ['WaitingForApproval', 'Failed', 'NotFound'];
const DONE: RequestStatus[] = ['Ready', 'Denied'];

export interface MovieToFind {
    tmdbId: number;
    title: string;
    year: number;
}

export function requestsSection(searchManually: (movie: MovieToFind) => void): Section {
    const root = element('div', '');
    /** By request, so that posters don't reload and buttons stay the same while nothing changes. */
    const rows = new Map<string, { state: string; row: HTMLElement }>();
    let timer: number | undefined;

    const refresh = async () => {
        try {
            draw(await get<AdminRequestView[]>('requests'));
        } catch (error) {
            root.replaceChildren(element('p', '', await explain(error)));
        }
    };

    const draw = (views: AdminRequestView[]) => {
        const group = (title: string, belongs: (status: RequestStatus) => boolean) => {
            const members = views.filter(view => belongs(view.request.status));
            return members.length === 0 ? [] : [element('h2', 'sectionTitle', title), ...members.map(rowOf)];
        };
        const content = [
            ...group(texts().needsYou, status => NEEDS_ADMIN.includes(status)),
            ...group(texts().inProgress, status => !NEEDS_ADMIN.includes(status) && !DONE.includes(status)),
            ...group(texts().finished, status => DONE.includes(status)),
        ];
        root.replaceChildren(...content.length > 0 ? content : [element('p', '', texts().noRequests)]);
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
        const act = (action: 'approve' | 'deny') => async () => {
            await post(`requests/${request.id}/${action}`);
            await refresh();
        };
        const buttons = [];
        if (request.status === 'WaitingForApproval') buttons.push(actionButton(texts().approve, act('approve'), 'button-submit'));
        if (request.status !== 'Importing' && request.status !== 'Ready')
            buttons.push(actionButton(texts().searchManually, async () => searchManually(request)));
        if (NEEDS_ADMIN.includes(request.status)) buttons.push(actionButton(texts().deny, act('deny')));

        const requestedAt = new Date(request.createdAt).toLocaleDateString(language(), { dateStyle: 'medium' });
        return element('div', 'listItem-border hopparrRow',
            element('div', 'hopparrRowPoster', poster(request.posterUrl)),
            element('div', 'hopparrRowText',
                element('div', '', `${request.title} (${request.year})`),
                element('div', '', texts().statuses[request.status]),
                ...problem(view),
                element('div', 'secondary', `${texts().requestedBy} ${view.requesters.map(requester => requester.userName).join(', ')} · ${requestedAt}`),
                ...view.torrentName ? [element('div', 'secondary', view.torrentName)] : [],
                ...view.replaces ? [element('div', 'secondary', `${texts().replaces} ${view.replaces}`)] : [],
                ...request.status === 'Downloading' ? progress(request.progress, request.etaSeconds) : [],
                element('div', 'hopparrButtons', ...buttons)));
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

function problem({ failure, importFailure, failureDetail }: AdminRequestView) {
    if (!failure) return [];
    return [
        element('div', 'hopparrProblem', importFailure ? texts().importFailures[importFailure] : texts().failures[failure]),
        ...failureDetail ? [element('div', 'secondary', failureDetail)] : [],
    ];
}

function progress(done: number | null, etaSeconds: number | null) {
    const eta = etaSeconds === null ? text('calculating') : duration(etaSeconds);
    return [element('div', 'secondary', `${text('timeLeft')} ${eta}`), progressBar(done ?? 0)];
}
