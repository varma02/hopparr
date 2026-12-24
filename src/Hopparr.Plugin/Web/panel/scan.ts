import { element } from '../dom';
import { fill, language } from '../texts';
import { get, post, type ScanView } from './api';
import { actionButton } from './forms';
import { place } from './longList';
import { texts } from './texts';
import { fact, progressBar } from './ui';

/** While a scan runs, the list is looked at more often than usual, because a small library is done in a few seconds. */
const POLL = 1_000;

/**
 * Starts a scan of the library and tells how it is going.
 * @param refresh Loads the list of problems again, and with it this card.
 */
export function scanCard(refresh: () => Promise<void>) {
    const status = element('div', 'hopparrRowBody');
    const start = actionButton(texts().scanLibrary, async () => {
        await post('scan');
        await refresh();
    }, 'hp-btn-primary', 'search');
    const root = element('section', 'hp-card hopparrScan', status, start);
    let timer: number | undefined;

    const update = async () => {
        const { isRunning, checked, total, last } = await get<ScanView>('scan');
        start.classList.toggle('hide', isRunning);
        const progress = total === 0 ? texts().scanStarting : fill(texts().scanning, { checked: `${checked}`, total: `${total}` });
        place(status, isRunning
            ? [element('p', '', progress), progressBar(total && checked / total, texts().scanLibrary)]
            : [element('p', '', texts().scanHelp), ...last ? resultOf(last) : []]);
        clearTimeout(timer);
        if (isRunning && root.offsetParent) timer = window.setTimeout(() => void refresh(), POLL);
    };
    return { root, update };
}

function resultOf({ outcome, finishedAt, found, resolved, unchecked }: NonNullable<ScanView['last']>) {
    if (outcome !== 'Finished') return [fact('error_outline', texts().scanProblems[outcome], 'hopparrProblem')];
    const time = new Date(finishedAt).toLocaleString(language(), { dateStyle: 'medium', timeStyle: 'short' });
    return [
        fact('check_circle', fill(texts().scanFinished, { time, found: `${found}`, resolved: `${resolved}` })),
        ...unchecked === 0 ? [] : [fact('warning', fill(texts().scanUnchecked, { count: `${unchecked}` }))],
    ];
}
