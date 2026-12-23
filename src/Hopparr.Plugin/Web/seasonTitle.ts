import type { SeasonRequestView } from './api';
import { fill, text } from './texts';

export const seasonName = (number: number) => fill(text('season'), { number: `${number}` });

export const seasonTitle = ({ title, season }: SeasonRequestView) => `${title} · ${seasonName(season)}`;
