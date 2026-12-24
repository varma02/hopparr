import { getSeries, type SeasonView } from '../api';
import { element } from '../dom';
import { fill, text } from '../texts';
import { seasonName } from '../titles';
import { explain, get, post, type SeriesReleaseView } from './api';
import { openEpisodeDeletion } from './deletion';
import { effectOn, episodeNames, episodesOf, replacementWarnings, seasonOf } from './episodes';
import { field, select } from './forms';
import { chooseEpisodes } from './importEpisodes';
import type { SeriesToFind } from './navigation';
import { type PageContext, releasePage } from './releasePage';
import { releaseList } from './releases';
import { size } from './size';
import { texts } from './texts';
import { badge, toast } from './ui';

/** The releases of a series, of one season at a time. The page stays when another season is shown. */
export async function seriesReleases(series: SeriesToFind, chooseSeason: (season: number) => void, context: PageContext) {
    const load = () => Promise.all([getSeries(series.tvdbId), episodesOf(series)]);
    let [{ seasons }, inLibrary] = await load();
    let season = firstToSearch(seasons);

    /** What using the release would do to the library. A name that doesn't tell what it covers may cover anything. */
    const effectOf = ({ firstSeason, lastSeason, episodes }: SeriesReleaseView) => {
        const hasSeason = firstSeason === null || firstSeason <= season.number && season.number <= lastSeason!;
        return effectOn(inLibrary(season.number), episode => hasSeason && (episodes.length === 0 || episodes.includes(episode)));
    };
    /** The library has all that there is of it, and from nowhere else. */
    const isOwned = (found: SeriesReleaseView) => {
        const { replaced, kept } = effectOf(found);
        return found.inLibrary > 0 && found.inLibrary === replaced.length
            && replaced.length + kept.length >= (found.episodes.length || season.aired);
    };

    const releases = releaseList<SeriesReleaseView>({
        badges: found => [
            ...found.inLibrary === 0 ? []
                : [badge(isOwned(found) ? texts().alreadyInLibrary : fill(texts().episodesInLibrary, { count: `${found.inLibrary}` }), 'success')],
            badge(contents(found, season.number), 'primary'),
        ],
        size: ({ release: { sizeBytes }, bytesPerEpisode, episodes }) => bytesPerEpisode === null || episodes.length === 1
            ? size(sizeBytes)
            : `${size(sizeBytes)} · ${fill(texts().perEpisode, { size: size(bytesPerEpisode) })}`,
        removal: found => isOwned(found) ? () => {
            const { links } = effectOf(found);
            return openEpisodeDeletion(seasonOf(series, season.number), links[0]!.itemId, links, () => void refresh());
        } : undefined,
        warnings: found => {
            const effect = effectOf(found);
            return effect.replaced.length > found.inLibrary ? replacementWarnings(effect) : [];
        },
        download: ({ torrentId, name }) => post(`series/${series.tvdbId}/download`, { season: season.number, torrentId, name }),
        onDownload: context.onDownload,
    });

    const choice = select(seasons.map(({ number }) => [`${number}`, seasonName(number)]));
    choice.addEventListener('change', () => chooseSeason(Number(choice.value)));
    const progress = element('p', 'hopparrHelp');
    const { content, words, search } = releasePage({
        media: series,
        icon: 'tv',
        details: [progress],
        otherWords: texts().otherWordsForSeason,
        chooseFile: () => chooseEpisodes(series, season.number),
        choices: [field(texts().season, choice), releases.sort],
        releases: releases.root,
        load: q => releases.load(
            () => get<SeriesReleaseView[]>(`series/${series.tvdbId}/releases`, { season: `${season.number}`, ...q ? { q } : {} }),
            q ? texts().noOtherReleases : texts().noSeasonReleases),
    }, context);

    /** Without a season it is the one that most likely needs a search. */
    const show = (wanted?: number) => {
        season = seasons.find(({ number }) => number === wanted) ?? firstToSearch(seasons);
        choice.value = `${season.number}`;
        progress.textContent = fill(text('episodesThere'), { there: `${season.inLibrary}`, count: `${season.episodes}` });
        words.value = '';
        search();
    };
    const refresh = async () => {
        try {
            [{ seasons }, inLibrary] = await load();
            show(season.number);
        } catch (error) {
            toast(await explain(error), 'error');
        }
    };
    return { content, show };
}

/** The first one of which something is missing, or else the latest. */
const firstToSearch = (seasons: SeasonView[]) =>
    (seasons.find(({ aired, inLibrary }) => aired > inLibrary) ?? seasons.findLast(({ aired }) => aired > 0) ?? seasons[0])!;

/** For example "E05", "Season 2" or "Seasons 1-5". */
function contents({ firstSeason, lastSeason, episodes }: SeriesReleaseView, season: number) {
    if (firstSeason === null) return texts().unknownContents;
    if (episodes.length > 0) return `${firstSeason === season ? '' : `${seasonName(firstSeason)} · `}${episodeNames(episodes)}`;
    return firstSeason === lastSeason ? seasonName(firstSeason) : fill(texts().seasons, { first: `${firstSeason}`, last: `${lastSeason}` });
}
