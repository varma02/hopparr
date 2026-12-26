import { getSeries, type SeasonView } from '../api';
import { element } from '../dom';
import { fill, text } from '../texts';
import { seasonName, titleOf } from '../titles';
import { explain, get, type MediaPage, post, type SeriesReleaseView } from './api';
import { openDeletion } from './deletion';
import { effectOn, episodeNames, episodesOf, replacementWarnings, seasonOf } from './episodes';
import { field, select } from './forms';
import { releaseDialog } from './releaseDialog';
import { releaseList } from './releases';
import { size } from './size';
import { texts } from './texts';
import { badge, toast } from './ui';

/**
 * Shows the releases of a series, of one season at a time. Answers whether one is being downloaded.
 * @param wanted The season to begin with. Without one it is the one that most likely needs a search.
 */
export async function seriesReleases({ info }: MediaPage, wanted?: number) {
    const dialog = releaseDialog();
    const series = { tvdbId: info.id!, imdbId: info.imdbId, title: info.title, year: info.year };
    const load = () => Promise.all([getSeries(series.tvdbId), episodesOf(series)]);
    let [{ seasons }, inLibrary] = await load();
    if (!hasSeasons(seasons)) return false;
    let season = seasons.find(({ number }) => number === wanted) ?? firstToSearch(seasons);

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
        removal: found => isOwned(found) ? async () => {
            const { links } = effectOf(found);
            const deletion = { media: { id: series.tvdbId, itemId: null }, paths: links.map(({ file }) => file.path), hasLinks: true };
            if (await openDeletion(seasonOf(series, season.number), 'series', deletion)) await refresh();
        } : undefined,
        warnings: found => {
            const effect = effectOf(found);
            return effect.replaced.length > found.inLibrary ? replacementWarnings(effect) : [];
        },
        download: ({ torrentId, name }) => post(`series/${series.tvdbId}/download`, { season: season.number, torrentId, name }),
        onDownload: dialog.done,
    });

    const choice = seasonSelect(seasons);
    const progress = element('p', 'hopparrHelp');
    let words = '';
    const search = () => {
        choice.value = `${season.number}`;
        progress.textContent = fill(text('episodesThere'), { there: `${season.inLibrary}`, count: `${season.episodes}` });
        void releases.load(
            () => get<SeriesReleaseView[]>(`series/${series.tvdbId}/releases`, { season: `${season.number}`, ...words ? { q: words } : {} }),
            words ? texts().noOtherReleases : texts().noSeasonReleases);
    };
    choice.addEventListener('change', () => {
        season = seasons.find(({ number }) => `${number}` === choice.value)!;
        search();
    });
    const refresh = async () => {
        try {
            [{ seasons }, inLibrary] = await load();
            season = seasons.find(({ number }) => number === season.number) ?? season;
            search();
        } catch (error) {
            toast(await explain(error), 'error');
        }
    };
    return dialog.open({
        title: titleOf(series),
        otherWords: texts().otherWordsForSeason,
        choices: [field(texts().season, choice), releases.sort],
        releases: element('div', 'hopparrStack', progress, releases.root),
        load: q => {
            words = q;
            search();
        },
    });
}

export const seasonSelect = (seasons: SeasonView[]) => select(seasons.map(({ number }) => [`${number}`, seasonName(number)]));

/** Says so when there are none. */
export function hasSeasons(seasons: SeasonView[]) {
    if (seasons.length === 0) toast(texts().noSeasons, 'error');
    return seasons.length > 0;
}

/** The first one of which something is missing, or else the latest. */
export const firstToSearch = (seasons: SeasonView[]) =>
    (seasons.find(({ aired, inLibrary }) => aired > inLibrary) ?? seasons.findLast(({ aired }) => aired > 0) ?? seasons[0])!;

/** For example "E05", "Season 2" or "Seasons 1-5". */
function contents({ firstSeason, lastSeason, episodes }: SeriesReleaseView, season: number) {
    if (firstSeason === null) return texts().unknownContents;
    if (episodes.length > 0) return `${firstSeason === season ? '' : `${seasonName(firstSeason)} · `}${episodeNames(episodes)}`;
    return firstSeason === lastSeason ? seasonName(firstSeason) : fill(texts().seasons, { first: `${firstSeason}`, last: `${lastSeason}` });
}
