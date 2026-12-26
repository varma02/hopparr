import { titleOf } from '../titles';
import { get, type MediaPage, type MovieReleaseView, post } from './api';
import { openDeletion } from './deletion';
import { releaseDialog } from './releaseDialog';
import { releaseList } from './releases';
import { size } from './size';
import { texts } from './texts';
import { badge } from './ui';

/** Shows every release of a movie. Answers whether one is being downloaded. */
export function movieReleases({ info, files }: MediaPage) {
    const dialog = releaseDialog();
    const id = info.id!;
    let search = () => {};
    const releases = releaseList<MovieReleaseView>({
        badges: ({ copy }) => copy ? [badge(texts().alreadyInLibrary, 'success')] : [],
        size: ({ release }) => size(release.sizeBytes),
        removal: ({ copy }) => {
            const file = files.find(({ video }) => video && video.versionId === copy?.versionId);
            return file && (async () => {
                if (await openDeletion(titleOf(info), 'movies', { media: { id, itemId: null }, paths: [file.path], hasLinks: true })) search();
            });
        },
        warnings: () => [],
        download: ({ torrentId, name }) => post(`movies/${id}/download`, { torrentId, name }),
        onDownload: dialog.done,
    });
    return dialog.open({
        title: titleOf(info),
        otherWords: texts().otherWords,
        choices: [releases.sort],
        releases: releases.root,
        load: q => {
            search = () => void releases.load(() => get<MovieReleaseView[]>(`movies/${id}/releases`, q ? { q } : {}), q ? texts().noOtherReleases : texts().noReleases);
            search();
        },
    });
}
