import { element, type PosterIcon } from '../dom';
import { titleOf } from './deletion';
import { actionButton, searchForm } from './forms';
import { texts } from './texts';
import { poster } from './ui';

/** What the manual search does for the page it shows. */
export interface PageContext {
    /** The way back to what was found. */
    back: Node;
    onDownload(): void;
    /** Loading answers whether it worked. After a failure, opening the page again loads it again. */
    track(loading: Promise<boolean>): void;
}

interface Content {
    media: { title: string; year: number | null; posterUrl: string | null };
    icon: PosterIcon;
    /** Below the title. */
    details: Node[];
    /** What to call the search for something else than the title. */
    otherWords: string;
    /** Tells whether something of a torrent in qBittorrent was chosen. */
    chooseFile(): Promise<boolean>;
    /** What is listed, and in which order. */
    choices: Node[];
    releases: Node;
    /** @param otherWords To search for instead of the title, if any. */
    load(otherWords: string): Promise<boolean>;
}

/** The releases of a movie or of a series, and above them what is the same for both. */
export function releasePage({ media, icon, details, otherWords, chooseFile, choices, releases, load }: Content, { back, onDownload, track }: PageContext) {
    const search = () => track(load(words.input.value.trim()));
    const words = searchForm(otherWords, search);
    words.input.placeholder = media.title;
    const header = element('div', 'hopparrMovieHeader',
        poster(media.posterUrl, icon),
        element('div', 'hopparrMovieName', back, element('h2', 'hopparrHeading', titleOf(media)), ...details),
        words.root,
        actionButton(texts().fileFromQBittorrent, async () => {
            if (await chooseFile()) onDownload();
        }, '', 'drive_file_move'),
        element('div', 'hopparrChoices', ...choices));
    return { content: [header, releases], words: words.input, search };
}
