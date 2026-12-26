import { text } from './texts';

export function element<K extends keyof HTMLElementTagNameMap>(tag: K, className: string, ...children: (Node | string)[]) {
    const created = document.createElement(tag);
    created.className = className;
    created.append(...children);
    return created;
}

export function button(className: string, label: string, onClick: () => void) {
    const created = element('button', `raised emby-button ${className}`, label);
    created.type = 'button';
    created.addEventListener('click', onClick);
    return created;
}

/** The X of a dialog, in a strip of its own at the top, so that nothing that scrolls is ever under it. */
export function closeButton(onClick: () => void) {
    const created = element('button', 'hopparrDialogClose', element('span', 'material-icons close'));
    created.type = 'button';
    created.setAttribute('is', 'paper-icon-button-light');
    created.title = created.ariaLabel = text('close');
    created.addEventListener('click', onClick);
    return element('div', 'hopparrDialogTop', created);
}

/** Names of Jellyfin's icons for what has no picture. */
export type PosterIcon = 'movie' | 'tv';

export function poster(url: string | null, icon: PosterIcon = 'movie'): HTMLElement {
    if (!url) return element('span', `cardImageIcon material-icons ${icon}`);
    const image = element('img', 'hopparrPoster');
    image.loading = 'lazy';
    image.src = url;
    image.alt = '';
    image.addEventListener('error', () => image.replaceWith(poster(null, icon)));
    return image;
}

export function progressBar(progress: number) {
    const bar = element('div', 'itemProgressBarForeground');
    bar.style.width = `${progress * 100}%`;
    return element('div', 'itemProgressBar', bar);
}
