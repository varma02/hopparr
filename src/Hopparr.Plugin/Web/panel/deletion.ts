import { element } from '../dom';
import { duration } from '../duration';
import { fill } from '../texts';
import { type DeletionPreview, type DeletionResult, errorCode, explain, get, type LibraryCopy, post } from './api';
import { actionButton, choice } from './forms';
import { texts } from './texts';
import { alert, harmlessButton, modal, problemAlert } from './ui';

export const titleOf = (movie: { title: string; year: number | null }) => movie.year === null ? movie.title : `${movie.title} (${movie.year})`;

/** Shows what deleting this version would do, and deletes only what was shown and accepted. */
export async function openDeletion(title: string, { itemId, versionId }: LibraryCopy, onDeleted: () => void, isLinkBroken = false) {
    const path = `library/movies/${itemId}/versions/${versionId}/deletion`;
    const dialog = modal();

    const showPreview = (preview: DeletionPreview, notice?: string) => {
        const hasTorrents = preview.torrents.length > 0;
        const onlyLibrary = choice('hopparrDeletion', texts().onlyLibrary);
        const withTorrents = choice('hopparrDeletion', texts().withTorrents);
        onlyLibrary.input.checked = true;
        dialog.show(`${texts().delete}: ${title}`, [
            ...notice ? [problemAlert(notice)] : [],
            ...list(texts().filesDeleted, preview.files),
            ...preview.linkTarget === null
                ? [alert(texts().realFileWarning, 'warning', 'warning')]
                : list(isLinkBroken ? texts().targetGone : texts().targetStays, [preview.linkTarget]),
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
    const showLosses = (preview: DeletionPreview) => dialog.show(texts().reallyDelete, [
        alert(texts().lossWarning, 'warning', 'warning'),
        ...list(texts().torrentsDeleted, preview.torrents.map(torrent => torrent.name)),
        ...list(texts().libraryDeleted, [...preview.files, ...preview.otherLinks]),
    ], [
        harmlessButton(texts().back, () => showPreview(preview)),
        actionButton(texts().deleteAll, () => deleteAccepted(preview, preview.torrents.map(torrent => torrent.hash)), 'hp-btn-error', 'delete'),
    ]);

    const deleteAccepted = async (preview: DeletionPreview, torrents: string[]) => {
        try {
            const { linkTarget, otherLinks } = preview;
            const { deleted, leftBehind } = await post<DeletionResult>(path, { linkTarget, torrents, otherLinks });
            dialog.show(texts().deleted,
                [...list(texts().libraryDeleted, deleted), ...list(texts().leftBehind, leftBehind)],
                [harmlessButton(texts().close, dialog.close)]);
            onDeleted();
        } catch (error) {
            // After a change the old preview is worthless; the admin has to see and accept the new one.
            const current = await errorCode(error) === 'LibraryChanged' ? get<DeletionPreview>(path) : preview;
            await Promise.resolve(current).then(
                async shown => showPreview(shown, await explain(error)),
                async failure => dialog.show(title, [problemAlert(await explain(failure))], [harmlessButton(texts().close, dialog.close)]));
        }
    };

    showPreview(await get<DeletionPreview>(path));
    void dialog.open();
}

const list = (title: string, items: string[]) => items.length === 0 ? [] : [
    element('h3', 'hp-label', title),
    element('ul', 'hopparrPath', ...items.map(item => element('li', '', item))),
];

const seeding = (seconds: number) => seconds > 0 ? fill(texts().mustSeed, { time: duration(seconds) }) : texts().seededEnough;
