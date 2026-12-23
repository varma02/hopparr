import { readTranslations } from './translationFiles.js' with { type: 'macro' };

/** Jellyfin keeps its display language here, for example "hu" or "en-us". */
const displayLanguage = () => document.documentElement.lang.toLowerCase();

export const language = () => displayLanguage().split('-')[0]!;

/** The texts in the display language, and in English where a translation lacks one. */
export function translated<T extends object>(all: Record<string, unknown> & { en: T }) {
    const complete = new Map<string, T>();
    return () => {
        const name = [displayLanguage(), language()].find(name => name in all) ?? 'en';
        if (!complete.has(name)) complete.set(name, merge(all.en, all[name]));
        return complete.get(name)!;
    };
}

function merge<T>(english: T, translation: unknown): T {
    if (typeof english !== 'object' || english === null) return typeof translation === 'string' ? translation as T : english;
    return Object.fromEntries(Object.entries(english).map(([key, value]) =>
        [key, merge(value, (translation as Record<string, unknown> | undefined)?.[key])])) as T;
}

/** Puts values in the places marked {name}. */
export const fill = (template: string, values: Record<string, string>) => template.replace(/\{(\w+)\}/g, (_, name: string) => values[name]!);

export const percent = (share: number) => new Intl.NumberFormat(language(), { style: 'percent' }).format(share);

const userTexts = translated(readTranslations('user'));

export const text = (key: keyof ReturnType<typeof userTexts>) => userTexts()[key];
