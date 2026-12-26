import { element } from '../dom';
import { searchForm } from './forms';
import { texts } from './texts';
import { harmlessButton, modal } from './ui';

interface Content {
    /** Of the movie or series. */
    title: string;
    /** What to call the search for something else than the title. */
    otherWords: string;
    /** What is listed, and in which order. */
    choices: Node[];
    releases: Node;
    /** @param otherWords To search for instead of the title, if any. */
    load(otherWords: string): void;
}

/** The manual search: the releases of a movie or series, and nothing else. Opening it answers whether one is being downloaded. */
export function releaseDialog() {
    const dialog = modal('hopparrWide');
    let isDownloading = false;
    return {
        /** When a release was chosen. */
        done: () => {
            isDownloading = true;
            dialog.close();
        },
        open: async ({ title, otherWords, choices, releases, load }: Content) => {
            const words = searchForm(otherWords, typed => load(typed.trim()));
            words.input.placeholder = title;
            dialog.show(`${texts().manualSearch}: ${title}`, [words.root, element('div', 'hopparrChoices', ...choices), releases], [harmlessButton(texts().close, dialog.close)]);
            load('');
            await dialog.open();
            return isDownloading;
        },
    };
}
