import { language } from './texts';

/** The two largest units, such as "2 days 4 hours" or "35 minutes". */
export function duration(seconds: number) {
    const minutes = Math.max(1, Math.ceil(seconds / 60));
    const parts = [
        { unit: 'day', value: Math.floor(minutes / 1440) },
        { unit: 'hour', value: Math.floor(minutes / 60) % 24 },
        { unit: 'minute', value: minutes % 60 },
    ];
    const largest = parts.findIndex(part => part.value > 0);
    return parts.slice(largest, largest + 2)
        .filter(part => part.value > 0)
        .map(({ unit, value }) => withUnit(value, unit))
        .join(' ');
}

const SYMBOLS: Record<string, string> = { day: 'd', hour: 'h', minute: 'min' };

function withUnit(value: number, unit: string) {
    try {
        return new Intl.NumberFormat(language(), { style: 'unit', unit, unitDisplay: 'long' }).format(value);
    } catch {
        // Before Chrome 77. These are the same in every language.
        return `${value} ${SYMBOLS[unit]}`;
    }
}
