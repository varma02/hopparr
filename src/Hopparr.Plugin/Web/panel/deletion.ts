import { button, element } from '../dom';
import { duration } from '../duration';
import { type DeletionPreview, type DeletionResult, errorCode, explain, get, type LibraryMovieView, type LibraryVersion, post } from './api';
import { actionButton } from './forms';
import { texts } from './texts';

export const titleOf = (movie: LibraryMovieView) => movie.year === null ? movie.title : `${movie.title} (${movie.year})`;

/** Shows what deleting this version would do, and deletes only what was shown and accepted. */
export async function openDeletion(movie: LibraryMovieView, version: LibraryVersion, onDeleted: () => void) {
    const path = `library/movies/${movie.itemId}/versions/${version.versionId}/deletion`;
    const { createDialog, open, close } = Dashboard.dialogHelper;
    const content = element('div', 'hopparrDeletion');
    const show = (title: string, ...nodes: Node[]) => {
        content.replaceChildren(element('h2', '', title), ...nodes);
        content.scrollIntoView();
    };
    // Jellyfin focuses this one when the dialog opens, so that Enter doesn't delete anything.
    const closeButton = (label: string) => {
        const created = button('button-cancel', label, () => close(dialog));
        created.autofocus = true;
        return created;
    };

    const showPreview = (preview: DeletionPreview, notice?: string) => {
        const hasTorrents = preview.torrents.length > 0;
        const onlyLibrary = choice(texts().onlyLibrary);
        const withTorrents = choice(texts().withTorrents);
        onlyLibrary.input.checked = true;
        show(`${texts().delete}: ${titleOf(movie)}`,
            ...problem(notice),
            ...list(texts().filesDeleted, preview.files),
            ...preview.linkTarget === null
                ? problem(texts().realFileWarning)
                : list(version.kind === 'BrokenLink' ? texts().targetGone : texts().targetStays, [preview.linkTarget]),
            ...hasTorrents ? [
                ...list(texts().torrentsWithFile, preview.torrents.map(torrent => `${torrent.name}: ${seeding(torrent.requiredSeedSeconds)}`)),
                element('p', 'fieldDescription', texts().seedingNote),
                ...list(texts().otherLinks, preview.otherLinks),
                onlyLibrary.root,
                withTorrents.root,
            ] : [],
            element('div', 'hopparrButtons',
                actionButton(texts().delete, async () => {
                    if (withTorrents.input.checked) showLosses(preview);
                    else await deleteAccepted(preview, []);
                }, 'button-delete'),
                closeButton(texts().cancel)));
    };

    /** Deleting torrents loses the data, so everything that goes is named once more. */
    const showLosses = (preview: DeletionPreview) => show(texts().reallyDelete,
        element('p', 'hopparrProblem', texts().lossWarning),
        ...list(texts().torrentsDeleted, preview.torrents.map(torrent => torrent.name)),
        ...list(texts().libraryDeleted, [...preview.files, ...preview.otherLinks]),
        element('div', 'hopparrButtons',
            actionButton(texts().deleteAll, () => deleteAccepted(preview, preview.torrents.map(torrent => torrent.hash)), 'button-delete'),
            button('', texts().back, () => showPreview(preview))));

    const deleteAccepted = async (preview: DeletionPreview, torrents: string[]) => {
        try {
            const { linkTarget, otherLinks } = preview;
            const { deleted, leftBehind } = await post<DeletionResult>(path, { linkTarget, torrents, otherLinks });
            show(texts().deleted,
                ...list(texts().libraryDeleted, deleted),
                ...list(texts().leftBehind, leftBehind),
                element('div', 'hopparrButtons', closeButton(texts().close)));
            onDeleted();
        } catch (error) {
            // After a change the old preview is worthless; the admin has to see and accept the new one.
            const current = await errorCode(error) === 'LibraryChanged' ? get<DeletionPreview>(path) : preview;
            await Promise.resolve(current).then(
                async shown => showPreview(shown, await explain(error)),
                async failure => show(titleOf(movie), ...problem(await explain(failure)), closeButton(texts().close)));
        }
    };

    showPreview(await get<DeletionPreview>(path));
    const dialog = createDialog({ removeOnClose: true, scrollY: true });
    dialog.classList.add('hopparrDialog');
    dialog.append(content);
    void open(dialog);
}

const problem = (message?: string) => message ? [element('p', 'hopparrProblem', message)] : [];

const list = (title: string, items: string[]) => items.length === 0 ? [] : [
    element('div', '', title),
    element('ul', '', ...items.map(item => element('li', '', item))),
];

const seeding = (seconds: number) => seconds > 0 ? `${texts().mustSeed} ${duration(seconds)}` : texts().seededEnough;

function choice(label: string) {
    const input = element('input', '');
    input.type = 'radio';
    input.name = 'hopparrDeletion';
    return { input, root: element('label', 'hopparrChoice', input, label) };
}
