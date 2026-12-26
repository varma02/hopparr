import { element } from '../dom';
import { fill, text } from '../texts';
import { seasonName } from '../titles';
import type { LibraryFileKind, LibraryVersion, MediaFile, MediaKind, MediaPage } from './api';
import { episodeNames } from './episodes';
import { actionButton } from './forms';
import { languageFacts, languageName } from './languages';
import { size } from './size';
import { texts } from './texts';
import { badge, emptyState, fact, icon, list } from './ui';

const DELETABLE: LibraryFileKind[] = ['Link', 'BrokenLink', 'RealFile'];
export const isDeletable = ({ kind }: MediaFile) => DELETABLE.includes(kind);
export const isPlayable = ({ kind }: MediaFile) => kind !== 'BrokenLink' && kind !== 'Missing';
export const hasLink = ({ kind, video }: MediaFile) => kind === 'Link' && video !== null;

export const totalSize = (files: MediaFile[]) => badge(size(files.reduce((sum, { sizeBytes }) => sum + (sizeBytes ?? 0), 0)));

export const resolutionBadges = (videos: LibraryVersion[]) =>
    [...new Set(videos.flatMap(({ resolution }) => resolution ?? []))].sort((a, b) => b - a)
        .map(resolution => badge(resolution === 480 ? 'SD' : `${resolution}p`, 'primary'));

interface Use {
    /** Undefined when nobody knows which series it is. */
    search?: (season: number) => Promise<void>;
    remove(name: string, files: MediaFile[]): Promise<void>;
    /** The seasons that are open. They stay so when the page is drawn again. */
    opened: Set<number | null>;
}

/** Everything in the folders of a movie or series, with what can be deleted. */
export function mediaFiles(kind: MediaKind, { files, folders }: MediaPage, use: Use) {
    const folderOf = (path: string) => folders.find(folder => path.startsWith(`${folder.path}/`))?.path ?? path.slice(0, path.lastIndexOf('/'));
    const rows = (shown: MediaFile[]) => shown
        .toSorted((a, b) => Number(b.video !== null) - Number(a.video !== null))
        .map(file => fileRow(file, file.path.slice(folderOf(file.path).length + 1), use));
    const notes = folders.flatMap(({ path, obstacle }) => obstacle ? [element('p', 'hopparrHelp', `${texts().folderStays[obstacle]} ${path}`)] : []);
    const heading = element('h2', 'hopparrHeading', texts().files);
    if (files.length === 0) return element('div', 'hopparrStack', heading, ...notes, emptyState(texts().noFiles, 'folder_open'));
    if (kind === 'movies') {
        const groups = groupBy(files, ({ path }) => folderOf(path));
        return element('div', 'hopparrStack', heading, ...notes, ...[...groups].flatMap(([folder, inside]) => [
            ...groups.size > 1 ? [element('div', 'hopparrPath', folder)] : [], list(...rows(inside))]));
    }
    const seasons = [...groupBy(files, ({ season }) => season)].sort(([a], [b]) => (a ?? Infinity) - (b ?? Infinity));
    return element('div', 'hopparrStack', heading, ...notes, list(...seasons.map(([season, inside]) => seasonPart(season, inside, () => rows(inside), use))));
}

function groupBy<T, K>(items: T[], keyOf: (item: T) => K) {
    const groups = new Map<K, T[]>();
    for (const item of items) groups.set(keyOf(item), [...groups.get(keyOf(item)) ?? [], item]);
    return groups;
}

/** Opens to its files. */
function seasonPart(season: number | null, files: MediaFile[], rows: () => Node[], { search, remove, opened }: Use) {
    const name = season === null ? texts().otherFiles : season === 0 ? texts().specials : seasonName(season);
    const episodes = files.filter(({ video }) => video);
    const inside = element('div', 'hopparrEpisodes');
    const show = () => inside.replaceChildren(...opened.has(season) ? rows() : []);
    show();
    const header = disclosure(opened.has(season), [
        element('span', 'hopparrSeasonName', name),
        ...episodes.length === 0 ? [] : [badge(episodeCount(new Set(episodes.flatMap(file => file.episodes)).size || episodes.length))],
        ...resolutionBadges(episodes.filter(isPlayable).map(({ video }) => video!)),
        totalSize(files),
    ], isOpen => {
        if (isOpen) opened.add(season);
        else opened.delete(season);
        show();
    });
    return element('div', 'hp-list-row hopparrSeasonPart',
        element('div', 'hopparrTitleRow', header, element('div', 'hopparrButtons',
            ...season && search ? [about(name, actionButton(texts().find, () => search(season), '', 'search'))] : [],
            ...season !== null && files.some(isDeletable) ? [about(name, actionButton(texts().remove, () => remove(name, files.filter(isDeletable)), 'hp-btn-ghost hp-error', 'delete'))] : [])),
        ...episodes.length === 0 ? [] : [element('div', 'hopparrFacts',
            fact('volume_up', `${texts().audio} ${languagesOf(episodes, 'audioLanguages')}`),
            fact('subtitles', `${texts().subtitles} ${languagesOf(episodes, 'subtitleLanguages')}`))],
        inside);
}

/** @param name Within the folder. */
function fileRow(file: MediaFile, name: string, { remove }: Use) {
    const { path, kind, sizeBytes, video, episodes, title } = file;
    const episode = [episodeNames(episodes), title].filter(Boolean).join(' · ');
    const isThere = isPlayable(file);
    return element('div', 'hp-list-row hopparrFile',
        element('div', 'hopparrRowBody',
            element('div', 'hopparrTitleBadges',
                element('span', video ? 'hopparrEpisodeName' : 'hopparrPath', episode || name),
                ...video ? resolutionBadges([video]) : [],
                ...sizeBytes === null ? [] : [badge(size(sizeBytes))]),
            // For a picture or a text it is enough to know that it is there.
            ...video || !isThere ? [element('div', 'hopparrFacts',
                ...video ? languageFacts(video.audioLanguages, video.subtitleLanguages) : [],
                fact(isThere ? 'link' : 'error_outline', texts().fileKinds[kind], isThere ? '' : 'hopparrProblem'))] : [],
            ...video ? [element('div', 'hopparrPath', path)] : []),
        ...isDeletable(file) ? [element('div', 'hopparrButtons', about(episode || name, actionButton(texts().delete, () => remove(episode || name, [file]), 'hp-btn-ghost hp-error', 'delete')))] : []);
}

/** Many buttons here have the same name. A screen reader also says of what each one is. */
function about(name: string, created: HTMLButtonElement) {
    created.title = name;
    return created;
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

export const episodeCount = (count: number) => count === 1 ? text('episode') : fill(text('episodes'), { count: `${count}` });

/** For example "Hungarian (8/10), English" when two of ten episodes are only in English. */
function languagesOf(episodes: MediaFile[], kind: 'audioLanguages' | 'subtitleLanguages') {
    const counts = new Map<string, number>();
    for (const { video } of episodes) for (const language of new Set(video![kind])) counts.set(language, (counts.get(language) ?? 0) + 1);
    return [...counts].sort(([, a], [, b]) => b - a)
        .map(([language, count]) => languageName(language) + (count === episodes.length ? '' : ` (${count}/${episodes.length})`))
        .join(', ') || texts().unknownLanguages;
}
