import { translated } from '../texts';
import { readTranslations } from '../translationFiles.js' with { type: 'macro' };

const all = readTranslations('panel');

export const texts = translated(all);

/** Every language there is a translation for. */
export const TRANSLATIONS = Object.keys(all);

export type Texts = ReturnType<typeof texts>;
export type Tab = keyof Texts['tabs'];
export type Connection = keyof Texts['connections'];
