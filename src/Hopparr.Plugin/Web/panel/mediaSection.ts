import { element } from '../dom';
import type { MediaKind } from './api';
import type { Section } from './forms';
import { mediaGrid } from './mediaGrid';
import { mediaPage } from './mediaPage';
import type { View } from './navigation';

/** The movies or the series: all of them, or the page of one. */
export function mediaSection(kind: MediaKind, go: (view: View) => void): Section {
    const grid = mediaGrid(kind, media => go({ tab: kind, media }));
    let isReturning = false;
    const page = mediaPage(kind, go, removed => {
        grid.hide(removed);
        isReturning = true;
        go({ tab: kind });
    });
    /** Where the grid was left, for the way back to it. */
    let position = 0;
    window.addEventListener('scroll', () => {
        if (grid.root.offsetParent) position = window.scrollY;
    }, { passive: true });
    return {
        root: element('div', 'hopparrStack', grid.root, page.root),
        open: ({ media, search }, isBack) => {
            const isKept = isBack || isReturning;
            isReturning = false;
            grid.root.classList.toggle('hide', media !== undefined);
            page.root.classList.toggle('hide', media === undefined);
            if (media) page.open(media, isBack, search);
            else {
                if (!grid.open(isKept) || !isKept) position = 0;
                window.scrollTo(0, position);
            }
        },
    };
}
