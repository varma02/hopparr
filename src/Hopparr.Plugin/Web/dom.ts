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

export function poster(url: string | null) {
    if (!url) return element('span', 'cardImageIcon material-icons movie');
    const image = element('img', 'hopparrPoster');
    image.src = url;
    image.alt = '';
    return image;
}

export function progressBar(progress: number) {
    const bar = element('div', 'itemProgressBarForeground');
    bar.style.width = `${progress * 100}%`;
    return element('div', 'itemProgressBar', bar);
}
