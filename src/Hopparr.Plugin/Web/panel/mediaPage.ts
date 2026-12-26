import { getSeries } from '../api';
import { element } from '../dom';
import { duration } from '../duration';
import { titleOf } from '../titles';
import { changes, explain, get, type MediaKey, type MediaKind, type MediaPage } from './api';
import { openDeletion } from './deletion';
import { episodeOrder } from './episodeOrder';
import { actionButton, field, isFresh, latestContent } from './forms';
import { chooseEpisodes } from './importEpisodes';
import { chooseFile } from './importFile';
import { languageFacts } from './languages';
import { hasLink, isDeletable, isPlayable, mediaFiles, resolutionBadges, totalSize } from './mediaFiles';
import { ICONS, itemPoster } from './mediaGrid';
import { movieReleases } from './movieReleases';
import type { SearchToOpen, View } from './navigation';
import { firstToSearch, hasSeasons, seasonSelect, seriesReleases } from './seriesReleases';
import { texts } from './texts';
import { alert, button, fact, harmlessButton, modal, poster, toast } from './ui';

/**
 * All about one movie or series, and what can be done with it.
 * @param toGrid Goes back to all of them. Gets which items were removed from Jellyfin's library.
 */
export function mediaPage(kind: MediaKind, go: (view: View) => void, toGrid: (removed: string[]) => void) {
    const content = latestContent();
    /** What is on the page. Opening it again loads nothing, unless something was changed since or it failed. */
    let shown: string | undefined;
    let loadedAt = 0;
    const opened = new Set<number | null>();
    let loading: Promise<MediaPage | undefined> = Promise.resolve(undefined);

    const open = (media: MediaKey, isBack: boolean, search?: SearchToOpen) => {
        const key = JSON.stringify([media, changes]);
        if (key !== shown || !isBack && !isFresh(loadedAt)) {
            shown = key;
            loadedAt = Date.now();
            opened.clear();
            loading = load(media);
        }
        if (search) {
            void loading.then(async page => {
                // The admin may have gone on in the meantime.
                if (page && shown === key && content.root.offsetParent) await searchManually(page, media, search.season);
            }).catch(async error => toast(await explain(error), 'error'));
        }
    };

    const load = async (media: MediaKey) => {
        const key = shown;
        let page: MediaPage | undefined;
        await content.show('', async () => {
            page = await fetch(media);
            return draw(page, media);
        });
        if (page) focusHeading();
        else if (shown === key) shown = undefined;
        return page;
    };

    const fetch = ({ id, itemId }: MediaKey) => get<MediaPage>(`media/${kind}`, { ...id === null ? {} : { id: `${id}` }, ...itemId === null ? {} : { itemId } });

    /** When what had the focus is gone. */
    const focusHeading = () => {
        if (document.activeElement === document.body) content.root.querySelector('h2')?.focus({ preventScroll: true });
    };

    /** After a change. What is on the screen stays until the answer is there. */
    const refresh = async (media: MediaKey) => {
        const key = shown = JSON.stringify([media, changes]);
        try {
            const page = await fetch(media);
            if (shown !== key) return;
            loading = Promise.resolve(page);
            loadedAt = Date.now();
            content.root.replaceChildren(...draw(page, media));
            focusHeading();
        } catch (error) {
            if (shown === key) shown = undefined;
            toast(await explain(error), 'error');
        }
    };

    const searchManually = async (page: MediaPage, media: MediaKey, season?: number) => {
        const before = changes;
        const isDownloading = kind === 'movies' ? await movieReleases(page) : await seriesReleases(page, season);
        if (isDownloading) go({ tab: 'requests' });
        // Something in the library may have been removed there.
        else if (changes !== before) await refresh(media);
    };

    const importDownload = async ({ info }: MediaPage) => {
        const isChosen = kind === 'movies' ? await chooseFile({ tmdbId: info.id!, title: info.title, year: info.year }) : await importSeason(info);
        if (isChosen) go({ tab: 'requests' });
    };

    const remove = async ({ info, items, files }: MediaPage, media: MediaKey) => {
        const result = await openDeletion(titleOf(info), kind, { media, paths: null, hasLinks: files.some(hasLink) });
        if (result === 'Deleted') toGrid(items);
        else if (result) await refresh(media);
    };

    const draw = (page: MediaPage, media: MediaKey) => {
        const { info, items, files, folders } = page;
        const title = titleOf(info);
        const heading = element('h2', 'hopparrHeading', title);
        heading.tabIndex = -1;
        const videos = files.filter(isPlayable).flatMap(({ video }) => video ?? []);
        const languages = (of: 'audioLanguages' | 'subtitleLanguages') => [...new Set(videos.flatMap(video => video[of]))];
        const genres = info.genres.map(genre => (kind === 'series' && (texts().seriesGenres as Record<string, string>)[genre]) || genre);
        const isKnown = info.id !== null;
        return [
            element('div', 'hp-card hopparrMovieHeader',
                poster(info.posterUrl ?? (items[0] ? itemPoster(items[0], 480) : null), ICONS[kind]),
                element('div', 'hopparrRowBody',
                    button(texts().tabs[kind], () => toGrid([]), 'hp-btn-ghost hopparrBack', 'arrow_back'),
                    heading,
                    ...info.originalTitle && info.originalTitle !== info.title ? [element('div', 'hopparrMuted', info.originalTitle)] : [],
                    ...files.length === 0 ? [] : [element('div', 'hopparrBadges', ...resolutionBadges(videos), totalSize(files))],
                    ...info.overview ? [element('p', '', info.overview)] : [],
                    element('div', 'hopparrFacts',
                        ...info.runtimeMinutes ? [fact('schedule', duration(info.runtimeMinutes * 60))] : [],
                        ...genres.length > 0 ? [fact('local_offer', genres.join(', '))] : [],
                        ...videos.length > 0 ? languageFacts(languages('audioLanguages'), languages('subtitleLanguages')) : [],
                        ...links(kind, info)),
                    ...folders.map(({ path }) => element('div', 'hopparrPath', path)),
                    ...isKnown ? [] : [alert(texts().unknownMedia[kind], 'warning', 'warning')]),
                element('div', 'hopparrButtons',
                    ...isKnown ? [
                        actionButton(texts().importDownload, () => importDownload(page), '', 'drive_file_move'),
                        actionButton(texts().manualSearch, () => searchManually(page, media), 'hp-btn-primary', 'search'),
                    ] : [],
                    ...files.some(isDeletable) ? [actionButton(texts().remove, () => remove(page, media), 'hp-btn-ghost hp-error', 'delete')] : [])),
            ...files.length === 0 ? [] : [mediaFiles(kind, page, {
                search: isKnown ? season => searchManually(page, media, season) : undefined,
                opened,
                remove: async (name, chosen) => {
                    if (await openDeletion(`${title} · ${name}`, kind, { media, paths: chosen.map(({ path }) => path), hasLinks: chosen.some(hasLink) })) await refresh(media);
                },
            })],
            ...kind === 'series' && info.id !== null ? [episodeOrder(info.id)] : [],
        ];
    };

    return { root: content.root, open };
}

/** The season comes first, because the files are assigned to its episodes. */
async function importSeason({ id, imdbId, title, year }: MediaPage['info']) {
    const dialog = modal();
    const { seasons } = await getSeries(id!);
    if (!hasSeasons(seasons)) return false;
    const season = seasonSelect(seasons);
    season.value = `${firstToSearch(seasons).number}`;
    let isChosen = false;
    dialog.show(`${texts().importDownload}: ${title}`, [field(texts().season, season)], [
        harmlessButton(texts().cancel, dialog.close),
        button(texts().next, () => {
            isChosen = true;
            dialog.close();
        }, 'hp-btn-primary'),
    ]);
    await dialog.open();
    return isChosen && chooseEpisodes({ tvdbId: id!, imdbId, title, year }, Number(season.value));
}

function links(kind: MediaKind, { id, imdbId }: MediaPage['info']) {
    const addresses: Record<string, string> = {
        ...imdbId && { [`IMDb: ${imdbId}`]: `https://www.imdb.com/title/${encodeURIComponent(imdbId)}` },
        ...id !== null && (kind === 'movies' ? { [`TMDB: ${id}`]: `https://www.themoviedb.org/movie/${id}` } : { [`TVDB: ${id}`]: `https://thetvdb.com/dereferrer/series/${id}` }),
    };
    return Object.entries(addresses).map(([name, address]) => {
        const link = element('a', 'hopparrFact', name);
        link.href = address;
        link.target = '_blank';
        link.rel = 'noreferrer';
        return link;
    });
}
