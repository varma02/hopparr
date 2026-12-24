import { element } from '../dom';
import { duration } from '../duration';
import { fill } from '../texts';
import {
    ask, type DeletionPreview, type DeletionResult, errorCode, explain, get, type LibraryCopy, type LibraryEpisodeView, type LibraryFileKind, post,
    type VersionDeletionPreview,
} from './api';
import { episodeNames } from './episodes';
import { actionButton, choice } from './forms';
import { texts } from './texts';
import { alert, harmlessButton, modal, problemAlert } from './ui';

const DELETABLE: LibraryFileKind[] = ['Link', 'BrokenLink', 'RealFile'];
export const isDeletable = ({ kind }: { kind: LibraryFileKind }) => DELETABLE.includes(kind);

/** What the dialog is about. */
interface Deletion<P extends DeletionPreview> {
    title: string;
    preview: () => Promise<P>;
    /** What becomes of the videos themselves. */
    describe: (preview: P) => Node[];
    /** Deletes what the preview showed, and these of its torrents. */
    remove: (preview: P, torrents: string[]) => Promise<DeletionResult>;
}

/** Deletes a version of a movie. */
export function openDeletion(title: string, { itemId, versionId }: LibraryCopy, onDeleted: () => void, isLinkBroken = false) {
    const path = `library/movies/${itemId}/versions/${versionId}/deletion`;
    return openDialog({
        title,
        preview: async () => {
            const { linkTarget, deletion } = await get<VersionDeletionPreview>(path);
            return { ...deletion, linkTarget };
        },
        describe: ({ linkTarget }) => linkTarget === null
            ? [alert(texts().realFileWarning, 'warning', 'warning')]
            : list(isLinkBroken ? texts().targetGone : texts().targetStays, [linkTarget]),
        remove: ({ linkTarget, otherLinks }, torrents) => post<DeletionResult>(path, { linkTarget, torrents, otherLinks }),
    }, onDeleted);
}

/** Deletes these files of a series, as far as they can be deleted. */
export function openEpisodeDeletion(title: string, itemId: string, episodes: LibraryEpisodeView[], onDeleted: () => void) {
    const deletable = episodes.filter(({ file }) => isDeletable(file));
    const versionIds = deletable.map(({ file }) => file.versionId);
    const realFiles = deletable.filter(({ file }) => file.kind === 'RealFile').flatMap(({ numbers }) => numbers);
    return openDialog({
        title,
        preview: () => ask<DeletionPreview>(`library/series/${itemId}/deletion-preview`, { versionIds }),
        describe: () => [
            ...deletable.some(({ file }) => file.kind === 'Link') ? [element('p', '', texts().targetsStay)] : [],
            ...deletable.some(({ file }) => file.kind === 'RealFile')
                ? [alert(fill(texts().realEpisodesWarning, { episodes: episodeNames(realFiles) || '?' }), 'warning', 'warning')]
                : [],
        ],
        remove: ({ files, otherLinks }, torrents) => post<DeletionResult>(`library/series/${itemId}/deletion`, { versionIds, files, torrents, otherLinks }),
    }, onDeleted);
}

/** Shows what the deletion would do, and deletes only what was shown and accepted. */
async function openDialog<P extends DeletionPreview>({ title, preview, describe, remove }: Deletion<P>, onDeleted: () => void) {
    const dialog = modal();

    const showPreview = (preview: P, notice?: string) => {
        const hasTorrents = preview.torrents.length > 0;
        const onlyLibrary = choice('hopparrDeletion', texts().onlyLibrary);
        const withTorrents = choice('hopparrDeletion', texts().withTorrents);
        onlyLibrary.input.checked = true;
        dialog.show(`${texts().delete}: ${title}`, [
            ...notice ? [problemAlert(notice)] : [],
            ...list(texts().filesDeleted, preview.files),
            ...describe(preview),
            ...hasTorrents ? [
                ...list(texts().torrentsWithFile, preview.torrents.map(torrent => `${torrent.name}: ${seeding(torrent.requiredSeedSeconds)}`)),
                element('p', 'hopparrHelp', texts().seedingNote),
                ...list(texts().otherLinks, preview.otherLinks),
                onlyLibrary.root,
                withTorrents.root,
            ] : [],
        ], [
            harmlessButton(texts().cancel, dialog.close),
            actionButton(texts().delete, async () => {
                if (withTorrents.input.checked) showLosses(preview);
                else await deleteAccepted(preview, []);
            }, 'hp-btn-error', 'delete'),
        ]);
    };

    /** Deleting torrents loses the data, so everything that goes is named once more. */
    const showLosses = (preview: P) => dialog.show(texts().reallyDelete, [
        alert(texts().lossWarning, 'warning', 'warning'),
        ...list(texts().torrentsDeleted, preview.torrents.map(torrent => torrent.name)),
        ...list(texts().libraryDeleted, [...preview.files, ...preview.otherLinks]),
    ], [
        harmlessButton(texts().back, () => showPreview(preview)),
        actionButton(texts().deleteAll, () => deleteAccepted(preview, preview.torrents.map(torrent => torrent.hash)), 'hp-btn-error', 'delete'),
    ]);

    const deleteAccepted = async (accepted: P, torrents: string[]) => {
        try {
            const { deleted, leftBehind } = await remove(accepted, torrents);
            dialog.show(texts().deleted,
                [...list(texts().libraryDeleted, deleted), ...list(texts().leftBehind, leftBehind)],
                [harmlessButton(texts().close, dialog.close)]);
            onDeleted();
        } catch (error) {
            // After a change the old preview is worthless; the admin has to see and accept the new one.
            const current = await errorCode(error) === 'LibraryChanged' ? preview() : accepted;
            await Promise.resolve(current).then(
                async shown => showPreview(shown, await explain(error)),
                async failure => dialog.show(title, [problemAlert(await explain(failure))], [harmlessButton(texts().close, dialog.close)]));
        }
    };

    showPreview(await preview());
    void dialog.open();
}

const list = (title: string, items: string[]) => items.length === 0 ? [] : [
    element('h3', 'hp-label', title),
    element('ul', 'hopparrPath', ...items.map(item => element('li', '', item))),
];

const seeding = (seconds: number) => seconds > 0 ? fill(texts().mustSeed, { time: duration(seconds) }) : texts().seededEnough;
