// Drives the test server from dev/test-server.sh in a real browser and saves screenshots to dev/screenshots.
// Run one scenario at a time from the project folder, desktopEnglish first and on a freshly started stub:
//   podman run --rm --pod hopparr-plugin-test --security-opt label=disable -v "$PWD/dev/.run/node:/n" -v "$PWD/dev:/d" \
//     mcr.microsoft.com/playwright:v1.66.1-noble node /d/browser-check.mjs desktopEnglish
import { api, appears, BASE, check, DESKTOP, finish, login, PHONE, shot } from './browser.mjs';

const card = (page, title) => page.locator('.hopparrCard', { has: page.getByText(title, { exact: true }) });
/** A line of "My requests". */
const row = (page, title) => page.locator('.hopparrRow', { hasText: title });
// Jellyfin's own results, or those KefinTweaks shows instead.
const libraryResults = page => page.locator('.searchResults:visible, #smart-search-results:visible');
const dialog = page => page.locator('.hopparrDialog');

async function search(page, query) {
    await page.evaluate(() => { location.hash = '#/search'; });
    // KefinTweaks replaces the search field, and empties it, shortly after the page opens.
    if (await page.evaluate(() => window.KefinTweaksConfig)) await page.locator('#smart-search-wrapper').waitFor();
    await page.fill('#searchTextInput', query);
}

const entry = (page, menu) => page.locator(`${menu} .hopparrMenuEntry:visible`);

/** From the top bar or, where that has no room, from the drawer. */
async function openRequests(page) {
    if (page.viewportSize().width < 900) {
        await page.evaluate(() => { location.hash = '#/home'; });
        await page.locator('.MuiToolbar-root button:has([data-testid=MenuIcon])').click();
        await entry(page, '.MuiDrawer-root').click();
    } else await entry(page, '.MuiToolbar-root').click();
}

const openDialog = (page, title) => card(page, title).locator('.hopparrCardPoster').click();

async function closeDialog(page) {
    await dialog(page).locator('.hopparrDialogClose').click();
    await dialog(page).waitFor({ state: 'detached' });
}

async function desktopEnglish() {
    const page = await login('anna', 'en-US', DESKTOP);
    await search(page, 'harbor slow');
    await appears('says that it is still looking', page.locator('.hopparrSearch').getByText('Looking for more movies…'));
    await page.waitForTimeout(1500);
    check('no "no results" while looking', await page.locator('.noItemsMessage:visible').count() === 0);
    await shot(page, 'desktop-searching-en');
    await card(page, 'Winter Harbor').waitFor();
    check('nor when only Hopparr has a result', await page.locator('.noItemsMessage:visible').count() === 0 && await page.locator('.hopparrLoading').count() === 0);
    await search(page, 'win');
    await appears('en: section heading', page.getByText('Not in the library yet'));
    const library = await libraryResults(page).locator('.card').first().elementHandle();
    const gap = await page.evaluate(card => document.querySelector('.hopparrSearch').getBoundingClientRect().top - card.getBoundingClientRect().bottom, library);
    check('section is below the library results', gap >= 0, gap);
    check('no poster falls back to an icon', await card(page, 'Winterland').locator('.cardImageIcon').count() === 1);
    await shot(page, 'desktop-search-en');

    // The button is on the poster, and only under the mouse.
    const hovered = card(page, 'The Lost Winter');
    const opacity = () => hovered.locator('.hopparrOverlay').evaluate(node => getComputedStyle(node).opacity);
    check('no button without the mouse', await opacity() === '0');
    await hovered.locator('.cardText-first').hover();
    await page.waitForTimeout(400);
    check('button under the mouse', await opacity() === '1');
    const [posterBox, buttonBox] = [await hovered.locator('.cardScalable').boundingBox(), await hovered.getByRole('button', { name: 'Request' }).boundingBox()];
    check('inside the poster', buttonBox.y > posterBox.y && buttonBox.y + buttonBox.height < posterBox.y + posterBox.height && buttonBox.x >= posterBox.x && buttonBox.x + buttonBox.width <= posterBox.x + posterBox.width);
    await shot(page, 'desktop-hover-en');

    // Every outcome of a request.
    await hovered.getByRole('button', { name: 'Request' }).click();
    await appears('dialog shows the overview', dialog(page).getByText('Balatonon'));
    const address = name => dialog(page).getByRole('link', { name, exact: true }).getAttribute('href');
    check('links to IMDb and TMDB', await address('IMDb') === 'https://www.imdb.com/title/tt0000001/' && await address('TMDB') === 'https://www.themoviedb.org/movie/1');
    const [dialogBox, closeBox] = [await dialog(page).boundingBox(), await dialog(page).getByRole('button', { name: 'Close' }).boundingBox()];
    check('X in the top right corner', closeBox.y - dialogBox.y < 20 && dialogBox.x + dialogBox.width - closeBox.x - closeBox.width < 25, JSON.stringify([dialogBox, closeBox]));
    await shot(page, 'desktop-dialog-en');
    await dialog(page).getByRole('button', { name: 'Request' }).click();
    await appears('spinner while searching', dialog(page).locator('.hopparrSpinner'), 1000);
    await shot(page, 'desktop-spinner-en');
    await appears('downloading with unknown ETA', dialog(page).getByText('calculating…'));
    await appears('card behind it follows', card(page, 'The Lost Winter').getByText('Downloading'));
    await appears('then when it can be watched', dialog(page).getByText(/^Can be watched in about (1 hour|(1 hour )?\d+ minutes?)$/), 12000);
    check('here the whole download takes as long, which is not said twice', await dialog(page).getByText('time left').count() === 0);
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
        if (title === 'Winterland') check('no IMDb link without an ID', await dialog(page).getByRole('link').count() === 1);
        await closeDialog(page);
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
        await closeDialog(page);
    }
    await page.waitForTimeout(1500);
    check('refusals stay on the cards', await page.locator('.hopparrCard').getByRole('button', { name: 'Request' }).count() === 0);
    check('no "no results" next to results', await page.locator('.noItemsMessage:visible').count() === 0);
    await search(page, 'nothing like it');
    await appears('"no results" when really nothing is found', page.locator('.noItemsMessage:visible'));
    check('and only once', await page.locator('.noItemsMessage:visible').count() === 1);
    await search(page, 'summer');
    await card(page, 'Next Summer').waitFor();
    await shot(page, 'desktop-refusals-en');
    await search(page, 'win');
    await appears('a movie deleted after it was ready can be requested', card(page, 'The Lost Winter').getByRole('button', { name: 'Request' }));
    await appears('a denied one says until when it can\'t', card(page, 'Winter Tales of the River').getByText(/Can be requested again from \w+ \d+, \d{4}/));
    check('and has no button', await card(page, 'Winter Tales of the River').getByRole('button', { name: 'Request' }).count() === 0);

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
    await appears('titles in the display language', page.locator('.hopparrRow').getByText('The Lost Winter'));
    check('five requests listed', await page.locator('.hopparrRow').count() === 5);
    await shot(page, 'desktop-requests-en');

    // Where the rows lead.
    await appears('a denied one says why, as text', row(page, 'Winter Tales of the River').getByText('It is on another service, <b>sorry</b>.'));
    await row(page, 'Winter Tales of the River').click();
    await appears('denied: the dialog says why', dialog(page).getByText('It is on another service, <b>sorry</b>.'));
    await appears('and until when it can\'t be requested', dialog(page).getByText('Can be requested again from'));
    check('without a button', await dialog(page).getByRole('button', { name: 'Request' }).count() === 0);
    await shot(page, 'desktop-denied-en');
    await closeDialog(page);
    await page.request.post('http://127.0.0.1:8080/stub/denialDays/0');
    await page.reload(); // The page asks for finished requests only once a minute.
    await row(page, 'Winter Tales of the River').click();
    await appears('when that time is over it can be requested', dialog(page).getByRole('button', { name: 'Request' }));
    await closeDialog(page);
    await page.request.post('http://127.0.0.1:8080/stub/denialDays/90');
    check('still on my requests', page.url().includes('#/hopparr') && await page.locator('.hopparrRow').count() === 5);
    await row(page, 'Winter Harbor').focus();
    await page.keyboard.press('Enter');
    await appears('not found yet: the dialog with its status', dialog(page).getByText('Logged, this may take longer'));
    await appears('and its overview', dialog(page).getByText('A lighthouse keeper'));
    await closeDialog(page);
    await row(page, 'Slow Winter').click();
    await appears('ready but deleted since: can be requested', dialog(page).getByRole('button', { name: 'Request' }));
    await closeDialog(page);
    await row(page, 'The Lost Winter').click();
    await page.waitForURL(/#\/details\?id=/, { timeout: 8000 }).then(() => check('ready: the movie\'s own page', true), () => check('ready: the movie\'s own page', false, page.url()));
    await appears('of the right movie', page.getByText('Winter Sun').first());
    await page.goBack();
    await page.locator('.hopparrRow').first().waitFor();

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

const openedFromDrawer = page => entry(page, '.MuiDrawer-root').click();

async function phoneHungarian() {
    const page = await login('admin', 'hu-HU', PHONE);
    await search(page, 'tél');
    await appears('hu: section heading', page.getByText('Még nincs a könyvtárban'));
    await appears('hu: title and original title', page.getByText('2023 · The Lost Winter'));
    check('HTML in data stays text', await page.getByText('A tél <b>királynője</b>').count() === 1);
    await shot(page, 'phone-search-hu');
    check('no button on the poster without a mouse', await page.locator('.hopparrOverlay').count() === 0);
    await openDialog(page, 'A tél <b>királynője</b>');
    await shot(page, 'phone-dialog-hu');
    check('HTML in the overview is not run', await page.title() !== 'hacked' && await dialog(page).locator('img[src="x"]').count() === 0);
    await dialog(page).getByRole('button', { name: 'Kérem' }).click();
    await appears('hu: downloading', dialog(page).getByText('Letöltődik'));
    await closeDialog(page);
    await search(page, 'nyár');
    await openDialog(page, 'Jövő nyár');
    await dialog(page).getByRole('button', { name: 'Kérem' }).click();
    await appears('hu: refusal', dialog(page).getByText('Még nem jelent meg'));
    await closeDialog(page);
    await page.evaluate(() => { location.hash = '#/home'; });
    await page.locator('.MuiToolbar-root button:has([data-testid=MenuIcon])').click();
    await entry(page, '.MuiDrawer-root').waitFor();
    await shot(page, 'phone-menu-hu');
    await openedFromDrawer(page);
    await appears('hu: my requests', page.getByRole('heading', { name: 'Kéréseim' }));
    await appears('hu: when it can be watched', page.getByText(/^Kb\. (1 óra|(1 óra )?\d+ perc) múlva nézhető$/));
    await shot(page, 'phone-requests-hu');
    const overlaps = await page.evaluate(() => {
        const boxes = [...document.querySelectorAll('.MuiToolbar-root a, .MuiToolbar-root button')].map(e => e.getBoundingClientRect()).filter(box => box.width);
        return boxes.some((a, i) => boxes.slice(i + 1).some(b => a.left < b.right - 1 && b.left < a.right - 1 && a.top < b.bottom - 1 && b.top < a.bottom - 1));
    });
    check('header buttons do not overlap', !overlaps);
    check('own requests only', await page.locator('.hopparrRow').count() === 1);
    check('drawer closed', await entry(page, '.MuiDrawer-root').count() === 0);
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

const notice = page => page.locator('#itemDetailPage:not(.hide) .hopparrNotice');
const stub = (page, path) => page.request.post(`http://127.0.0.1:8080/stub/${path}`);

const itemIds = page => page.evaluate(async () => {
    const { Items } = await ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Movie' });
    return Object.fromEntries(Items.map(item => [item.Name.split(' (')[0], item.Id]));
});

async function openItem(page, id) {
    await page.evaluate(id => { location.hash = `#/details?id=${id}`; }, id);
    await page.locator('#itemDetailPage:not(.hide) .nameContainer:not(:empty)').waitFor();
}

async function join(page, title, label) {
    await search(page, title);
    await openDialog(page, title);
    await dialog(page).getByRole('button', { name: label }).click();
    await dialog(page).getByRole('button', { name: label }).waitFor({ state: 'detached' });
    await dialog(page).locator('.hopparrSpinner').waitFor({ state: 'detached' });
    await closeDialog(page);
}

/** Movies that can be watched while they download. Needs a freshly started stub. */
async function watching() {
    const page = await login('anna', 'en-US', DESKTOP);
    const goToMovie = dialog(page).getByRole('button', { name: 'Go to the movie' });

    // From its request to the end, on screen all the time.
    await search(page, 'quick');
    await openDialog(page, 'Quick Show');
    await dialog(page).getByRole('button', { name: 'Request' }).click();
    await dialog(page).getByText('Downloading').waitFor();
    check('at first it can\'t be watched', !await goToMovie.isVisible() && await dialog(page).getByText('Can be watched already').count() === 0);
    await appears('then it can, while it downloads', dialog(page).getByText('Can be watched already'), 15000);
    await appears('with a way to it', goToMovie);
    check('fast enough: no warning', await dialog(page).getByText('may stop').count() === 0);
    check('a toast says so', (await page.evaluate(() => window.toasts)).join() === 'Quick Show can be watched already, while the rest still downloads!', (await page.evaluate(() => window.toasts)).join());
    await shot(page, 'desktop-watchable-en');
    await appears('until it is ready', dialog(page).getByText('Ready to watch'), 25000);
    check('no second toast', await page.evaluate(() => window.toasts.length) === 1);
    await goToMovie.click();
    await page.waitForFunction(() => window.toasts.some(toast => toast.includes('isn\'t in your library'))).then(() => check('says when Jellyfin doesn\'t have it', true));
    await closeDialog(page);

    // Found through the library, without a request of one's own.
    const ids = await itemIds(page);
    await openItem(page, ids['Slow River']);
    await appears('notice on the movie\'s page, found by its IMDb ID', notice(page).getByText('Still downloading: 95%'));
    await appears('with the warning', notice(page).getByText('It downloads slower than it plays, so it may stop. Better wait about 45 minutes.'));
    await page.waitForTimeout(1000);
    await shot(page, 'desktop-notice-en');
    await openItem(page, ids['Winter Sun']);
    await page.waitForTimeout(1500);
    check('none for a complete movie', await notice(page).count() === 0);
    await openItem(page, ids['Unfinished Song']);
    await appears('paused, found by its TMDB ID', notice(page).getByText('Still downloading: 42% · Download paused'));
    await appears('with its warning', notice(page).getByText('The download isn\'t progressing, so it may stop.'));
    const headers = { 'X-Hopparr-Secret': 'stub-secret', 'X-Hopparr-Admin': 'true' };
    const { requests: all } = await (await page.request.get('http://127.0.0.1:8080/api/admin/requests?lang=en&finished=50', { headers })).json();
    await page.request.post(`http://127.0.0.1:8080/api/admin/requests/${all.find(view => view.request.tmdbId === 17).request.id}/resume?lang=en`, { headers });
    await appears('it follows the download', notice(page).getByText('Still downloading: 95%'));
    check('the warning goes too', await notice(page).getByText('may stop').count() === 0);
    await stub(page, 'requests/17/Ready');
    await notice(page).waitFor({ state: 'detached', timeout: 8000 }).then(() => check('gone when it is complete', true), () => check('gone when it is complete', false));
    await page.goBack();
    await page.waitForTimeout(500);
    await page.goBack();
    await appears('back at the other movie', notice(page).getByText('Better wait'));
    check('only one notice', await notice(page).count() === 1);

    // In search, in the dialog and on my requests.
    await search(page, 'river');
    const river = card(page, 'Slow River');
    await appears('search card: can be watched', river.getByText('Can be watched already'));
    check('search card: the rest is left to the dialog', await river.locator('.hopparrStatus > *').count() === 2);
    await openDialog(page, 'Slow River');
    await appears('dialog: the warning', dialog(page).getByText('Better wait about 45 minutes'));
    await shot(page, 'desktop-watchable-slow-en');
    await goToMovie.click();
    await page.waitForURL(/#\/details\?id=/);
    await appears('the button leads to the movie', notice(page));
    await page.goBack();
    await river.waitFor();
    check('one step back to the search', page.url().includes('query=river') && await dialog(page).count() === 0, page.url());
    await join(page, 'Slow River', 'Me too');
    await join(page, 'Early Show', 'Me too');
    await search(page, 'clock');
    await appears('stopped', card(page, 'Stopped Clock').getByText('Stopped', { exact: true }));
    await join(page, 'Stopped Clock', 'Me too');

    // Not enough is downloaded yet.
    await search(page, 'reel');
    await appears('search card: when it can be watched', card(page, 'The Long Reel').getByText('Can be watched in about 26 minutes'));
    check('and nothing more', await card(page, 'The Long Reel').locator('.hopparrStatus > *').count() === 2);
    await shot(page, 'desktop-waiting-card-en');
    await openDialog(page, 'The Long Reel');
    await dialog(page).getByRole('button', { name: 'Me too' }).click();
    await dialog(page).getByRole('button', { name: 'Me too' }).waitFor({ state: 'detached' });
    const lines = scope => scope.locator('.hopparrWatchable').evaluate(node => [...node.parentElement.children].map(line => line.textContent).filter(Boolean).join('|'));
    const all22 = 'Downloading · 12%|Can be watched in about 26 minutes|Download time left: 1 hour 30 minutes';
    check('dialog: percentage, when it can be watched, and the whole download', await lines(dialog(page)) === all22, await lines(dialog(page)));
    await shot(page, 'desktop-waiting-en');
    await closeDialog(page);

    await openRequests(page);
    await row(page, 'The Long Reel').waitFor();
    check('my requests: the same', await lines(row(page, 'The Long Reel')) === all22, await lines(row(page, 'The Long Reel')));
    const bar = await row(page, 'The Long Reel').locator('.itemProgressBarForeground').evaluate(node => node.offsetWidth / node.parentElement.offsetWidth);
    check('with a progress bar', Math.abs(bar - 0.12) < 0.01, bar);
    check('only for downloads', await page.locator('.hopparrRow .itemProgressBar').count() === await page.locator('.hopparrRow').getByText(/^Download(ing| paused) · /).count());
    await appears('my requests: the warning', row(page, 'Slow River').getByText('Better wait about 45 minutes'));
    await appears('my requests: stopped', row(page, 'Stopped Clock').getByText('Stopped', { exact: true }));
    check('no warning for the fast one', await row(page, 'Early Show').getByText('may stop').count() === 0);
    await page.mouse.move(0, 0);
    await shot(page, 'desktop-requests-watchable-en');
    const [reel, poster] = [await row(page, 'The Long Reel').elementHandle(), await row(page, 'The Long Reel').locator('img').elementHandle()];
    await reel.focus();
    await page.waitForResponse(response => response.url().includes('Hopparr/Requests'), { timeout: 8000 });
    await page.waitForTimeout(500);
    check('rows, posters and the focus stay while polling', await poster.evaluate(node => node.isConnected) && await reel.evaluate(node => node === document.activeElement));
    await row(page, 'Early Show').click();
    await page.waitForURL(/#\/details\?id=/).then(() => check('its row opens the movie', page.url().includes(ids['Early Show']), page.url()));
    await appears('which says that it still downloads', notice(page).getByText('Still downloading'));

    // Usually nothing is downloading.
    await stub(page, 'requests/15/Ready');
    await stub(page, 'requests/16/Ready');
    await notice(page).waitFor({ state: 'detached' });
    let calls = 0;
    page.on('request', request => { if (request.url().includes('Hopparr/Downloads')) calls++; });
    await openItem(page, ids['Winter Sun']);
    await page.waitForTimeout(7000);
    check('then it asks once', calls === 1, calls);
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** The same on a phone, in Hungarian. Needs a freshly started stub. */
async function watchingPhone() {
    const page = await login('anna', 'hu-HU', PHONE);
    await page.waitForTimeout(8000); // Until enough is downloaded.
    for (const title of ['Hosszú tekercs', 'Korai vetítés', 'Lassú folyó', 'Félbehagyott dal']) await join(page, title, 'Kérem én is');
    await page.waitForFunction(() => window.toasts.some(toast => toast.includes('Korai vetítés már nézhető, miközben'))).then(() => check('hu: toast', true));
    await openDialog(page, 'Félbehagyott dal');
    await appears('hu: paused', dialog(page).getByText('A letöltés szünetel'));
    check('hu: without time left', await dialog(page).getByText('hátravan').count() === 0);
    await appears('hu: warning', dialog(page).getByText('Most nem halad a letöltés, ezért megakadhat.'));
    await shot(page, 'phone-paused-hu');
    await closeDialog(page);
    await openRequests(page);
    await appears('hu: watchable', row(page, 'Lassú folyó').getByText('Már nézhető'));
    await appears('hu: how long to wait', row(page, 'Lassú folyó').getByText('Ennyit érdemes még várni: 45 perc.'));
    check('no toast for those that may stop', (await page.evaluate(() => window.toasts)).filter(toast => /Lassú|Félbehagyott/.test(toast)).length === 0);
    await appears('hu: when it can be watched', row(page, 'Hosszú tekercs').getByText('Kb. 26 perc múlva nézhető', { exact: true }));
    await appears('hu: and the whole download', row(page, 'Hosszú tekercs').getByText('A letöltésből hátravan: 1 óra 30 perc', { exact: true }));
    check('requests fit the screen', await page.evaluate(() => document.documentElement.scrollWidth) <= 390);
    await shot(page, 'phone-requests-watchable-hu');
    await row(page, 'Hosszú tekercs').tap();
    await appears('hu: dialog', dialog(page).getByText('Kb. 26 perc múlva nézhető'));
    await shot(page, 'phone-waiting-hu');
    await closeDialog(page);
    await row(page, 'Lassú folyó').tap();
    await appears('hu: notice', notice(page).getByText('Még letöltődik: 95%'));
    const width = await page.evaluate(() => document.documentElement.scrollWidth);
    check('fits the screen', width <= 390, width);
    await page.waitForTimeout(1000);
    await shot(page, 'phone-notice-hu');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

async function legacyLayout() {
    const page = await login('admin', 'en-US', DESKTOP);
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

/** After desktopEnglish, whose requests it shows. */
async function lightTheme() {
    const page = await login('anna', 'hu-HU', DESKTOP);
    await page.evaluate(() => localStorage.setItem(`${ApiClient.getCurrentUserId()}-appTheme`, 'light'));
    await page.reload();
    await search(page, 'win');
    await libraryResults(page).first().waitFor();
    await openDialog(page, 'Az elveszett tél');
    await shot(page, 'desktop-light-hu');
    await dialog(page).getByRole('button', { name: 'Kérem' }).click();
    await dialog(page).locator('.hopparrSpinner').waitFor({ state: 'detached' });
    await closeDialog(page);
    await openRequests(page);
    await page.locator('.hopparrRow').first().waitFor();
    await shot(page, 'desktop-light-requests-hu');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** Two people want the same movie. Needs a freshly started stub. */
async function twoPeople() {
    const [anna, admin] = [await login('anna', 'hu-HU', DESKTOP), await login('admin', 'en-US', PHONE)];
    const request = async (page, title, label) => {
        await openDialog(page, title);
        await dialog(page).getByRole('button', { name: label, exact: true }).click();
        await dialog(page).locator('.hopparrSpinner').waitFor({ state: 'detached' });
    };
    await search(anna, 'win');
    await request(anna, 'Winter Harbor', 'Kérem');
    await closeDialog(anna);
    await request(anna, 'Az elveszett tél', 'Kérem');
    await closeDialog(anna);
    check('own request: no second button', await card(anna, 'Az elveszett tél').getByRole('button', { name: 'Kérem én is' }).count() === 0);

    await search(admin, 'win');
    const lost = card(admin, 'The Lost Winter');
    await appears('somebody else\'s status is shown', lost.getByText('Downloading'));
    await openDialog(admin, 'The Lost Winter');
    await appears('with a "Me too" button', dialog(admin).getByRole('button', { name: 'Me too' }));
    await shot(admin, 'phone-metoo-en');
    const meToo = await dialog(admin).getByRole('button', { name: 'Me too' }).elementHandle();
    await admin.waitForTimeout(5500);
    check('polling leaves the button alone', await meToo.evaluate(node => node.isConnected));
    await closeDialog(admin);
    await appears('its status follows on screen', lost.getByText(/Adding to the library|Ready to watch/), 25000);
    await appears('until it is ready', lost.getByText('Ready to watch'), 12000);
    await openDialog(admin, 'The Lost Winter');
    check('no button when ready', await dialog(admin).getByRole('button', { name: 'Me too' }).count() === 0);
    await closeDialog(admin);

    await request(admin, 'Winter Harbor', 'Me too');
    await appears('joined: the status without the button', dialog(admin).getByText('Logged, this may take longer'));
    check('button gone after joining', await dialog(admin).getByRole('button', { name: 'Me too' }).count() === 0);
    await closeDialog(admin);

    await request(admin, 'Slow Winter', 'Request');
    await closeDialog(admin);
    await search(anna, 'slow w');
    await search(anna, 'Slow Winter');
    // Not the card of the search before, which doesn't know of the request yet.
    await card(anna, 'Slow Winter').locator('.hopparrStatus:not(:empty)').waitFor();
    await request(anna, 'Slow Winter', 'Kérem én is');
    await closeDialog(anna);
    await anna.waitForFunction(() => window.toasts.some(toast => toast.includes('Slow Winter')), null, { timeout: 25000 }).then(() => check('ready toast after joining', true));
    check('no toast for a movie only the other one wanted', !(await admin.evaluate(() => window.toasts)).some(toast => toast.includes('Lost Winter')));
    await openRequests(admin);
    await appears('joined one is in my requests', admin.locator('.hopparrRow').getByText('Winter Harbor'));
    check('and only joined or own ones', await admin.locator('.hopparrRow').count() === 2);
    check('answers never name another user', !(await api(admin, 'Hopparr/Search?q=win&lang=en')).body.includes(await anna.evaluate(() => ApiClient.getCurrentUserId())));
    check('no script errors', anna.errors.concat(admin.errors).length === 0, anna.errors.concat(admin.errors).join('; '));
}

/** The user's own language setting wins over the browser's. */
async function languageSetting() {
    const page = await login('anna', 'en-US', DESKTOP);
    await page.evaluate(() => localStorage.setItem(`${ApiClient.getCurrentUserId()}-language`, 'hu'));
    await page.reload();
    await appears('menu follows the user setting', page.locator('.MuiToolbar-root').getByText('Kéréseim'));
    await appears('as Jellyfin does', page.locator('.MuiToolbar-root').getByText('Kedvencek'));
    await shot(page, 'desktop-topbar-hu');
}

/** What is wrong with something in the library, from its page to the list of one's own reports. */
async function reporting() {
    const page = await login('anna', 'en-US', DESKTOP);
    const flag = page.locator('#itemDetailPage:not(.hide) .hopparrReport');
    const report = async (problem, message) => {
        await flag.click();
        await dialog(page).getByLabel('What is wrong?').selectOption({ label: problem });
        if (message) await dialog(page).getByLabel('Details').fill(message);
        await dialog(page).getByRole('button', { name: 'Send' }).click();
    };
    const ids = await page.evaluate(async () => {
        const { Items } = await ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Movie,Series,Season,Episode' });
        return Object.fromEntries(Items.map(item => [item.Type === 'Movie' ? item.Name.split(' (')[0] : item.Type, item.Id]));
    });

    await openRequests(page);
    await page.waitForTimeout(1500);
    check('no empty list of reports', await page.getByText('My reports').count() === 0);
    await openItem(page, ids['Winter Sun']);
    await appears('button on a movie', flag);
    check('with a name', await flag.getAttribute('title') === 'Report a problem');
    await shot(page, 'desktop-report-button-en');
    await flag.click();
    await dialog(page).getByRole('button', { name: 'Send' }).waitFor();
    await shot(page, 'desktop-report-dialog-en');
    await dialog(page).getByRole('button', { name: 'Cancel' }).click();
    await dialog(page).waitFor({ state: 'detached' });

    await report('Something else');
    await page.waitForTimeout(500);
    check('something else needs details', await dialog(page).count() === 1 && await dialog(page).locator('textarea:invalid').count() === 1);
    await dialog(page).getByLabel('Details').fill('<img src=x onerror="document.title=\'hacked\'"> It ends early');
    await dialog(page).getByRole('button', { name: 'Send' }).click();
    await page.waitForFunction(() => window.toasts.some(toast => toast.includes('The admin will look at it'))).then(() => check('a toast says it was sent', true), () => check('a toast says it was sent', false));
    await dialog(page).waitFor({ state: 'detached' });
    check('still on the movie', page.url().includes(ids['Winter Sun']), page.url());

    for (const type of ['Series', 'Season', 'Episode']) {
        await openItem(page, ids[type]);
        await appears(`button on a ${type}`, flag);
        check('only one', await flag.count() === 1);
        await report('Sound');
        await dialog(page).waitFor({ state: 'detached' });
    }

    await openRequests(page);
    await appears('my reports', page.locator('.hopparrReportsTitle').getByText('My reports'));
    const titles = await page.locator('.hopparrReportsTitle ~ div .hopparrRowTitle').allInnerTexts();
    check('newest first, with their numbers', /^Long Night · S01E02 · Episode 2\|Long Night · S01\|Long Night( \(\d+\))?\|Winter Sun .*\(2017\)$/.test(titles.join('|')), titles.join('|'));
    await appears('status', row(page, 'Winter Sun').getByText('Waiting for the admin'));
    await appears('the message as text', row(page, 'Winter Sun').getByText('It ends early'));
    check('nothing in it ran', !(await page.title()).includes('hacked') && await row(page, 'Winter Sun').locator('img[src="x"]').count() === 0);
    await page.waitForTimeout(1000);
    await shot(page, 'desktop-reports-en');

    const headers = { 'X-Hopparr-Secret': 'stub-secret', 'X-Hopparr-Admin': 'true', 'X-Hopparr-User': ids.Series };
    const { reports } = await (await page.request.get('http://127.0.0.1:8080/api/admin/reports?closed=0', { headers })).json();
    const close = (kind, action) => page.request.post(`http://127.0.0.1:8080/api/admin/reports/${reports.find(r => r.report.item.kind === kind).report.id}/${action}`, { headers });
    const movie = reports.find(r => r.report.item.kind === 'Movie').report.item;
    check('the plugin fills in the movie', movie.title.startsWith('Winter Sun') && movie.year === 2017 && movie.tmdbId === 1, JSON.stringify(movie));
    await close('Movie', 'resolve');
    await close('Series', 'ignore');
    await openItem(page, ids['Winter Sun']);
    await openRequests(page);
    await appears('resolved', row(page, 'Winter Sun').getByText('Resolved'));
    await appears('ignored', page.locator('.hopparrRow').getByText('Closed without a change'));
    await row(page, 'Winter Sun').click();
    await page.waitForURL(url => url.href.replaceAll('-', '').includes(ids['Winter Sun'])).then(() => check('a report leads to its movie', true));

    // What the plugin itself refuses.
    const refused = await page.evaluate(async itemId => {
        const headers = { 'Content-Type': 'application/json' };
        ApiClient.setRequestHeaders(headers);
        const send = async body => (await fetch(ApiClient.getUrl('Hopparr/Reports'), { method: 'POST', headers, body: JSON.stringify(body) })).status;
        const { Items } = await ApiClient.getUserViews({}, ApiClient.getCurrentUserId());
        return [await send({ itemId: '00000000-0000-0000-0000-000000000001', problem: 'Audio' }), await send({ itemId: Items[0].Id, problem: 'Audio' }), await send({ itemId, problem: 'Other' })].join();
    }, ids['Winter Sun']);
    check('refuses unknown items, folders and an empty message', refused === '404,404,400', refused);
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

async function reportingPhone() {
    const page = await login('anna', 'hu-HU', PHONE);
    await openItem(page, (await itemIds(page))['Winter Sun']);
    await page.locator('#itemDetailPage:not(.hide) .hopparrReport').tap();
    await dialog(page).getByLabel('Mivel van baj?').selectOption({ label: 'Felirat' });
    await dialog(page).getByLabel('Részletek').fill('Két másodperccel késik.');
    await shot(page, 'phone-report-dialog-hu');
    await dialog(page).getByRole('button', { name: 'Küldés' }).tap();
    await dialog(page).waitFor({ state: 'detached' });
    await shot(page, 'phone-report-button-hu');
    await openRequests(page);
    await appears('hu: my reports', row(page, 'Winter Sun').getByText('Felirat · Két másodperccel késik.'));
    await appears('hu: status', row(page, 'Winter Sun').getByText('Az adminra vár'));
    check('fits the screen', await page.evaluate(() => document.documentElement.scrollWidth) <= 390);
    await shot(page, 'phone-reports-hu');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

const scenarios = { reporting, reportingPhone, watching, watchingPhone, twoPeople, languageSetting, lightTheme, desktopEnglish, phoneHungarian, legacyLayout, containerDown };
await scenarios[process.argv[2]]();
await finish();
