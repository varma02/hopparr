// What the scenarios of panel-check.mjs and panel-series.mjs share.
import { BASE, check } from './browser.mjs';

export const STUB = 'http://127.0.0.1:8080/stub';
export const ID = '00000000-0000-0000-0000-000000000001';
export const PASSWORD = 'n0t-a-real-password';
export const visible = (page, selector) => page.locator(`#hopparrPanel:not(.hide) ${selector}:visible`);
export const row = (page, title) => visible(page, '.hopparrRequest').filter({ hasText: title });
export const found = (page, title) => visible(page, '.hopparrMovie').filter({ hasText: title });
export const release = (page, name) => visible(page, '.hopparrRelease').filter({ hasText: name }).first();
export const button = (scope, name) => scope.getByRole('button', { name, exact: true }).and(scope.locator(':visible'));
export const field = (page, label) => page.locator('#hopparrPanel').getByLabel(label, { exact: true }).and(page.locator(':visible'));
export const formOf = (page, heading) => page.locator('#hopparrPanel .hopparrForm').filter({ has: page.getByRole('heading', { name: heading, exact: true }) });
export const banner = (page, text) => page.locator('#hopparrPanel .hopparrAttention').filter({ hasText: text });
export const modal = page => page.locator('.hp-modal.opened');
export const openTab = (page, name) => page.locator('.hopparrTabs').getByRole('button', { name, exact: true }).click();

/** From a movie in the manual search. */
export const toMovieSearch = (page, label = 'Back to the search') => button(visible(page, '.hopparrMovieHeader'), label).click();

export async function find(page, title, label = 'Title or IMDb ID', submit = 'Search') {
    await field(page, label).fill(title);
    await button(visible(page, '.hopparrSearchForm'), submit).click();
}

/** As the stand-in makes the library's IDs of those of TVDB. */
export const itemIdOf = tvdbId => `${Number(tvdbId).toString(16).padStart(8, '0')}-0000-0000-0000-000000000000`;

export async function openPanel(page) {
    // The stand-in's series are not in the test server's Jellyfin.
    await page.route(/Hopparr\/Library\/Series\/\d+/, route => route.fulfill({ json: [itemIdOf(route.request().url().match(/Series\/(\d+)/)[1])] }));
    await page.goto(`${BASE}/web/#/configurationpage?name=Hopparr`);
    await visible(page, '.hopparrTabs').waitFor();
}

export async function toast(page, name, text) {
    await page.waitForFunction(text => window.toasts.some(toast => toast.includes(text)), text, { timeout: 12000 })
        .then(() => check(name, true), async () => check(name, false, await page.evaluate(() => window.toasts.join(' | '))));
    await page.evaluate(() => { window.toasts.length = 0; });
}

export const movie = (page, title) => visible(page, '.hopparrLibraryMovie').filter({ hasText: title });

/** How far the first row that is on the screen is from its top, and which one it is. */
export const place = (page, selector) => visible(page, selector).evaluateAll(rows => {
    const row = rows.find(row => row.getBoundingClientRect().top > 60);
    return `${row.querySelector('.hopparrRowTitle').innerText} ${Math.round(row.getBoundingClientRect().top)}`;
});
export const scrollToEnd = page => page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
export const spinner = page => visible(page, '.hopparrListEnd .hp-loading');

/** The texts on the screen that can't be read well: their contrast, as WCAG computes it, is below 4.5. */
export const faintTexts = (page, scope) => page.evaluate(scope => {
    const context = Object.assign(document.createElement('canvas'), { width: 1, height: 1 }).getContext('2d', { willReadFrequently: true });
    const paint = color => {
        context.fillStyle = color;
        context.fillRect(0, 0, 1, 1);
    };
    const luminance = () => {
        const [r, g, b] = [...context.getImageData(0, 0, 1, 1).data].map(value => value / 255).map(value => value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    };
    const contrast = element => {
        const layers = [];
        for (let node = element; node; node = node.parentElement) layers.unshift(getComputedStyle(node).backgroundColor);
        paint(getComputedStyle(document.documentElement).getPropertyValue('--jf-palette-background-default'));
        layers.forEach(paint);
        const background = luminance();
        paint(getComputedStyle(element).color);
        const [dark, light] = [background, luminance()].sort((a, b) => a - b);
        return (light + 0.05) / (dark + 0.05);
    };
    return [...document.querySelectorAll(`${scope} *`)]
        .filter(node => node.checkVisibility() && !node.closest(':disabled, .hopparrOwned, option, style') && [...node.childNodes].some(child => child.nodeType === Node.TEXT_NODE && child.textContent.trim()))
        .map(node => ({ text: node.textContent.trim().slice(0, 30), className: node.className, contrast: Math.round(contrast(node) * 100) / 100 }))
        .filter(({ contrast }) => contrast < 4.5);
}, scope);

export const THEMES = ['dark', 'light', 'appletv', 'blueradiance', 'purplehaze', 'wmc'];

/** As Jellyfin does it when the dashboard's theme is changed in the display settings. */
export const setTheme = (page, theme) => page.evaluate(theme => new Promise(resolve => {
    const old = document.querySelector('link[href*="themes/"]');
    const link = old.cloneNode();
    link.href = old.href.replace(/themes\/\w+/, `themes/${theme}`);
    link.onload = resolve;
    old.replaceWith(link);
    document.documentElement.dataset.theme = theme;
}), theme);
