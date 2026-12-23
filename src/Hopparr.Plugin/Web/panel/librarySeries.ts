import { element } from '../dom';
import { seasonName } from '../seasonTitle';
import { fill, text } from '../texts';
import { explain, get, type LibraryEpisodeView, type LibrarySeasonView, type LibrarySeriesPage, type LibrarySeriesView } from './api';
import { isDeletable, openEpisodeDeletion, seasonOf, titleOf } from './deletion';
import { episodeNames } from './episodes';
import { actionButton } from './forms';
import { languageName } from './languages';
import { itemPoster, librarySection, resolutionBadge, versionBadges, versionDetails } from './library';
import { place } from './longList';
import type { View } from './navigation';
import { fact, size } from './releases';
import { texts } from './texts';
import { badge, button, icon, poster, problemAlert, waiting } from './ui';

/** The series Jellyfin has. Each opens to its seasons, and these to their episodes. */
export function librarySeriesSection(go: (view: View) => void) {
    /** By series. They stay open when a row is drawn again. */
    const opened = new Map<string, HTMLElement>();

    const seriesRow = (series: LibrarySeriesView, onDeleted: () => Promise<void>) => {
        const body = element('div', 'hopparrRowBody');
        const header = disclosure(opened.has(series.itemId),
            [
                element('span', 'hopparrRowTitle', titleOf(series)),
                ...series.seasons > 0 ? [badge(seasonCount(series.seasons))] : [],
                badge(episodeCount(series.episodes)),
                badge(size(series.sizeBytes)),
            ],
            isOpen => {
                if (isOpen) opened.set(series.itemId, seasonList(series, onDeleted));
                else opened.delete(series.itemId);
                show();
            });
        const show = () => place(body, [header, ...opened.has(series.itemId) ? [opened.get(series.itemId)!] : []]);
        show();
        return element('div', 'hp-list-row hopparrLibrarySeries', poster(itemPoster(series.itemId, 240), 'tv'), body);
    };

    const seasonList = (series: LibrarySeriesView, onDeleted: () => Promise<void>) => {
        const root = element('div', 'hopparrSeasonList', waiting());
        const openSeasons = new Set<number>();
        const load = async () => {
            try {
                const seasons = await get<LibrarySeasonView[]>(`library/series/${series.itemId}`);
                root.replaceChildren(...seasons.map(season => seasonPart(season)));
            } catch (error) {
                root.replaceChildren(problemAlert(await explain(error)));
            }
        };
        const remove = (title: string, episodes: LibraryEpisodeView[]) => openEpisodeDeletion(title, series.itemId, episodes, () => {
            void load();
            void onDeleted();
        });
        const removeButton = (title: string, episodes: LibraryEpisodeView[]) => episodes.some(({ file }) => isDeletable(file))
            ? [actionButton(texts().remove, () => remove(title, episodes), 'hp-btn-ghost hp-error', 'delete')] : [];

        const seasonPart = ({ number, episodes }: LibrarySeasonView) => {
            const list = element('div', 'hopparrEpisodes');
            const show = () => list.replaceChildren(...openSeasons.has(number) ? episodes.map(episode => episodeRow(episode, number)) : []);
            const header = disclosure(openSeasons.has(number), [
                element('span', 'hopparrSeasonName', number === 0 ? texts().specials : seasonName(number)),
                ...seasonBadges(episodes),
            ], isOpen => {
                if (isOpen) openSeasons.add(number);
                else openSeasons.delete(number);
                show();
            });
            show();
            return element('div', 'hopparrSeasonPart',
                element('div', 'hopparrTitleRow', header, element('div', 'hopparrButtons',
                    ...number === 0 ? [] : [button(texts().find, () => findReleases(series, number), '', 'search')],
                    ...removeButton(seasonOf(series, number), episodes))),
                element('div', 'hopparrFacts',
                    fact('volume_up', `${texts().audio} ${languagesOf(episodes, 'audioLanguages')}`),
                    fact('subtitles', `${texts().subtitles} ${languagesOf(episodes, 'subtitleLanguages')}`)),
                list);
        };

        const episodeRow = (episode: LibraryEpisodeView, season: number) => {
            const name = [episodeNames(episode.numbers), episode.title].filter(Boolean).join(' · ') || texts().unknownEpisode;
            return element('div', 'hopparrVersion',
                element('div', 'hopparrRowBody',
                    element('div', 'hopparrTitleBadges', element('span', 'hopparrEpisodeName', name), ...versionBadges(episode.file)),
                    ...versionDetails(episode.file)),
                element('div', 'hopparrButtons', ...removeButton(`${seasonOf(series, season)} · ${name}`, [episode])));
        };

        void load();
        return root;
    };

    /** Without a TVDB ID the admin has to say which series it is. */
    const findReleases = ({ itemId, tvdbId, imdbId, title, year }: LibrarySeriesView, season: number) => go(tvdbId === null
        ? { tab: 'search', query: imdbId ?? title }
        : { tab: 'search', series: { tvdbId, imdbId, title, year, posterUrl: itemPoster(itemId, 480) }, season });

    return librarySection<LibrarySeriesView, LibrarySeriesPage>({
        path: 'library/series',
        icon: 'tv',
        itemsOf: page => page.series,
        noMatch: texts().noLibrarySeries,
        empty: texts().emptySeriesLibrary,
        rowOf: seriesRow,
        onReload: () => opened.clear(),
    });
}

/** A heading that opens what is below it. */
function disclosure(isOpen: boolean, content: Node[], onToggle: (isOpen: boolean) => void) {
    const created = element('button', 'hopparrDisclosure', icon('expand_more'), element('span', 'hopparrTitleBadges', ...content));
    created.type = 'button';
    created.ariaExpanded = `${isOpen}`;
    created.addEventListener('click', () => {
        const isOpened = created.ariaExpanded !== 'true';
        created.ariaExpanded = `${isOpened}`;
        onToggle(isOpened);
    });
    return created;
}

const seasonCount = (count: number) => count === 1 ? texts().oneSeason : fill(texts().manySeasons, { count: `${count}` });
const episodeCount = (count: number) => count === 1 ? text('episode') : fill(text('episodes'), { count: `${count}` });

function seasonBadges(episodes: LibraryEpisodeView[]) {
    const files = episodes.map(({ file }) => file);
    const resolutions = [...new Set(files.flatMap(({ resolution }) => resolution ?? []))].sort((a, b) => b - a);
    return [
        badge(episodeCount(new Set(episodes.flatMap(({ numbers }) => numbers)).size || episodes.length)),
        ...resolutions.map(resolutionBadge),
        badge(size(files.reduce((sum, { sizeBytes }) => sum + (sizeBytes ?? 0), 0))),
    ];
}

/** For example "Hungarian (8/10), English" when two of ten episodes are only in English. */
function languagesOf(episodes: LibraryEpisodeView[], kind: 'audioLanguages' | 'subtitleLanguages') {
    const counts = new Map<string, number>();
    for (const { file } of episodes) for (const language of new Set(file[kind])) counts.set(language, (counts.get(language) ?? 0) + 1);
    return [...counts].sort(([, a], [, b]) => b - a)
        .map(([language, count]) => languageName(language) + (count === episodes.length ? '' : ` (${count}/${episodes.length})`))
        .join(', ') || texts().unknownLanguages;
}
