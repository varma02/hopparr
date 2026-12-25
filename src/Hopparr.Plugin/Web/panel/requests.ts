import type { RequestStatus } from '../api';
import { type AdminRequests, type AdminRequestView, type AdminSeasonRequestView, get } from './api';
import type { Section } from './forms';
import { groupedList } from './groupedList';
import type { View } from './navigation';
import { movieRow, NEEDS_ADMIN, seasonRow } from './requestRows';
import { texts } from './texts';

const DONE: RequestStatus[] = ['Ready', 'Denied'];

const GROUPS = ['needsYou', 'inProgress', 'deniedRequests', 'finished'] as const;

type AnyRequest = AdminRequestView | AdminSeasonRequestView;

const isSeason = (view: AnyRequest): view is AdminSeasonRequestView => 'season' in view.request;
const requestedAt = ({ request }: AnyRequest) => Date.parse(request.createdAt);

function groupOf({ request: { status, block } }: AnyRequest): typeof GROUPS[number] {
    if (NEEDS_ADMIN.includes(status)) return 'needsYou';
    if (block) return 'deniedRequests';
    return DONE.includes(status) ? 'finished' : 'inProgress';
}

/** The requests of movies and of seasons in one list. */
export const requestsSection = (go: (view: View) => void, showCount: (needAdmin: number) => void): Section => groupedList({
    load: async finished => merged(await Promise.all(['requests', 'series/requests'].map(path => get<AdminRequests>(path, { finished: `${finished}` })))),
    groups: GROUPS.map(name => ({ name, heading: texts()[name], isWaiting: name === 'needsYou' })),
    groupOf,
    idOf: view => view.request.id,
    rowOf: (view, refresh) => isSeason(view) ? seasonRow(view, go, refresh) : movieRow(view, go, refresh),
    empty: { message: texts().noRequests, icon: 'inbox' },
    showCount,
});

/**
 * Both kinds by date. A list that has more finished ones is only known back to its oldest: what is older than that in the other list
 * waits until the first has caught up, so that nothing ever appears between what the admin has already seen.
 */
function merged(answers: AdminRequests[]) {
    const isFinished = (view: AnyRequest) => groupOf(view) === 'finished';
    const knownSince = Math.max(...answers.map(({ requests, hasMore }) =>
        hasMore ? Math.min(...requests.filter(isFinished).map(requestedAt)) : -Infinity));
    return {
        items: answers.flatMap(({ requests }) => requests)
            .filter(view => !isFinished(view) || requestedAt(view) >= knownSince)
            .sort((a, b) => requestedAt(b) - requestedAt(a)),
        hasMore: answers.some(({ hasMore }) => hasMore),
    };
}
