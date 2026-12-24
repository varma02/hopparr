import type { SeasonRequestView } from './api';
import { fill, text } from './texts';

export const titleOf = ({ title, year }: { title: string; year: number | null }) => year === null ? title : `${title} (${year})`;

/** The year, and the original title when it differs. */
export const subtitle = ({ title, originalTitle, year }: { title: string; originalTitle: string; year: number | null }) =>
    [year, originalTitle !== title && originalTitle].filter(Boolean).join(' · ');

export const seasonName = (number: number) => fill(text('season'), { number: `${number}` });

export const seasonTitle = ({ title, season }: SeasonRequestView) => `${title} · ${seasonName(season)}`;
