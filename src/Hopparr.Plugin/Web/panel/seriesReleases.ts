import { getSeries, type SeasonView } from '../api';
import { element } from '../dom';
import { seasonName } from '../seasonTitle';
import { fill, language, text } from '../texts';
import { explain, get, post, type ReleaseView, type SeriesReleaseView } from './api';
import { openEpisodeDeletion, seasonOf } from './deletion';
import { effectOn, episodeNames, episodesOf, replacementWarnings } from './episodes';
import { field, select } from './forms';
import { chooseEpisodes } from './importEpisodes';
import type { SeriesToFind } from './navigation';
import { type PageContext, releasePage } from './releasePage';
import { releaseList, size } from './releases';
import { texts } from './texts';
import { badge, toast } from './ui';

type SeriesRelease = ReleaseView & Omit<SeriesReleaseView, 'release'>;

/** The releases of a series, of one season at a time. The page stays when another season is shown. */
export async function seriesReleases(series: SeriesToFind, chooseSeason: (season: number) => void, context: PageContext) {
    const load = () => Promise.all([getSeries(series.tvdbId, language()), episodesOf(series)]);
    let [{ seasons }, inLibrary] = await load();
    let season = firstToSearch(seasons);

    /** What using the release would do to the library. A name that doesn't tell what it covers may cover anything. */
    const effectOf = ({ firstSeason, lastSeason, episodes }: SeriesRelease) => {
        const hasSeason = firstSeason === null || firstSeason <= season.number && season.number <= lastSeason!;
        return effectOn(inLibrary(season.number), episode => hasSeason && (episodes.length === 0 || episodes.includes(episode)));
    };
    /** The library has all that there is of it, and from nowhere else. */
    const isOwned = (release: SeriesRelease) => {
        const { replaced, kept } = effectOf(release);
        return release.inLibrary > 0 && release.inLibrary === replaced.length
            && replaced.length + kept.length >= (release.episodes.length || season.aired);
    };

    const releases = releaseList<SeriesRelease>({
        badges: release => [
            ...release.inLibrary === 0 ? []
                : [badge(isOwned(release) ? texts().alreadyInLibrary : fill(texts().episodesInLibrary, { count: `${release.inLibrary}` }), 'success')],
            badge(contents(release, season.number), 'primary'),
        ],
        size: ({ sizeBytes, bytesPerEpisode, episodes }) => bytesPerEpisode === null || episodes.length === 1
            ? size(sizeBytes)
            : `${size(sizeBytes)} · ${fill(texts().perEpisode, { size: size(bytesPerEpisode) })}`,
        removal: release => isOwned(release) ? () => {
            const { links } = effectOf(release);
            return openEpisodeDeletion(seasonOf(series, season.number), links[0]!.itemId, links, () => void refresh());
        } : undefined,
        warnings: release => {
            const effect = effectOf(release);
            return effect.replaced.length > release.inLibrary ? replacementWarnings(effect) : [];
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
        load: q => releases.load(async () => {
            const found = await get<SeriesReleaseView[]>(`series/${series.tvdbId}/releases`, { season: `${season.number}`, ...q ? { q } : {} });
            return found.map(({ release, ...covered }) => ({ ...release, ...covered }));
        }, q ? texts().noOtherReleases : texts().noSeasonReleases),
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
function contents({ firstSeason, lastSeason, episodes }: SeriesRelease, season: number) {
    if (firstSeason === null) return texts().unknownContents;
    if (episodes.length > 0) return `${firstSeason === season ? '' : `${seasonName(firstSeason)} · `}${episodeNames(episodes)}`;
    return firstSeason === lastSeason ? seasonName(firstSeason) : fill(texts().seasons, { first: `${firstSeason}`, last: `${lastSeason}` });
}
