// What browser-check.mjs and the modules of panel-check.mjs share.
import { chromium } from '/n/node_modules/playwright/index.mjs';

export const BASE = 'http://127.0.0.1:8096';
export const DESKTOP = { viewport: { width: 1360, height: 850 } };
export const PHONE = {
    viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, isMobile: true, hasTouch: true,
    userAgent: 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36',
};
let failures = 0;
const browser = await chromium.launch();

export function check(name, passed, detail = '') {
    if (!passed) failures++;
    console.log(`${passed ? 'PASS' : 'FAIL'}  ${name}${passed ? '' : `  ${detail}`}`);
}

export async function appears(name, locator, timeout = 10000) {
    await locator.first().waitFor({ timeout }).then(() => check(name, true), error => check(name, false, error.message.split('\n')[0]));
}

export const noErrors = page => check('no script errors', page.errors.length === 0, page.errors.join('; '));

export async function login(user, locale, device) {
    const page = await (await browser.newContext({ ...device, locale })).newPage();
    page.errors = [];
    // Not Hopparr's: KefinTweaks 0.5.3 throws the first on every start; Jellyfin itself the others when a page is left early.
    const known = ['ApiClient is not available', 'CancelledError', 't.scrollHandler is not a function'];
    page.on('pageerror', error => known.includes(error.message) || page.errors.push(error.message));
    await page.goto(`${BASE}/web/`);
    const name = page.locator('#txtManualName');
    const manual = page.locator('.btnManual');
    await name.or(manual).first().waitFor();
    await page.waitForTimeout(1500);
    if (await manual.isVisible()) await manual.click();
    await name.fill(user);
    await page.fill('#txtManualPassword', `${user}-test`);
    await page.locator('.manualLoginForm button[type=submit]').click();
    await page.waitForURL('**/#/home*');
    await recordToasts(page);
    return page;
}

/** Into window.toasts, because they vanish after a few seconds. A reload ends it. */
export const recordToasts = page => page.evaluate(() => {
    window.toasts = [];
    new MutationObserver(changes => changes.forEach(change => change.addedNodes.forEach(node => {
        if (node.classList?.contains('toast') || node.parentElement?.matches('.hp-toast')) window.toasts.push(node.textContent);
    }))).observe(document.body, { childList: true, subtree: true });
});

export const shot = (page, name) => page.waitForTimeout(500).then(() => page.screenshot({ path: `/d/screenshots/${name}.png` }));

/** Calls the plugin as the page's user. */
export async function api(page, path, headers = {}) {
    return page.evaluate(async ([path, headers]) => {
        const all = {};
        ApiClient.setRequestHeaders(all);
        const response = await fetch(ApiClient.getUrl(path), { headers: { ...all, ...headers } });
        return { status: response.status, body: await response.text() };
    }, [path, headers]);
}

export async function finish() {
    await browser.close();
    process.exitCode = failures ? 1 : 0;
}
