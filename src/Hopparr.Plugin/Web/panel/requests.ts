import type { RequestStatus, SeasonStatus } from '../api';
import { element } from '../dom';
import { type AdminRequests, type AdminRequestView, type AdminSeasonRequests, type AdminSeasonRequestView, explain, get } from './api';
import { type Section, whileShown } from './forms';
import { keptRows, listEnd, place } from './longList';
import type { View } from './navigation';
import { movieRow, NEEDS_ADMIN, seasonRow } from './requestRows';
import { texts } from './texts';
import { emptyState, list, problemAlert } from './ui';

/** How many more finished requests of each kind are loaded each time the admin comes near the end. */
const STEP = 50;
const DONE: (RequestStatus | SeasonStatus)[] = ['Ready', 'Denied'];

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

    const load = async () => {
        const mine = ++latest;
        const count = { finished: `${finished}` };
        const answers = await Promise.all([get<AdminRequests>('requests', count), get<AdminSeasonRequests>('series/requests', count)]);
        // An earlier answer may arrive after a later one, and have fewer.
        if (mine === latest) draw(answers);
    };

    const refresh = () => load().catch(async error => problems.replaceChildren(problemAlert(await explain(error))));

    const draw = (answers: [AdminRequests, AdminSeasonRequests]) => {
        const requests = merged(answers);
        const filled = groups.filter(({ name, rows }) => {
            place(rows, requests.filter(view => groupOf(view) === name).map(rowOf));
            return rows.hasChildNodes();
        });
        problems.replaceChildren();
        place(content, filled.length > 0 ? [...filled.flatMap(({ heading, rows }) => [heading, rows]), end.root] : [emptyState(texts().noRequests, 'inbox')]);
        end.update(answers.some(({ hasMore }) => hasMore));
        showCount(requests.filter(view => groupOf(view) === 'needsYou').length);
    };

    const rowOf = keptRows((view: AnyRequest) => view.request.id, view => isSeason(view) ? seasonRow(view, go, refresh) : movieRow(view, go, refresh));

    return { root, open: whileShown(root, refresh) };
}

/**
 * Both kinds by date. A list that has more finished ones is only known back to its oldest: what is older than that in the other list
 * waits until the first has caught up, so that nothing ever appears between what the admin has already seen.
 */
function merged(answers: { requests: AnyRequest[]; hasMore: boolean }[]) {
    const isFinished = (view: AnyRequest) => groupOf(view) === 'finished';
    const knownSince = Math.max(...answers.map(({ requests, hasMore }) =>
        hasMore ? Math.min(...requests.filter(isFinished).map(requestedAt)) : -Infinity));
    return answers.flatMap(({ requests }) => requests)
        .filter(view => !isFinished(view) || requestedAt(view) >= knownSince)
        .sort((a, b) => requestedAt(b) - requestedAt(a));
}
