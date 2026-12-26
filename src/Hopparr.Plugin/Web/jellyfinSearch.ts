/** Of movies, shows, episodes, people and so on. */
const MAX_IN_ROW = 20;

const fullText = Object.getOwnPropertyDescriptor(XMLHttpRequest.prototype, 'responseText')!.get!;

/**
 * After nearly every letter, Jellyfin's own search loads up to 800 results and draws them all at once. That freezes TVs for seconds:
 * https://github.com/jellyfin/jellyfin-web/issues/8309. This leaves the best ones of each row.
 */
export function shortenJellyfinSearch() {
    const { open } = XMLHttpRequest.prototype;
    XMLHttpRequest.prototype.open = function (this: XMLHttpRequest, method: string, url: string | URL, ...others: unknown[]) {
        let address = `${url}`;
        if (location.hash.startsWith('#/search') && /[?&]searchTerm=/i.test(address)) {
            // One request for each of the smaller rows. Movies, shows and episodes share one, and could push each other out of a smaller one.
            address = address.replace(/([?&]limit=)100\b/i, `$1${MAX_IN_ROW}`);
            if (/[?&]limit=800\b/i.test(address)) shortenAnswer(this);
        }
        return Reflect.apply(open, this, [method, address, ...others]);
    };
}

function shortenAnswer(request: XMLHttpRequest) {
    let short: string | undefined;
    Object.defineProperty(request, 'responseText', {
        configurable: true,
        get() {
            const text = fullText.call(request) as string;
            if (request.readyState !== XMLHttpRequest.DONE || request.status !== 200) return text;
            return short ??= firstOfEach(text);
        },
    });
}

function firstOfEach(text: string) {
    const answer = JSON.parse(text) as { Items: { Type: string }[] };
    const counts: Record<string, number> = {};
    const Items = answer.Items.filter(({ Type }) => (counts[Type] = (counts[Type] ?? 0) + 1) <= MAX_IN_ROW);
    return JSON.stringify({ ...answer, Items });
}
