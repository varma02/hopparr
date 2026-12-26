import { element, type PosterIcon } from '../dom';
import { texts } from './texts';

/* The panel's own components, instead of Jellyfin's. They look like daisyUI's and have its class names, with "hp-" in front;
   see panel.css. The dialog helper is Jellyfin's, because it lets a phone's "back" close a dialog. */

export type Color = 'primary' | 'info' | 'success' | 'warning' | 'error' | 'neutral';

/** An icon of the Material font, which Jellyfin has already loaded. */
export function icon(name: string) {
    const created = element('span', `material-icons hp-icon ${name}`);
    created.ariaHidden = 'true';
    return created;
}

export function button(label: string, onClick: () => void, className = '', iconName?: string) {
    const created = element('button', `hp-btn ${className}`, ...iconName ? [icon(iconName)] : [], label);
    created.type = 'button';
    created.addEventListener('click', onClick);
    return created;
}

export function iconButton(iconName: string, label: string, onClick: () => void) {
    const created = element('button', 'hp-btn hp-btn-ghost hp-btn-square', icon(iconName));
    created.type = 'button';
    created.title = label;
    created.ariaLabel = label;
    created.addEventListener('click', onClick);
    return created;
}

export const badge = (label: string, color: Color = 'neutral') => element('span', `hp-badge hp-${color}`, label);

export const alert = (message: string, color: Color, iconName: string) =>
    element('div', `hp-alert hp-${color}`, icon(iconName), element('p', '', message));

export const problemAlert = (message: string) => alert(message, 'error', 'error_outline');

/** What stands in the place of a list that has nothing in it. */
export const emptyState = (message: string, iconName: string) =>
    element('div', 'hp-card hopparrEmpty', icon(iconName), element('p', '', message));

/** One line about a movie or a file, with its icon in front. */
export const fact = (iconName: string, text: string, className = '') => element('div', `hopparrFact ${className}`, icon(iconName), element('span', '', text));

export const waiting = (message = '') => element('p', 'hopparrWaiting', element('span', 'hp-loading'), message);

export const cardTitle = (iconName: string, title: string) => element('h2', 'hp-card-title', icon(iconName), title);

export const card = (iconName: string, title: string, ...content: Node[]) =>
    element('section', 'hp-card', cardTitle(iconName, title), ...content);

export const list = (...rows: Node[]) => element('div', 'hp-card hp-list', ...rows);

export function poster(url: string | null, kind: PosterIcon = 'movie') {
    const root = element('div', 'hopparrThumb', icon(kind));
    if (url) {
        const image = element('img', '');
        image.src = url;
        image.alt = '';
        image.loading = 'lazy';
        image.addEventListener('error', () => image.remove());
        root.append(image);
    }
    return root;
}

export function progressBar(progress: number, label: string) {
    const bar = element('div', '');
    bar.style.width = `${progress * 100}%`;
    const root = element('div', 'hp-progress', bar);
    root.role = 'progressbar';
    root.ariaLabel = label;
    root.ariaValueNow = `${Math.round(progress * 100)}`;
    return root;
}

/** Part of the panel's page, which is where the styles are. */
export const toasts = element('div', 'hp-toast');
toasts.role = 'status';

export function toast(message: string, color: 'success' | 'error' = 'success') {
    const shown = alert(message, color, color === 'success' ? 'check_circle' : 'error_outline');
    toasts.append(shown);
    setTimeout(() => shown.remove(), 6000);
}

/** A dialog whose content can change while it is open. The element with autofocus gets the focus each time. */
export function modal(className = '') {
    const { createDialog, open, close } = Dashboard.dialogHelper;
    const [opener, view] = [document.activeElement, JSON.stringify(history.state)];
    const dialog = createDialog({ removeOnClose: true, scrollY: true });
    dialog.classList.add('hopparrUi', 'hp-modal', ...className ? [className] : []);
    // On the document, because the dialog doesn't have the focus from the start.
    const closeOnEscape = (event: KeyboardEvent) => {
        // Only the topmost one.
        if (event.key === 'Escape' && [...document.querySelectorAll('.hp-modal')].at(-1) === dialog) close(dialog);
    };
    return {
        /** Settles when the dialog is closed. It does not open when the admin has gone on or opened another one since it was created. */
        open: async () => {
            if (JSON.stringify(history.state) !== view) return;
            document.addEventListener('keydown', closeOnEscape);
            await open(dialog);
            document.removeEventListener('keydown', closeOnEscape);
            // The button that opened it is disabled until then.
            setTimeout(() => {
                if (document.activeElement === document.body && opener instanceof HTMLElement) opener.focus({ preventScroll: true });
            });
        },
        close: () => close(dialog),
        show: (title: string, content: Node[], actions: Node[]) => {
            dialog.replaceChildren(element('div', 'hopparrModalContent',
                element('h2', 'hp-card-title', title), ...content, element('div', 'hp-modal-action', ...actions)));
            dialog.scrollTop = 0;
            dialog.querySelector<HTMLElement>('[autofocus]')?.focus({ preventScroll: true });
        },
    };
}

/** The button that Enter presses when a dialog opens: the one that changes nothing. */
export function harmlessButton(label: string, onClick: () => void) {
    const created = button(label, onClick);
    created.autofocus = true;
    return created;
}

export async function confirmed(title: string, content: Node[], action: string, color: 'primary' | 'error') {
    const dialog = modal();
    let isConfirmed = false;
    dialog.show(title, content, [
        harmlessButton(texts().cancel, dialog.close),
        button(action, () => {
            isConfirmed = true;
            dialog.close();
        }, `hp-btn-${color}`),
    ]);
    await dialog.open();
    return isConfirmed;
}
