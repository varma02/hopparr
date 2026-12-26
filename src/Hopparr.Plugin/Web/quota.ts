import type { RequestQuota } from './api';
import { element, progressBar } from './dom';
import { keepUpdated, quotas } from './requests';
import { fill, text } from './texts';

type Kind = 'movies' | 'series';

/** What the user can still request, for the page with their requests. Stays empty while that is not known. */
export function quotaBox() {
    const box = element('div', 'hopparrQuota');
    keepUpdated(box, () => box.replaceChildren(...quotas ? [element('div', 'paperList',
        element('h2', 'sectionTitle', text('quota')), part('movies', quotas.movies), part('series', quotas.series))] : []));
    return box;
}

function part(kind: Kind, { isBlocked, limit, left }: RequestQuota) {
    return element('div', 'hopparrQuotaPart',
        element('div', '', text(kind)),
        element('div', 'secondary', isBlocked ? text(kind === 'movies' ? 'UserBlocked' : 'seriesBlocked')
            : limit ? describe(kind, limit, left)
            : text('noLimit')),
        ...limit && limit.count > 0 ? [progressBar(left / limit.count)] : []);
}

/** Says next to a button that requests something how much is left. Users without a limit see nothing. */
export function quotaReminder(kind: Kind, isNeeded: () => boolean) {
    const reminder = element('div', 'hopparrQuotaReminder secondary');
    keepUpdated(reminder, () => {
        const quota = quotas?.[kind];
        reminder.textContent = quota?.limit && isNeeded()
            ? [describe(kind, quota.limit, quota.left), quota.left === 0 ? text('needsApproval') : ''].filter(Boolean).join(' ') : '';
    });
    return reminder;
}

function describe(kind: Kind, { count, days }: NonNullable<RequestQuota['limit']>, left: number) {
    return fill(text(`${kind}Left${days === 7 ? 'ThisWeek' : 'InDays'}`), { left: `${left}`, count: `${count}`, days: `${days}` });
}
