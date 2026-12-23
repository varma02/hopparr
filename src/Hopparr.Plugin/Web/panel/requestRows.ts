import type { RequestStatus, SeasonStatus } from '../api';
import { element, type PosterIcon } from '../dom';
import { blockText, downloadTimes, timeLeft } from '../requestStatus';
import { fill, language, percent, text } from '../texts';
import { type AdminRequestView, type AdminSeasonRequestView, post, type SeasonDownload } from './api';
import { seasonOf, titleOf } from './deletion';
import { episodeNames } from './episodes';
import { actionButton, checkbox, field, textarea } from './forms';
import { chooseEpisodes } from './importEpisodes';
import { chooseFile } from './importFile';
import type { View } from './navigation';
import { fact, size } from './releases';
import { texts } from './texts';
import { badge, button, type Color, harmlessButton, modal, poster, progressBar } from './ui';

export const NEEDS_ADMIN: (RequestStatus | SeasonStatus)[] = ['WaitingForApproval', 'Failed', 'NotFound', 'Stopped'];
const COLORS: Record<RequestStatus | SeasonStatus, Color> = {
    WaitingForApproval: 'warning', NotFound: 'warning', Failed: 'error', Stopped: 'neutral', Searching: 'info', Downloading: 'info', Importing: 'info',
    Airing: 'success', Ready: 'success', Denied: 'neutral',
};

/** What the rows of movies and seasons differ in. */
interface Content {
    /** Of these requests in the admin API. */
    path: string;
    title: string;
    icon: PosterIcon;
    badges: Node[];
    /** How far the download is. */
    progress: Node[];
    facts: Node[];
    /** What stopping the download means. */
    stopHelp: string;
    /** Where another release can be found by hand. */
    search: View;
    /** Tells whether something was chosen. Only after an import that failed. */
    chooseFile?: () => Promise<boolean>;
}

type Go = (view: View) => void;
type Refresh = () => Promise<void>;

export function movieRow(view: AdminRequestView, go: Go, refresh: Refresh) {
    const { request, importFailure, torrentHash, torrentName, sizeBytes } = view;
    const { tmdbId, title, year, posterUrl } = request;
    const movie = { tmdbId, title, year, posterUrl };
    const { watching, timeLeft } = downloadTimes(request);
    return requestRow(view, {
        path: 'requests',
        title: titleOf(request),
        icon: 'movie',
        badges: [
            ...view.isExtra ? [badge(texts().extraVersion)] : [],
            ...sizeBytes === null ? [] : [badge(size(sizeBytes))],
        ],
        progress: request.status === 'Downloading' ? progress(request.progress ?? 0, [watching, timeLeft].filter(Boolean).join(' · ')) : [],
        facts: torrentName ? [fact('insert_drive_file', torrentName)] : [],
        stopHelp: texts().stopHelp,
        search: { tab: 'search', movie },
        chooseFile: importFailure && torrentHash ? () => chooseFile(movie, torrentHash) : undefined,
    }, go, refresh);
}

export function seasonRow(view: AdminSeasonRequestView, go: Go, refresh: Refresh) {
    const { request, missing, downloads } = view;
    const { tvdbId, imdbId, title, year, posterUrl, season, status, nextAirsAt } = request;
    const series = { tvdbId, imdbId, title, year, posterUrl };
    // Before a season is searched and after it was denied, all of it is missing.
    const isMissingNews = missing.length > 0 && status !== 'WaitingForApproval' && status !== 'Denied';
    return requestRow(view, {
        path: 'series/requests',
        title: seasonOf(request, season),
        icon: 'tv',
        badges: [badge(fill(text('episodesReady'), { there: `${request.inLibrary}`, count: `${request.episodes}` }))],
        progress: request.progress === null ? [] : progress(request.progress, request.isPaused ? '' : timeLeft(request.etaSeconds)),
        facts: [
            ...downloads.map(download => fact('insert_drive_file', downloadText(download), 'hopparrOwnLine')),
            ...isMissingNews ? [fact('help_outline', `${texts().missing} ${episodeNames(missing)}`)] : [],
            ...nextAirsAt ? [fact('event', `${texts().nextEpisode} ${new Date(nextAirsAt).toLocaleDateString(language(), { dateStyle: 'medium' })}`)] : [],
        ],
        stopHelp: texts().stopSeasonHelp,
        search: { tab: 'search', series, season },
        chooseFile: view.importFailure ? () => chooseEpisodes(series, season, downloads[0]?.hash ?? undefined) : undefined,
    }, go, refresh);
}

/** Breaks between its parts, not within the size. */
const downloadText = ({ name, episodes, sizeBytes, progress }: SeasonDownload) => [
    name, episodeNames(episodes), sizeBytes !== null && size(sizeBytes).replace(' ', '\u00a0'), progress !== null && percent(progress),
].filter(Boolean).join(' · ');

function requestRow(view: AdminRequestView | AdminSeasonRequestView, content: Content, go: Go, refresh: Refresh) {
    const { request, requesters, failure, importFailure, failureDetail } = view;
    const requestedAt = new Date(request.createdAt).toLocaleDateString(language(), { dateStyle: 'medium' });
    return element('div', 'hp-list-row hopparrRequest',
        poster(request.posterUrl, content.icon),
        element('div', 'hopparrRowBody',
            element('div', 'hopparrRowTitle', content.title),
            element('div', 'hopparrBadges',
                request.isPaused ? badge(texts().paused, 'warning') : badge(texts().statuses[request.status], COLORS[request.status]),
                ...content.badges),
            ...failure ? [fact('error_outline', importFailure ? texts().importFailures[importFailure] : texts().failures[failure], 'hopparrProblem')] : [],
            ...failure && failureDetail ? [element('div', 'hopparrPath', failureDetail)] : [],
            ...content.progress,
            element('div', 'hopparrFacts',
                fact('person', `${texts().requestedBy} ${requesters.map(requester => requester.userName).join(', ')} · ${requestedAt}`),
                ...content.facts,
                ...request.denialReason ? [fact('comment', `${texts().deniedBecause} ${request.denialReason}`)] : [],
                ...request.block ? [fact('block', blockText(request.block))] : [])),
        element('div', 'hopparrButtons', ...buttonsOf(view, content, go, refresh)));
}

function progress(share: number, times: string) {
    return [
        element('div', 'hopparrProgress', progressBar(share, times || texts().paused), element('span', '', percent(share))),
        ...times ? [element('div', 'hopparrHelp', times)] : [],
    ];
}

function buttonsOf({ request }: AdminRequestView | AdminSeasonRequestView, { path, title, stopHelp, search, chooseFile }: Content, go: Go, refresh: Refresh) {
    const { status, isPaused, block } = request;
    const url = `${path}/${request.id}`;
    const act = async (action: 'approve' | 'pause' | 'resume' | 'allow') => {
        await post(`${url}/${action}`);
        await refresh();
    };
    const buttons = [];
    if (status === 'WaitingForApproval') buttons.push(actionButton(texts().approve, () => act('approve'), 'hp-btn-primary', 'check'));
    if (chooseFile) {
        buttons.push(actionButton(texts().chooseFile, async () => {
            if (await chooseFile()) await refresh();
        }, 'hp-btn-primary', 'drive_file_move'));
    }
    if (status === 'Stopped' || status === 'Failed') buttons.push(actionButton(texts().searchAgain, () => act('approve'), '', 'refresh'));
    if (block) buttons.push(actionButton(texts().allowAgain, () => act('allow'), '', 'lock_open'));
    if (status !== 'Importing' && status !== 'Ready') buttons.push(button(texts().searchManually, () => go(search), '', 'search'));
    const stop = () => button(texts().stop, () => askToStop(url, title, stopHelp, refresh), 'hp-error', 'stop');
    if (status === 'Downloading') {
        buttons.push(element('div', 'hopparrPair',
            isPaused
                ? actionButton(texts().resume, () => act('resume'), '', 'play_arrow')
                : actionButton(texts().pause, () => act('pause'), '', 'pause'),
            stop()));
    }
    // Ends the wait for the next episodes.
    if (status === 'Airing') buttons.push(stop());
    if (NEEDS_ADMIN.includes(status)) buttons.push(button(texts().deny, () => askToDeny(url, title, refresh), 'hp-btn-ghost hp-error', 'close'));
    return buttons;
}

/** The admin may tell the requesters why. */
function askToDeny(url: string, title: string, onDenied: Refresh) {
    const dialog = modal();
    const reason = textarea('');
    reason.maxLength = 500;
    reason.autofocus = true;
    dialog.show(`${texts().deny}: ${title}`, [field(texts().denyReason, reason, texts().denyReasonHelp)], [
        button(texts().cancel, dialog.close),
        actionButton(texts().deny, async () => {
            await post(`${url}/deny`, { reason: reason.value });
            dialog.close();
            await onDenied();
        }, 'hp-btn-error', 'close'),
    ]);
    void dialog.open();
}

function askToStop(url: string, title: string, help: string, onStopped: Refresh) {
    const dialog = modal();
    const deleteFiles = checkbox(texts().deleteFiles, texts().deleteFilesHelp);
    deleteFiles.input.checked = true;
    dialog.show(texts().reallyStop, [
        element('p', 'hopparrRowTitle', title),
        element('p', '', help),
        deleteFiles.root,
    ], [
        harmlessButton(texts().cancel, dialog.close),
        actionButton(texts().stop, async () => {
            await post(`${url}/stop`, { deleteFiles: deleteFiles.input.checked });
            dialog.close();
            await onStopped();
        }, 'hp-btn-error', 'stop'),
    ]);
    void dialog.open();
}
