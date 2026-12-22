import { button, element } from '../dom';
import { explain } from './api';
import { texts } from './texts';

/** One tab of the panel. */
export interface Section {
    root: HTMLElement;
    /** Called each time the admin opens the tab. */
    open(): void;
}

/** A section that is loaded once and then kept, with whatever was typed into it. If loading fails, opening it tries again. */
export function loadedSection(load: () => Promise<Node[]>): Section {
    const root = element('div', '');
    let isLoaded = false;
    return {
        root,
        open: async () => {
            if (isLoaded) return;
            try {
                root.replaceChildren(...await load());
                isLoaded = true;
            } catch (error) {
                root.replaceChildren(element('p', '', await explain(error)));
            }
        },
    };
}

/** Content that is loaded again and again. Only the latest answer is shown: an earlier one may arrive after it. */
export function latestContent() {
    const root = element('div', '');
    let latest = 0;
    const show = async (waitingFor: string, load: () => Promise<Node[]>) => {
        const mine = ++latest;
        root.replaceChildren(element('p', 'hopparrWaiting', element('span', 'hopparrSpinner'), waitingFor));
        const content = await load().catch(async error => [element('p', '', await explain(error))]);
        if (mine === latest) root.replaceChildren(...content);
    };
    return { root, show };
}

/** The button is disabled while it works. An error becomes a toast. */
export async function run(pressed: HTMLButtonElement, work: () => Promise<void>) {
    pressed.disabled = true;
    try {
        await work();
    } catch (error) {
        Dashboard.alert(await explain(error));
    }
    pressed.disabled = false;
}

export function actionButton(label: string, work: () => Promise<void>, className = '') {
    const created: HTMLButtonElement = button(className, label, () => void run(created, work));
    return created;
}

/** A part of a section with its own submit button. */
export function form(title: string, submitLabel: string, submit: () => Promise<void>, ...content: Node[]) {
    const submitButton = element('button', 'raised button-submit block emby-button', submitLabel);
    submitButton.type = 'submit';
    const created = element('form', 'hopparrForm', element('h2', 'sectionTitle', title), ...content, submitButton);
    created.addEventListener('submit', event => {
        event.preventDefault();
        void run(submitButton, submit);
    });
    return created;
}

export function searchForm(label: string, search: (typed: string) => void) {
    const typed = input('search', label);
    const submit = element('button', 'raised button-submit emby-button', texts().find);
    submit.type = 'submit';
    const root = element('form', 'hopparrSearchForm', field(typed), submit);
    root.addEventListener('submit', event => {
        event.preventDefault();
        search(typed.value);
    });
    return { root, input: typed };
}

/** Jellyfin turns an element with one of its names in "is" into its own control when it enters the page, and adds the label. */
function control<K extends 'input' | 'select'>(tag: K, label: string) {
    const created = element(tag, '');
    created.setAttribute('is', `emby-${tag}`);
    created.setAttribute('label', label);
    return created;
}

export function input(type: string, label: string, value = '') {
    const created = control('input', label);
    created.type = type;
    created.value = value;
    return created;
}

/** An empty field is NaN in valueAsNumber. */
export function numberInput(label: string, value: number | null, min: number, step: 1 | 'any' = 1) {
    const created = input('number', label, value?.toString());
    created.min = `${min}`;
    created.step = `${step}`;
    return created;
}

/** Jellyfin loads its own text area only on pages that use it, so this one borrows the look of the input. */
export function textareaField(label: string, value: string, help: string) {
    const area = element('textarea', 'emby-input');
    area.rows = 4;
    area.value = value;
    const root = element('label', 'inputContainer hopparrTextarea',
        element('span', 'inputLabel', label), area, element('div', 'fieldDescription', help));
    return { root, area };
}

export function select(label: string, options: [value: string, label: string][], value?: string) {
    const created = control('select', label);
    created.append(...options.map(([value, label]) => new Option(label, value)));
    if (value !== undefined) created.value = value;
    return created;
}

export function field(input: HTMLElement, help?: string) {
    const isSelect = input instanceof HTMLSelectElement;
    return element('div', isSelect ? 'selectContainer' : 'inputContainer', input,
        ...help ? [element('div', 'fieldDescription', help)] : []);
}

export function iconButton(icon: string, label: string, onClick: () => void) {
    const created = element('button', 'autoSize', element('span', `material-icons ${icon}`));
    created.setAttribute('is', 'paper-icon-button-light');
    created.type = 'button';
    created.title = label;
    created.setAttribute('aria-label', label);
    created.addEventListener('click', onClick);
    return created;
}
