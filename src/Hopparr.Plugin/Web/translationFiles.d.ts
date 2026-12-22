import type english from '../../../translations/en.json';

/** The other languages may lack texts. */
export function readTranslations<P extends keyof typeof english>(part: P): Record<string, unknown> & { en: (typeof english)[P] };
