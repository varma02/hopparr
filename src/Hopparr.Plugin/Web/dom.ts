import { text } from './texts';

export function element<K extends keyof HTMLElementTagNameMap>(tag: K, className: string, ...children: (Node | string)[]) {
    const created = document.createElement(tag);
    created.className = className;
    created.append(...children);
    return created;
}

export function button(className: string, label: string, onClick: () => void) {
    const created = element('button', `raised emby-button ${isTv() ? 'show-focus' : ''} ${className}`, label);
    created.type = 'button';
    created.addEventListener('click', onClick);
    return created;
}

/** Jellyfin's layout for remotes: arrow keys move the focus, OK clicks and Back closes. */
export const isTv = () => document.documentElement.classList.contains('layout-tv');

/** The X of a dialog, in a strip of its own at the top, so that nothing that scrolls is ever under it. */
export function closeButton(onClick: () => void) {
    const created = element('button', `paper-icon-button-light hopparrDialogClose ${isTv() ? 'show-focus' : ''}`, element('span', 'material-icons close'));
    created.type = 'button';
    created.setAttribute('is', 'paper-icon-button-light');
    created.title = created.ariaLabel = text('close');
    created.addEventListener('click', onClick);
    return element('div', 'hopparrDialogTop', created);
}

/** Names of Jellyfin's icons for what has no picture. */
export type PosterIcon = 'movie' | 'tv';

/** Old browsers don't know loading="lazy". */
const loader = new IntersectionObserver(entries => {
    for (const { isIntersecting, target } of entries) {
        if (!isIntersecting) continue;
        loader.unobserve(target);
        (target as HTMLImageElement).src = (target as HTMLImageElement).dataset.poster!;
    }
}, { rootMargin: '50%' });

export function poster(url: string | null, icon: PosterIcon = 'movie'): HTMLElement {
    if (!url) return element('span', `cardImageIcon material-icons ${icon}`);
    const image = element('img', 'hopparrPoster');
    image.dataset.poster = url;
    image.alt = '';
    image.addEventListener('error', () => image.replaceWith(poster(null, icon)));
    loader.observe(image);
    return image;
}

export function progressBar(progress: number) {
    const bar = element('div', 'itemProgressBarForeground');
    bar.style.width = `${progress * 100}%`;
    return element('div', 'itemProgressBar hopparrBar', bar);
}
