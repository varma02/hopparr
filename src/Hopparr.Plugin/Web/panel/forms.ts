import { element } from '../dom';
import { explain } from './api';
import { texts } from './texts';
import type { View } from './navigation';
import { button, cardTitle, icon, problemAlert, toast, waiting } from './ui';

/** One tab of the panel. */
export interface Section {
    root: HTMLElement;
    /** Called each time the admin opens the tab, or another view in it. */
    open(view: View, isBack: boolean): void;
}

const POLL = 5_000;

/** @returns What opens the section: it refreshes now, and again and again for as long as the section is on screen. */
export function whileShown(root: HTMLElement, refresh: () => Promise<void>) {
    let timer: number | undefined;
    return () => {
        void refresh();
        clearInterval(timer);
        timer = window.setInterval(() => {
            if (!root.isConnected) clearInterval(timer);
            // Without a layout box, another tab or page is shown.
            else if (!document.hidden && root.offsetParent) void refresh();
        }, POLL);
    };
}

/** A section that is loaded once and then kept, with whatever was typed into it. If loading fails, opening it tries again. */
export function loadedSection(load: () => Promise<Node[]>) {
    const root = element('div', 'hopparrStack');
    let isLoaded = false;
    return {
        root,
        open: async () => {
            if (isLoaded) return;
            root.replaceChildren(waiting());
            try {
                root.replaceChildren(...await load());
                isLoaded = true;
            } catch (error) {
                root.replaceChildren(problemAlert(await explain(error)));
            }
        },
    };
}

/** Whether what was loaded then needs no reload yet. Some things change without the panel, for example when a download ends. */
export const isFresh = (loadedAt: number) => Date.now() - loadedAt < 30_000;

/** Content that is loaded again and again. Only the latest answer is shown: an earlier one may arrive after it. */
export function latestContent() {
    const root = element('div', 'hopparrStack');
    let latest = new AbortController();
    /** The signal tells the loading that something newer is shown. Answers whether it could be loaded. */
    const show = async (waitingFor: string, load: (signal: AbortSignal) => Promise<Node[]>) => {
        latest.abort();
        latest = new AbortController();
        const { signal } = latest;
        root.replaceChildren(waiting(waitingFor));
        let isLoaded = true;
        const content = await load(signal).catch(async error => {
            isLoaded = false;
            return [problemAlert(await explain(error))];
        });
        if (!signal.aborted) root.replaceChildren(...content);
        return isLoaded;
    };
    return { root, show };
}

/** The button is disabled while it works. An error becomes a toast. */
async function run(pressed: HTMLButtonElement, work: () => Promise<void>) {
    pressed.disabled = true;
    try {
        await work();
    } catch (error) {
        toast(await explain(error), 'error');
    }
    pressed.disabled = false;
}

export function actionButton(label: string, work: () => Promise<void>, className = '', iconName?: string) {
    const created: HTMLButtonElement = button(label, () => void run(created, work), className, iconName);
    return created;
}

function submitButton(label: string, iconName?: string) {
    const created = element('button', 'hp-btn hp-btn-primary', ...iconName ? [icon(iconName)] : [], label);
    created.type = 'submit';
    return created;
}

function onSubmit(form: HTMLFormElement, pressed: HTMLButtonElement, submit: () => Promise<void>) {
    form.addEventListener('submit', event => {
        event.preventDefault();
        void run(pressed, submit);
    });
    return form;
}

/** A card with its own submit button. */
export function form(iconName: string, title: string, submitLabel: string, submit: () => Promise<void>, content: Node[], otherActions: Node[] = []) {
    const pressed = submitButton(submitLabel);
    return onSubmit(element('form', 'hp-card hopparrForm', cardTitle(iconName, title), ...content,
        element('div', 'hp-card-actions', pressed, ...otherActions)), pressed, submit);
}

/** Several cards that are saved together. The button stays in view, however long the form is. */
export function longForm(submit: () => Promise<void>, ...cards: Node[]) {
    const pressed = submitButton(texts().save, 'save');
    return onSubmit(element('form', 'hopparrForm hopparrStack', ...cards, element('div', 'hopparrSaveBar', pressed)), pressed, submit);
}

/** @param options Fields beside the search field. */
export function searchForm(label: string, search: (typed: string) => void, ...options: Node[]) {
    const typed = input('search');
    const root = element('form', 'hopparrSearchForm',
        field(label, typed), ...options, submitButton(texts().find, 'search'));
    root.addEventListener('submit', event => {
        event.preventDefault();
        search(typed.value);
    });
    return { root, input: typed };
}

export function input(type: string, value = '') {
    const created = element('input', 'hp-input');
    created.type = type;
    created.value = value;
    return created;
}

/** An empty field is NaN in valueAsNumber. */
export function numberInput(value: number | null, min: number, step: 1 | 'any' = 1) {
    const created = input('number', value?.toString());
    created.min = `${min}`;
    created.step = `${step}`;
    return created;
}

export function textarea(value: string) {
    const created = element('textarea', 'hp-input');
    created.rows = 4;
    created.value = value;
    return created;
}

export function select(options: [value: string, label: string][], value?: string) {
    const created = element('select', 'hp-input hp-select', ...options.map(([value, label]) => new Option(label, value)));
    if (value !== undefined) created.value = value;
    return created;
}

/** A choice of how a list is sorted. */
export function sortSelect<S extends string>(names: Record<S, string>) {
    const created = select(Object.entries(names) as [S, string][]);
    return { root: field(texts().sortBy, created), select: created, value: () => created.value as S };
}

/** One of several with the same name, of which only one can be chosen. */
export function choice(name: string, label: string, ...details: Node[]) {
    const created = option('radio', label, details);
    created.input.name = name;
    return created;
}

export const checkbox = (label: string, help?: string) => option('checkbox', label, help ? [element('span', 'hopparrHelp', help)] : []);

function option(type: 'radio' | 'checkbox', label: string, details: Node[]) {
    const created = element('input', `hp-${type}`);
    created.type = type;
    return { input: created, root: element('label', 'hopparrChoice', created, element('span', 'hopparrRowBody', label, ...details)) };
}

let fields = 0;

/** A control with its label and, below it, what the admin should know about it. */
export function field(label: string, control: HTMLElement, help?: string) {
    control.id = `hopparrField${++fields}`;
    const name = element('label', 'hp-label', label);
    name.htmlFor = control.id;
    const root = element('div', 'hp-fieldset', name, control);
    if (help) {
        const description = element('p', 'hopparrHelp', help);
        description.id = `${control.id}Help`;
        control.setAttribute('aria-describedby', description.id);
        root.append(description);
    }
    return root;
}
