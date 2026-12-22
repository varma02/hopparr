// Drives the test server from dev/test-server.sh in a real browser and saves screenshots to dev/screenshots.
// Run one scenario at a time from the project folder, desktopEnglish first and on a freshly started stub:
//   podman run --rm --pod hopparr-plugin-test --security-opt label=disable -v "$PWD/dev/.run/node:/n" -v "$PWD/dev:/d" \
//     mcr.microsoft.com/playwright:v1.66.1-noble node /d/browser-check.mjs desktopEnglish
import { chromium } from '/n/node_modules/playwright/index.mjs';

const BASE = 'http://127.0.0.1:8096';
const DESKTOP = { viewport: { width: 1360, height: 850 } };
const PHONE = {
    viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, isMobile: true, hasTouch: true,
    userAgent: 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36',
};
let failures = 0;
const browser = await chromium.launch();

function check(name, passed, detail = '') {
    if (!passed) failures++;
    console.log(`${passed ? 'PASS' : 'FAIL'}  ${name}${passed ? '' : `  ${detail}`}`);
}

async function appears(name, locator, timeout = 10000) {
    await locator.first().waitFor({ timeout }).then(() => check(name, true), error => check(name, false, error.message.split('\n')[0]));
}

async function login(user, locale, device) {
    const page = await (await browser.newContext({ ...device, locale })).newPage();
    page.errors = [];
    // KefinTweaks 0.5.3 throws this on every start, also without Hopparr.
    page.on('pageerror', error => error.message !== 'ApiClient is not available' && page.errors.push(error.message));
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
    // Toasts vanish after a few seconds, so they are recorded with the time they appeared.
    await page.evaluate(() => {
        window.toasts = [];
        new MutationObserver(changes => changes.forEach(change => change.addedNodes.forEach(node => {
            if (node.classList?.contains('toast')) window.toasts.push(node.textContent);
        }))).observe(document.body, { childList: true, subtree: true });
    });
    return page;
}

const shot = (page, name) => page.waitForTimeout(500).then(() => page.screenshot({ path: `/d/screenshots/${name}.png` }));
const card = (page, title) => page.locator('.hopparrCard', { has: page.getByText(title, { exact: true }) });
// Jellyfin's own results, or those KefinTweaks shows instead.
const libraryResults = page => page.locator('.searchResults:visible, #smart-search-results:visible');
const dialog = page => page.locator('.hopparrDialog');

async function search(page, query) {
    await page.evaluate(() => { location.hash = '#/search'; });
    // KefinTweaks replaces the search field, and empties it, shortly after the page opens.
    if (await page.evaluate(() => window.KefinTweaksConfig)) await page.locator('#smart-search-wrapper').waitFor();
    await page.fill('#searchTextInput', query);
}

async function openRequests(page) {
    await page.locator('[aria-controls=app-user-menu]').click();
    await page.locator('#app-user-menu .hopparrMenuEntry').click();
}

async function api(page, path, headers = {}) {
    return page.evaluate(async ([path, headers]) => {
        const all = {};
        ApiClient.setRequestHeaders(all);
        const response = await fetch(ApiClient.getUrl(path), { headers: { ...all, ...headers } });
        return { status: response.status, body: await response.text() };
    }, [path, headers]);
}

async function desktopEnglish() {
    const page = await login('anna', 'en-US', DESKTOP);
    await search(page, 'win');
    await appears('en: section heading', page.getByText('Not in the library yet'));
    const library = await libraryResults(page).locator('.card').first().elementHandle();
    const gap = await page.evaluate(card => document.querySelector('.hopparrSearch').getBoundingClientRect().top - card.getBoundingClientRect().bottom, library);
    check('section is below the library results', gap >= 0, gap);
    check('no poster falls back to an icon', await card(page, 'Winterland').locator('.cardImageIcon').count() === 1);
    await shot(page, 'desktop-search-en');

    // Every outcome of a request.
    await card(page, 'The Lost Winter').getByRole('button', { name: 'Request' }).click();
    await appears('dialog shows the overview', dialog(page).getByText('Balatonon'));
    await shot(page, 'desktop-dialog-en');
    await dialog(page).getByRole('button', { name: 'Request' }).click();
    await appears('spinner while searching', dialog(page).locator('.hopparrSpinner'), 1000);
    await shot(page, 'desktop-spinner-en');
    await appears('downloading with unknown ETA', dialog(page).getByText('calculating…'));
    await appears('card behind it follows', card(page, 'The Lost Winter').getByText('Downloading'));
    await appears('ETA appears', dialog(page).getByText(/Time left: (1 hour|(1 hour )?\d+ minutes?)$/), 12000);
    await shot(page, 'desktop-downloading-en');
    const cardBehind = await card(page, 'The Lost Winter').elementHandle();
    await page.goBack();
    await dialog(page).waitFor({ state: 'detached' }).then(() => check('browser back closes the dialog only', page.url().includes('query=win')));
    await page.waitForTimeout(1500);
    check('the search page behind it is untouched', await cardBehind.evaluate(node => node.isConnected));

    const outcomes = { 'Winter Harbor': 'Logged, this may take longer', 'Winter Tales of the River': 'Waiting for approval', 'Slow Winter': 'Requested', 'Winterland': 'Something went wrong' };
    for (const [title, status] of Object.entries(outcomes)) {
        await card(page, title).getByRole('button', { name: 'Request' }).click();
        await dialog(page).getByRole('button', { name: 'Request' }).click();
        await appears(`${title}: ${status}`, dialog(page).getByText(status, { exact: true }));
        await dialog(page).getByRole('button', { name: 'Close' }).click();
        await dialog(page).waitFor({ state: 'detached' });
    }
    await appears('requested one moves on by itself', card(page, 'Slow Winter').getByText('Downloading'), 12000);
    await shot(page, 'desktop-statuses-en');
    await page.waitForFunction(() => window.toasts.some(toast => toast.includes('Slow Winter')), null, { timeout: 30000 });
    await shot(page, 'desktop-toast-en');
    await page.waitForTimeout(6000);
    const toasts = await page.evaluate(() => window.toasts.filter(toast => toast.includes('ready to watch')));
    check('one toast per ready movie', toasts.sort().join() === 'Slow Winter is ready to watch!,The Lost Winter is ready to watch!', toasts.join());

    // Refusals say why instead of offering the button again.
    await search(page, 'summer');
    for (const [title, reason] of Object.entries({ 'Next Summer': 'Not released yet', 'Old Summer': 'Already in the library', 'Forbidden Summer': 'You can\'t request movies' })) {
        await card(page, title).getByRole('button', { name: 'Request' }).click();
        await dialog(page).getByRole('button', { name: 'Request' }).click();
        await appears(`${title}: ${reason}`, dialog(page).getByText(reason));
        await dialog(page).getByRole('button', { name: 'Close' }).click();
        await dialog(page).waitFor({ state: 'detached' });
    }
    await page.waitForTimeout(1500);
    check('refusals stay on the cards', await page.locator('.hopparrCard').getByRole('button', { name: 'Request' }).count() === 0);
    check('one "no results" message', await page.locator('.noItemsMessage:visible').count() === 1);
    await shot(page, 'desktop-refusals-en');
    await search(page, 'win');
    await page.locator('.hopparrCard').first().waitFor();

    // My requests, watching for a flash of "page not found".
    await page.evaluate(() => {
        window.flashes = 0;
        const look = () => { if (document.querySelector('#fallbackPage h1:not(.hopparrRequests h1)')?.offsetParent) window.flashes++; requestAnimationFrame(look); };
        look();
    });
    await openRequests(page);
    await appears('my requests page', page.locator('.hopparrRow'));
    check('no flash of "page not found"', await page.evaluate(() => window.flashes) === 0, await page.evaluate(() => window.flashes));
    check('page title', await page.title() === 'My requests', await page.title());
    await appears('titles in the display language', page.locator('.hopparrRow').getByText('The Lost Winter (2023)'));
    check('five requests listed', await page.locator('.hopparrRow').count() === 5);
    await shot(page, 'desktop-requests-en');

    // Away and back.
    await page.goBack();
    await appears('back to search: section returns', page.locator('.hopparrCard'));
    await page.goForward();
    await appears('forward to requests', page.locator('.hopparrRow'));
    await page.evaluate(() => { location.hash = '#/home'; });
    await page.waitForTimeout(1000);
    await search(page, 'harbor');
    await appears('search again after home', card(page, 'Winter Harbor'));
    check('one section only', await page.locator('.hopparrSearch').count() === 1);
    await page.fill('#searchTextInput', '');
    await page.locator('.hopparrCard').first().waitFor({ state: 'detached' }).then(() => check('cleared query empties the section', true));

    // A slow answer to an old query must not replace the newer one.
    await page.fill('#searchTextInput', 'harbor slow');
    await page.waitForTimeout(900);
    await page.fill('#searchTextInput', 'winterland');
    await appears('newer query shown', card(page, 'Winterland'));
    await page.waitForTimeout(3500);
    check('stale answer dropped', await card(page, 'Winter Harbor').count() === 0);
    check('no script errors', page.errors.length === 0, page.errors.join('; '));

    // What a normal user may not do, and a forged identity.
    check('settings refused', (await api(page, 'Plugins/6b1f0c3e52c44a0e9d0b7f5f3c1a8e42/Configuration')).status === 403);
    const test = await page.evaluate(async () => {
        const headers = { 'Content-Type': 'application/json' };
        ApiClient.setRequestHeaders(headers);
        return (await fetch(ApiClient.getUrl('Hopparr/Test'), { method: 'POST', headers, body: '{}' })).status;
    });
    check('connection test refused', test === 403, test);
    const mine = await api(page, 'Hopparr/Requests?lang=en');
    const forged = await api(page, 'Hopparr/Requests?lang=en&userId=00000000000000000000000000000001', { 'X-Hopparr-User': '00000000-0000-0000-0000-000000000001', 'X-Hopparr-Admin': 'true' });
    check('forged identity ignored', JSON.parse(forged.body).length === 5 && JSON.parse(mine.body).length === 5, forged.body.slice(0, 200));
}

async function phoneHungarian() {
    const page = await login('admin', 'hu-HU', PHONE);
    await search(page, 'tél');
    await appears('hu: section heading', page.getByText('Még nincs a könyvtárban'));
    await appears('hu: title and original title', page.getByText('2023 · The Lost Winter'));
    check('HTML in data stays text', await page.getByText('A tél <b>királynője</b>').count() === 1);
    await shot(page, 'phone-search-hu');
    await card(page, 'A tél <b>királynője</b>').getByRole('button', { name: 'Kérem' }).click();
    await shot(page, 'phone-dialog-hu');
    check('HTML in the overview is not run', await page.title() !== 'hacked' && await dialog(page).locator('img[src="x"]').count() === 0);
    await dialog(page).getByRole('button', { name: 'Kérem' }).click();
    await appears('hu: downloading', dialog(page).getByText('Letöltés folyamatban'));
    await dialog(page).getByRole('button', { name: 'Bezárás' }).click();
    await dialog(page).waitFor({ state: 'detached' });
    await search(page, 'nyár');
    await card(page, 'Jövő nyár').getByRole('button', { name: 'Kérem' }).click();
    await dialog(page).getByRole('button', { name: 'Kérem' }).click();
    await appears('hu: refusal', dialog(page).getByText('Még nem jelent meg'));
    await dialog(page).getByRole('button', { name: 'Bezárás' }).click();
    await dialog(page).waitFor({ state: 'detached' });
    await page.locator('[aria-controls=app-user-menu]').click();
    await shot(page, 'phone-menu-hu');
    await page.locator('#app-user-menu .hopparrMenuEntry').click();
    await appears('hu: my requests', page.getByRole('heading', { name: 'Kéréseim' }));
    await appears('hu: ETA', page.getByText(/Hátravan: (1 óra|(1 óra )?\d+ perc)$/));
    await shot(page, 'phone-requests-hu');
    const overlaps = await page.evaluate(() => {
        const boxes = [...document.querySelectorAll('.MuiToolbar-root a, .MuiToolbar-root button')].map(e => e.getBoundingClientRect()).filter(box => box.width);
        return boxes.some((a, i) => boxes.slice(i + 1).some(b => a.left < b.right - 1 && b.left < a.right - 1 && a.top < b.bottom - 1 && b.top < a.bottom - 1));
    });
    check('header buttons do not overlap', !overlaps);
    check('own requests only', await page.locator('.hopparrRow').count() === 1);
    check('menu closed', !await page.locator('#app-user-menu .hopparrMenuEntry').isVisible());
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

async function legacyLayoutAndSettings() {
    const page = await login('admin', 'en-US', DESKTOP);
    await page.evaluate(() => { location.hash = `#/configurationpage?name=Hopparr`; });
    await page.waitForFunction(() => document.querySelector('#hopparrUrl')?.value);
    check('no missing-script warning', !await page.locator('#hopparrScriptMissing').isVisible());
    const test = async (name, expected) => {
        await page.click('#hopparrTest');
        await appears(name, page.locator('#hopparrTestResult', { hasText: expected }));
    };
    await test('connection ok', 'Connected.');
    await shot(page, 'desktop-settings-en');
    await page.fill('#hopparrSecret', 'wrong');
    await test('wrong secret', 'the secret is wrong');
    await page.fill('#hopparrUrl', 'http://127.0.0.1:9');
    await test('unreachable', 'can\'t be reached');
    await page.fill('#hopparrUrl', 'hopparr:8080');
    await test('address without http://', 'can\'t be reached');
    await page.fill('#hopparrUrl', 'http://127.0.0.1:8080');
    await page.fill('#hopparrSecret', 'stub-secret');
    await page.locator('#hopparrSettingsPage button[type=submit]').click();
    await appears('saved', page.locator('.toast'));

    await page.evaluate(() => localStorage.setItem('layout', 'desktop-legacy'));
    await page.goto(`${BASE}/web/#/home`);
    await page.reload();
    await page.locator('.mainDrawerButton').click();
    await appears('legacy drawer entry', page.locator('.mainDrawer .hopparrMenuEntry'));
    await shot(page, 'desktop-legacy-drawer');
    await page.locator('.mainDrawer .hopparrMenuEntry').click();
    await appears('legacy: my requests', page.locator('.hopparrRequests'));
    check('legacy header title', await page.locator('.pageTitle').innerText() === 'My requests');
    await shot(page, 'desktop-legacy-requests');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

async function containerDown() {
    const page = await login('anna', 'hu-HU', PHONE);
    await search(page, 'winter');
    await appears('library results still shown', libraryResults(page).locator('.card'));
    await appears('one quiet line', page.getByText('A Hopparr most nem elérhető'));
    await shot(page, 'phone-down-hu');
    await openRequests(page);
    await appears('requests page says so too', page.locator('.hopparrRequests').getByText('A Hopparr most nem elérhető'));
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** With File Transformation's folder moved away and Jellyfin restarted. */
async function transformationMissing() {
    const page = await login('admin', 'hu-HU', DESKTOP);
    await page.evaluate(() => { location.hash = `#/configurationpage?name=Hopparr`; });
    await appears('settings page warns', page.getByText('szkriptje nem töltődött be'));
    await shot(page, 'desktop-settings-missing-hu');
}

/** After desktopEnglish, whose requests it shows. */
async function lightTheme() {
    const page = await login('anna', 'hu-HU', DESKTOP);
    await page.evaluate(() => localStorage.setItem(`${ApiClient.getCurrentUserId()}-appTheme`, 'light'));
    await page.reload();
    await search(page, 'win');
    await libraryResults(page).first().waitFor();
    await card(page, 'Winterland').locator('.hopparrCardPoster').click();
    await shot(page, 'desktop-light-hu');
    await page.goBack();
    await openRequests(page);
    await page.locator('.hopparrRow').first().waitFor();
    await shot(page, 'desktop-light-requests-hu');
}

/** Two people want the same movie. Needs a freshly started stub. */
async function twoPeople() {
    const [anna, admin] = [await login('anna', 'hu-HU', DESKTOP), await login('admin', 'en-US', PHONE)];
    const request = async (page, title, label) => {
        await card(page, title).getByRole('button', { name: label, exact: true }).click();
        await dialog(page).getByRole('button', { name: label, exact: true }).click();
        await dialog(page).locator('.hopparrSpinner').waitFor({ state: 'detached' });
    };
    const close = async (page, label) => {
        await dialog(page).getByRole('button', { name: label }).click();
        await dialog(page).waitFor({ state: 'detached' });
    };
    await search(anna, 'win');
    await request(anna, 'Winter Harbor', 'Kérem');
    await close(anna, 'Bezárás');
    await request(anna, 'Az elveszett tél', 'Kérem');
    await close(anna, 'Bezárás');
    check('own request: no second button', await card(anna, 'Az elveszett tél').getByRole('button', { name: 'Kérem én is' }).count() === 0);

    await search(admin, 'win');
    const lost = card(admin, 'The Lost Winter');
    await appears('somebody else\'s status is shown', lost.getByText('Downloading'));
    await appears('with a "Me too" button', lost.getByRole('button', { name: 'Me too' }));
    await lost.scrollIntoViewIfNeeded();
    await shot(admin, 'phone-metoo-en');
    await openRequests(admin);
    await appears('not in my requests yet', admin.getByText('You haven\'t requested anything yet.'));
    await admin.goBack();
    const meToo = await lost.getByRole('button', { name: 'Me too' }).elementHandle();
    await admin.waitForTimeout(5500);
    check('polling leaves the button alone', await meToo.evaluate(node => node.isConnected));
    await appears('its status follows on screen', lost.getByText(/Adding to the library|Ready to watch/), 25000);
    await appears('until it is ready', lost.getByText('Ready to watch'), 12000);
    check('no button when ready', await lost.getByRole('button', { name: 'Me too' }).count() === 0);

    await request(admin, 'Winter Harbor', 'Me too');
    await appears('joined: the status without the button', dialog(admin).getByText('Logged, this may take longer'));
    check('button gone after joining', await dialog(admin).getByRole('button', { name: 'Me too' }).count() === 0);
    await close(admin, 'Close');

    await request(admin, 'Slow Winter', 'Request');
    await close(admin, 'Close');
    await search(anna, 'slow w');
    await search(anna, 'Slow Winter');
    await request(anna, 'Slow Winter', 'Kérem én is');
    await close(anna, 'Bezárás');
    await anna.waitForFunction(() => window.toasts.some(toast => toast.includes('Slow Winter')), null, { timeout: 25000 }).then(() => check('ready toast after joining', true));
    check('no toast for a movie only the other one wanted', !(await admin.evaluate(() => window.toasts)).some(toast => toast.includes('Lost Winter')));
    await openRequests(admin);
    await appears('joined one is in my requests', admin.locator('.hopparrRow').getByText('Winter Harbor (2021)'));
    check('and only joined or own ones', await admin.locator('.hopparrRow').count() === 2);
    check('answers never name another user', !(await api(admin, 'Hopparr/Search?q=win&lang=en')).body.includes(await anna.evaluate(() => ApiClient.getCurrentUserId())));
    check('no script errors', anna.errors.concat(admin.errors).length === 0, anna.errors.concat(admin.errors).join('; '));
}

/** The user's own language setting wins over the browser's. */
async function languageSetting() {
    const page = await login('anna', 'en-US', DESKTOP);
    await page.evaluate(() => localStorage.setItem(`${ApiClient.getCurrentUserId()}-language`, 'hu'));
    await page.reload();
    await page.locator('[aria-controls=app-user-menu]').click();
    await appears('menu follows the user setting', page.locator('#app-user-menu').getByText('Kéréseim'));
    await appears('as Jellyfin does', page.locator('#app-user-menu').getByText('Beállítások'));
}

const scenarios = { twoPeople, transformationMissing, languageSetting, lightTheme, desktopEnglish, phoneHungarian, legacyLayoutAndSettings, containerDown };
await scenarios[process.argv[2]]();
await browser.close();
process.exitCode = failures ? 1 : 0;
