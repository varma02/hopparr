import { element, poster, type PosterIcon } from './dom';

interface CardContent {
    title: string;
    subtitle: string;
    posterUrl: string | null;
    icon: PosterIcon;
    onOpen: () => void;
    /** Over the poster while the mouse is on the card. Without a mouse it is left out, and the poster has to lead to the same. */
    overlay: HTMLElement;
    /** Below the title. */
    status: HTMLElement;
}

/** A poster card like Jellyfin's own. */
export function card({ title, subtitle, posterUrl, icon, onOpen, overlay, status }: CardContent) {
    const image = element('button', 'cardImageContainer coveredImage cardContent hopparrCardPoster', poster(posterUrl, icon));
    image.type = 'button';
    image.ariaLabel = title;
    image.addEventListener('click', onOpen);
    const scalable = element('div', 'cardScalable', element('div', 'cardPadder cardPadder-portrait'), image);
    const hasMouse = matchMedia('(hover: hover)').matches;
    if (hasMouse) scalable.append(element('div', 'cardOverlayContainer hopparrOverlay', overlay));
    return element('div', `card portraitCard hopparrCard ${hasMouse ? 'card-hoverable' : ''}`,
        element('div', 'cardBox cardBox-bottompadded',
            scalable,
            element('div', 'cardText cardTextCentered cardText-first', title),
            element('div', 'cardText cardTextCentered cardText-secondary', subtitle),
            status));
}
