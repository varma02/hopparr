/* What Hopparr uses and Chrome 53 lacks, the browser of LG's TVs from 2018. The build converts the syntax, and Jellyfin's web client adds the rest. */

const toNode = (part: Node | string) => typeof part === 'string' ? document.createTextNode(part) : part;

function add<T extends object>(prototype: T, functions: Partial<T> & ThisType<T>) {
    for (const [name, value] of Object.entries(functions)) {
        if (!(name in prototype)) Object.defineProperty(prototype, name, { value, configurable: true, writable: true });
    }
}

add(Element.prototype, {
    replaceChildren(...children) {
        while (this.firstChild) this.firstChild.remove();
        this.append(...children);
    },
    before(...added) {
        for (const part of added) this.parentNode!.insertBefore(toNode(part), this);
    },
    after(...added) {
        const next = this.nextSibling;
        for (const part of added) this.parentNode!.insertBefore(toNode(part), next);
    },
    replaceWith(...added) {
        this.before(...added);
        this.remove();
    },
});
add(CharacterData.prototype, {
    replaceWith(...added) {
        for (const part of added) this.parentNode!.insertBefore(toNode(part), this);
        this.remove();
    },
});
if (!('ariaLabel' in Element.prototype)) {
    Object.defineProperty(Element.prototype, 'ariaLabel', {
        configurable: true,
        get(this: Element) { return this.getAttribute('aria-label'); },
        set(this: Element, label: string) { this.setAttribute('aria-label', label); },
    });
}
