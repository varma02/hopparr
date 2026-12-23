import { get, post, type ReleaseView } from './api';
import { openDeletion, titleOf } from './deletion';
import { chooseFile } from './importFile';
import type { MovieToFind } from './navigation';
import { type PageContext, releasePage } from './releasePage';
import { releaseList, size } from './releases';
import { texts } from './texts';
import { badge } from './ui';

/** Every release of a movie. */
export function movieReleases(movie: MovieToFind, context: PageContext) {
    const releases = releaseList<ReleaseView>({
        badges: ({ copy }) => copy ? [badge(texts().alreadyInLibrary, 'success')] : [],
        size: ({ sizeBytes }) => size(sizeBytes),
        removal: ({ copy }) => copy ? () => openDeletion(titleOf(movie), copy, search) : undefined,
        warnings: () => [],
        download: ({ torrentId, name }) => post(`movies/${movie.tmdbId}/download`, { torrentId, name }),
        onDownload: context.onDownload,
    });
    const { content, search } = releasePage({
        media: movie,
        icon: 'movie',
        details: [],
        otherWords: texts().otherWords,
        chooseFile: () => chooseFile(movie),
        choices: [releases.sort],
        releases: releases.root,
        load: q => releases.load(
            () => get<ReleaseView[]>(`movies/${movie.tmdbId}/releases`, q ? { q } : {}),
            q ? texts().noOtherReleases : texts().noReleases),
    }, context);
    search();
    return content;
}
