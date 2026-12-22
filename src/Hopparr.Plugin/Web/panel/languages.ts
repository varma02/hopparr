import { language } from '../texts';
import { texts } from './texts';

/** Stands for the language the movie was made in. */
export const ORIGINAL = 'original';

/** The languages Hopparr recognizes in releases; see the container's TechInfoParser. */
export const LANGUAGES = [
    'hu', 'en', 'de', 'fr', 'es', 'it', 'pt', 'nl', 'pl', 'cs', 'sk', 'sl', 'hr', 'sr', 'ro', 'bg', 'el', 'tr', 'ru', 'uk', 'sv',
    'no', 'da', 'fi', 'ar', 'he', 'hi', 'th', 'id', 'ms', 'vi', 'ja', 'ko', 'zh',
];

export const languageName = (code: string) => code === ORIGINAL
    ? texts().original
    : new Intl.DisplayNames(language(), { type: 'language' }).of(code)!;
