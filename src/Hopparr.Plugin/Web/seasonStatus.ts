import type { SeasonRequestView, SeasonView } from './api';
import { element } from './dom';
import { denial, statusLine, timeLeft } from './requestStatus';
import { fill, language, text } from './texts';

const HALF_YEAR = 182 * 86_400_000;

/** What became of a season's request, how much of it is there, and when the next episode airs. */
export function seasonStatus(request: SeasonRequestView) {
    const { status, episodes, inLibrary, nextAirsAt, etaSeconds, isPaused } = request;
    if (status === 'Denied') return [statusLine(request), ...denial(request)];
    if (status === 'WaitingForApproval' || status === 'Ready') return [statusLine(request)];
    const details = [
        ...inLibrary > 0 ? [fill(text('episodesReady'), { there: `${inLibrary}`, count: `${episodes}` })] : [],
        ...nextAirsAt ? [fill(text('nextEpisode'), { date: day(nextAirsAt, 'long') })] : [],
    ];
    return [
        statusLine(request),
        // Breaks between the two on a phone, not within them.
        ...details.length > 0 ? [element('div', 'secondary', ...details.flatMap((detail, i) => [i > 0 ? ' · ' : '', element('span', 'hopparrDetail', detail)]))] : [],
        ...status === 'Downloading' && !isPaused ? [element('div', 'secondary', timeLeft(etaSeconds))] : [],
    ];
}

/** In the list of a series' seasons: whether it can be requested, or what became of its request. */
export function seasonState({ state, request, episodes, aired, inLibrary, firstAirsAt }: SeasonView) {
    if (state === 'Denied') return [statusLine(request!), ...denial(request!)];
    if (state === 'Requested') return [statusLine(request!)];
    const counts = { count: `${episodes}`, aired: `${aired}`, there: `${inLibrary}` };
    const label = state === 'NotAired' ? firstAirsAt ? fill(text('airsFrom'), { date: day(firstAirsAt) }) : text('NotAired')
        : state === 'InLibrary' && aired === episodes ? text('InLibrary')
        : inLibrary > 0 ? fill(text('episodesThere'), counts)
        : aired < episodes ? fill(text('episodesAired'), counts)
        : episodeCount(episodes);
    return [element('div', 'secondary', label)];
}

const episodeCount = (count: number) => count === 1 ? text('episode') : fill(text('episodes'), { count: `${count}` });

/** With the year only when it is not the coming one of that name. */
const day = (date: string, weekday?: 'long') => new Date(date).toLocaleDateString(document.documentElement.lang || language(), {
    weekday, month: 'long', day: 'numeric', year: Date.parse(date) - Date.now() > HALF_YEAR ? 'numeric' : undefined,
});
