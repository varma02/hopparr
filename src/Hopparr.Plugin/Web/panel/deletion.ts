import { element } from '../dom';
import { duration } from '../duration';
import { fill } from '../texts';
import { ask, type DeletionResult, errorCode, explain, type MediaDeletionPreview, type MediaKey, type MediaKind, post } from './api';
import { actionButton, choice } from './forms';
import { texts } from './texts';
import { alert, harmlessButton, modal, problemAlert } from './ui';

/** What to delete of a movie or series. */
interface Deletion {
    media: MediaKey;
    /** Null for all of it, with its folder. */
    paths: string[] | null;
    /** Whether a video among them is a link to a download. */
    hasLinks: boolean;
}

/**
 * Shows what the deletion would do, and deletes only what was shown and accepted. Answers once the dialog is closed; null when
 * nothing was tried. One that failed may have deleted a part.
 */
export async function openDeletion(title: string, kind: MediaKind, { media, paths, hasLinks }: Deletion) {
    const dialog = modal();
    let result: 'Deleted' | 'Failed' | null = null;
    const preview = () => ask<MediaDeletionPreview>(`media/${kind}/deletion-preview`, { media, paths });

    const showPreview = (preview: MediaDeletionPreview, notice?: string) => {
        const hasTorrents = preview.torrents.length > 0;
        const onlyLibrary = choice('hopparrDeletion', texts().onlyLibrary);
        const withTorrents = choice('hopparrDeletion', texts().withTorrents);
        onlyLibrary.input.checked = true;
        dialog.show(`${texts().delete}: ${title}`, [
            ...notice ? [problemAlert(notice)] : [],
            ...list(texts().filesDeleted, preview.files),
            ...preview.realVideos.length > 0 ? [alert(texts().realFilesWarning, 'warning', 'warning'), ...list('', preview.realVideos)] : [],
            ...hasLinks ? [element('p', '', texts().targetsStay)] : [],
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
    const showLosses = (preview: MediaDeletionPreview) => dialog.show(texts().reallyDelete, [
        alert(texts().lossWarning, 'warning', 'warning'),
        ...list(texts().torrentsDeleted, preview.torrents.map(torrent => torrent.name)),
        ...list(texts().libraryDeleted, [...preview.files, ...preview.otherLinks]),
    ], [
        harmlessButton(texts().back, () => showPreview(preview)),
        actionButton(texts().deleteAll, () => deleteAccepted(preview, preview.torrents.map(torrent => torrent.hash)), 'hp-btn-error', 'delete'),
    ]);

    const deleteAccepted = async (accepted: MediaDeletionPreview, torrents: string[]) => {
        try {
            const { deleted, leftBehind } = await post<DeletionResult>(`media/${kind}/deletion`,
                { media, paths, files: accepted.files, realVideos: accepted.realVideos, torrents, otherLinks: accepted.otherLinks });
            dialog.show(texts().deleted,
                [...list(texts().libraryDeleted, deleted), ...list(texts().leftBehind, leftBehind)],
                [harmlessButton(texts().close, dialog.close)]);
            result = 'Deleted';
        } catch (error) {
            result = 'Failed';
            // After a change the old preview is worthless; the admin has to see and accept the new one.
            const current = await errorCode(error) === 'LibraryChanged' ? preview() : accepted;
            await Promise.resolve(current).then(
                async shown => showPreview(shown, await explain(error)),
                async failure => dialog.show(title, [problemAlert(await explain(failure))], [harmlessButton(texts().close, dialog.close)]));
        }
    };

    showPreview(await preview());
    await dialog.open();
    return result as 'Deleted' | 'Failed' | null;
}

const list = (title: string, items: string[]) => items.length === 0 ? [] : [
    ...title ? [element('h3', 'hp-label', title)] : [],
    element('ul', 'hopparrPath', ...items.map(item => element('li', '', item))),
];

const seeding = (seconds: number) => seconds > 0 ? fill(texts().mustSeed, { time: duration(seconds) }) : texts().seededEnough;
