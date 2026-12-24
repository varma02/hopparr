import { titleOf } from '../titles';
import { get, type MovieReleaseView, post } from './api';
import { openDeletion } from './deletion';
import { chooseFile } from './importFile';
import type { MovieToFind } from './navigation';
import { type PageContext, releasePage } from './releasePage';
import { releaseList } from './releases';
import { size } from './size';
import { texts } from './texts';
import { badge } from './ui';

/** Every release of a movie. */
export function movieReleases(movie: MovieToFind, context: PageContext) {
    const releases = releaseList<MovieReleaseView>({
        badges: ({ copy }) => copy ? [badge(texts().alreadyInLibrary, 'success')] : [],
        size: ({ release }) => size(release.sizeBytes),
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
            () => get<MovieReleaseView[]>(`movies/${movie.tmdbId}/releases`, q ? { q } : {}),
            q ? texts().noOtherReleases : texts().noReleases),
    }, context);
    search();
    return content;
}
