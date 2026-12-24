import { findSeriesInLibrary, type SeriesResult } from '../api';
import { fill } from '../texts';
import { seasonName, titleOf } from '../titles';
import { get, type LibraryEpisodeView, type LibraryFileKind, type LibrarySeasonView } from './api';
import { texts } from './texts';

export const seasonOf = (series: { title: string; year: number | null }, season: number) =>
    `${titleOf(series)} · ${season === 0 ? texts().specials : seasonName(season)}`;

const episodeName = (episode: number) => `E${`${episode}`.padStart(2, '0')}`;

/** For example "E04, E07-E09". */
export function episodeNames(episodes: number[]) {
    const ranges: [first: number, last: number][] = [];
    for (const episode of [...new Set(episodes)].sort((a, b) => a - b)) {
        const range = ranges.at(-1);
        if (range?.[1] === episode - 1) range[1] = episode;
        else ranges.push([episode, episode]);
    }
    return ranges.map(range => [...new Set(range)].map(episodeName).join('-')).join(', ');
}

/** With the series in Jellyfin that it belongs to. */
export type OwnedEpisode = LibraryEpisodeView & { itemId: string };

/** Tells what the library has of a season. */
export async function episodesOf(series: Pick<SeriesResult, 'tvdbId' | 'imdbId'>): Promise<(season: number) => OwnedEpisode[]> {
    const seasons = (await Promise.all((await findSeriesInLibrary(series)).map(async itemId =>
        (await get<LibrarySeasonView[]>(`library/series/${itemId}`)).map(season => ({ ...season, itemId }))))).flat();
    return wanted => seasons.filter(({ number }) => number === wanted).flatMap(({ itemId, episodes }) => episodes.map(episode => ({ ...episode, itemId })));
}

/** What happens to these episodes in the library when other files are used for some of them: only links are replaced. */
export function effectOn(present: OwnedEpisode[], isUsed: (episode: number) => boolean) {
    const ofKind = (kind: LibraryFileKind) => present.filter(({ numbers, file }) => file.kind === kind && numbers.some(isUsed));
    const episodes = (chosen: OwnedEpisode[]) => [...new Set(chosen.flatMap(({ numbers }) => numbers.filter(isUsed)))];
    const links = ofKind('Link');
    return { links, replaced: episodes(links), kept: episodes(ofKind('RealFile')) };
}

/** Says it, when there is something to replace. */
export const replacementWarnings = ({ replaced, kept }: { replaced: number[]; kept: number[] }) => replaced.length === 0 ? [] : [
    fill(texts().replaced, { episodes: episodeNames(replaced) }),
    ...kept.length === 0 ? [] : [fill(texts().notReplaced, { episodes: episodeNames(kept) })],
];
