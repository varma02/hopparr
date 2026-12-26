import { language } from '../texts';

const UNITS = [['GiB', 2 ** 30], ['MiB', 2 ** 20], ['KiB', 2 ** 10]] as const;

/** In GiB, unless that would be 0. */
export function size(bytes: number) {
    const [unit, factor] = UNITS.find(([, factor]) => bytes >= factor / 20) ?? UNITS[2];
    return `${new Intl.NumberFormat(language(), { maximumFractionDigits: 1 }).format(bytes / factor)} ${unit}`;
}
