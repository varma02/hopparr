import { language } from './texts';

export function duration(seconds: number) {
    const format = (value: number, unit: 'hour' | 'minute') =>
        new Intl.NumberFormat(language(), { style: 'unit', unit, unitDisplay: 'long' }).format(value);
    const minutes = Math.max(1, Math.ceil(seconds / 60));
    const parts: string[] = [];
    if (minutes >= 60) parts.push(format(Math.floor(minutes / 60), 'hour'));
    if (minutes % 60 > 0) parts.push(format(minutes % 60, 'minute'));
    return parts.join(' ');
}
