import { language } from '../texts';
import { texts } from './texts';
import { fact } from './ui';

/** Stands for the language the movie was made in. */
export const ORIGINAL = 'original';

/** The languages Hopparr recognizes in releases; see the container's TechInfoParser. */
export const LANGUAGES = [
    'hu', 'en', 'de', 'fr', 'es', 'it', 'pt', 'nl', 'pl', 'cs', 'sk', 'sl', 'hr', 'sr', 'ro', 'bg', 'el', 'tr', 'ru', 'uk', 'sv',
    'no', 'da', 'fi', 'ar', 'he', 'hi', 'th', 'id', 'ms', 'vi', 'ja', 'ko', 'zh',
];

export function languageName(code: string) {
    if (code === ORIGINAL) return texts().original;
    try {
        return new Intl.DisplayNames(language(), { type: 'language' }).of(code)!;
    } catch {
        // Library files can carry any text as their language.
        return code;
    }
}

const languageNames = (codes: string[]) => codes.map(languageName).join(', ') || texts().unknownLanguages;

export const languageFacts = (audio: string[], subtitles: string[], isAudioGuessed = false) => [
    fact('volume_up', `${texts().audio} ${languageNames(audio)}${isAudioGuessed && audio.length > 0 ? ` ${texts().guessed}` : ''}`),
    fact('subtitles', `${texts().subtitles} ${languageNames(subtitles)}`),
];
