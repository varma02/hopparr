// Drives the test server from dev/test-server.sh in a real browser and saves screenshots to dev/screenshots.
// Run one scenario at a time from the project folder, desktopEnglish first and on a freshly started stub:
//   podman run --rm --pod hopparr-plugin-test --security-opt label=disable -v "$PWD/dev/.run/node:/n" -v "$PWD/dev:/d" \
//     mcr.microsoft.com/playwright:v1.66.1-noble node /d/browser-check.mjs desktopEnglish
import { api, appears, BASE, check, DESKTOP, finish, login, noErrors, PHONE, recordToasts, shot } from './browser.mjs';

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
    await appears('says that it is still looking', page.locator('.hopparrSearch').getByText('Looking for more…'));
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
    noErrors(page);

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
    noErrors(page);
}

const notice = page => page.locator('#itemDetailPage:not(.hide) .hopparrNotice');
const stub = (page, path) => page.request.post(`http://127.0.0.1:8080/stub/${path}`);

const itemIds = page => page.evaluate(async () => {
    const { Items } = await ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Movie' });
    return Object.fromEntries(Items.map(item => [item.Name.split(' (')[0], item.Id]));
});

/** Shows, seasons and episodes of the library, such as "The Night Ferry", "The Night Ferry S2" and "The Night Ferry 2x1". */
const showIds = page => page.evaluate(async () => {
    const { Items } = await ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Series,Season,Episode' });
    const number = { Series: () => '', Season: item => ` S${item.IndexNumber}`, Episode: item => ` ${item.ParentIndexNumber}x${item.IndexNumber}` };
    return Object.fromEntries(Items.map(item => [(item.SeriesName ?? item.Name).split(' (')[0] + number[item.Type](item), item.Id]));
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
    noErrors(page);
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
    noErrors(page);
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
    await appears('legacy: the answer', page.locator('.hopparrLists').getByText('You haven\'t requested anything yet.'));
    const [box, list] = [await boxOf(page.locator('.hopparrQuota .paperList')), await boxOf(page.locator('.hopparrLists'))];
    check('legacy: the box is beside it', box.left >= list.right && Math.abs(box.top - list.top) < 20, JSON.stringify([box, list]));
    await shot(page, 'desktop-legacy-requests');
    noErrors(page);
}

async function containerDown() {
    const page = await login('anna', 'hu-HU', PHONE);
    await search(page, 'winter');
    await appears('library results still shown', libraryResults(page).locator('.card'));
    await appears('one quiet line', page.getByText('A Hopparr most nem elérhető'));
    await shot(page, 'phone-down-hu');
    await openRequests(page);
    await appears('requests page says so too', page.locator('.hopparrRequests').getByText('A Hopparr most nem elérhető'));
    noErrors(page);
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
    noErrors(page);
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
    const ids = { ...await itemIds(page), ...await showIds(page) };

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

    for (const type of ['Long Night', 'Long Night S1', 'Long Night 1x2']) {
        await openItem(page, ids[type]);
        await appears(`button on ${type}`, flag);
        check('only one', await flag.count() === 1);
        await report('Sound');
        await dialog(page).waitFor({ state: 'detached' });
    }

    await openRequests(page);
    await appears('my reports', page.locator('.hopparrReportsTitle').getByText('My reports'));
    const titles = await page.locator('.hopparrReportsTitle ~ div .hopparrRowTitle').allInnerTexts();
    // Without metadata Jellyfin calls the episode one or the other.
    check('newest first, with their numbers', /^Long Night · S01E02 · (Episode 2|Long Night S01E02)\|Long Night · S01\|Long Night( \(\d+\))?\|Winter Sun .*\(2017\)$/.test(titles.join('|')), titles.join('|'));
    await appears('status', row(page, 'Winter Sun').getByText('Waiting for the admin'));
    await appears('the message as text', row(page, 'Winter Sun').getByText('It ends early'));
    check('nothing in it ran', !(await page.title()).includes('hacked') && await row(page, 'Winter Sun').locator('img[src="x"]').count() === 0);
    await page.waitForTimeout(1000);
    await shot(page, 'desktop-reports-en');

    const headers = { 'X-Hopparr-Secret': 'stub-secret', 'X-Hopparr-Admin': 'true', 'X-Hopparr-User': ids['Long Night'] };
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
    noErrors(page);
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
    noErrors(page);
}

const season = (page, name) => dialog(page).locator('.hopparrSeason', { has: page.getByText(name, { exact: true }) });
const states = async page => (await dialog(page).locator('.hopparrSeasonState').allInnerTexts()).slice(1).join('|');
const toasts = page => page.evaluate(() => window.toasts);

async function openShow(page, query, title) {
    await search(page, query);
    await openDialog(page, title);
    await dialog(page).locator('.hopparrSeasons').waitFor();
}

async function requestSeasons(page, ...names) {
    for (const name of names) await season(page, name).click();
    await dialog(page).locator('.hopparrSeasonsAction .button-submit').click();
    await dialog(page).locator('.hopparrSpinner').waitFor();
    await dialog(page).locator('.hopparrSpinner').waitFor({ state: 'detached' });
}

/** Search, dialog, requests and toasts of series. Needs a freshly started stub. */
async function series() {
    const page = await login('anna', 'en-US', DESKTOP);
    const kinds = () => page.locator('.hopparrKind').allInnerTexts();
    /** What is still being searched says so under its own heading. */
    const looking = () => page.locator('.hopparrSearch > div', { has: page.locator('.hopparrSearching') }).locator('.hopparrKind').allInnerTexts().then(names => names.join());
    const isOnScreen = locator => locator.evaluate(node => { const box = node.getBoundingClientRect(); return box.top >= 0 && box.bottom <= innerHeight; });

    // Movies and series are searched at the same time, and neither waits for the other.
    let answerMovies;
    const isRead = new Promise(resolve => { answerMovies = resolve; });
    // The stand-in finds movies so fast that this could be over before it is looked at.
    await page.route('**/Hopparr/Search?*', route => isRead.then(() => route.continue()), { times: 1 });
    await search(page, 'river late');
    await page.locator('.hopparrSearching').first().waitFor();
    check('both are looked for at first', await looking() === 'Movies,Shows', await looking());
    answerMovies();
    await appears('movies are there', card(page, 'Slow River'));
    check('while series are looked for', await looking() === 'Shows', await looking());
    await appears('then the series', card(page, 'Riverside Stories'));
    check('and it looks no more', await looking() === '' && (await kinds()).join() === 'Movies,Shows', (await kinds()).join());
    await search(page, 'river slow');
    await page.locator('.hopparrSearching').first().waitFor();
    await appears('series are there', card(page, 'Riverside Stories'));
    check('while movies are looked for', await looking() === 'Movies' && (await kinds()).join() === 'Movies,Shows', await looking());
    await card(page, 'Riverside Stories').scrollIntoViewIfNeeded();
    check('which is on the screen together with the series', await isOnScreen(page.locator('.hopparrSearching')));
    await shot(page, 'desktop-series-first-en');
    await card(page, 'Slow River').waitFor();
    check('movies above series', (await kinds()).join() === 'Movies,Shows');
    // Whoever has scrolled to the series keeps them in view when the movies arrive above them.
    await page.setViewportSize({ width: 1360, height: 450 });
    await search(page, 'river  slow');
    await page.locator('.hopparrSearching').first().waitFor();
    await card(page, 'Riverside Stories').waitFor();
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
    await page.waitForTimeout(300);
    const top = () => card(page, 'Riverside Stories').evaluate(node => Math.round(node.getBoundingClientRect().top));
    const before = await top();
    check('scrolled to the series', await page.evaluate(() => window.scrollY > 0) && await looking() === 'Movies', await looking());
    await card(page, 'Slow River').waitFor();
    check('late movies don\'t push the series away', Math.abs(await top() - before) < 3, `${before} ${await top()}`);
    await page.setViewportSize(DESKTOP.viewport);
    await search(page, 'harbor slow');
    await card(page, 'Slow River').waitFor({ state: 'detached' });
    await page.waitForFunction(() => document.querySelectorAll('.hopparrKind').length === 1);
    check('a kind without results disappears with its heading', await looking() === 'Movies', await looking());
    await card(page, 'Winter Harbor').waitFor();
    check('and stays away', (await kinds()).join() === 'Movies', (await kinds()).join());
    await search(page, 'nothing like it');
    await card(page, 'Winter Harbor').waitFor({ state: 'detached' });
    await page.waitForFunction(() => document.querySelectorAll('.hopparrKind').length === 0);
    check('no heading when there is nothing', !await page.getByText('Not in the library yet').isVisible());
    await page.evaluate(() => { location.hash = '#/search?collectionType=tvshows&query=river'; });
    await page.waitForFunction(() => document.querySelectorAll('.hopparrKind').length === 1 && !document.querySelector('.hopparrLoading'));
    check('only series in the search for shows', (await kinds()).join() === 'Shows');
    await page.evaluate(() => { location.hash = '#/home'; });
    await page.waitForTimeout(1000);
    await search(page, 'broken');
    await appears('says when one of the two failed', page.getByText('Some results could not be loaded'));
    check('without a heading', !await page.getByText('Not in the library yet').isVisible());

    // The card, and the choice of seasons.
    await search(page, 's');
    const skies = card(page, 'Strange Skies');
    await skies.waitFor();
    await skies.scrollIntoViewIfNeeded();
    await skies.locator('.cardText-first').hover();
    await page.waitForTimeout(400);
    check('a line for one that is partly in the library', await card(page, 'The Night Ferry').getByText('Partly in the library').count() === 1 && await skies.locator('.hopparrStatus:empty').count() === 1);
    check('a TV without a poster', await card(page, 'Nameless Station').locator('.cardImageIcon.tv').count() === 1);
    await shot(page, 'desktop-series-search-en');
    await skies.getByRole('button', { name: 'Request' }).click();
    await appears('the button opens the dialog', dialog(page).getByText('A radio astronomer'));
    const address = name => dialog(page).getByRole('link', { name, exact: true }).getAttribute('href');
    check('links to IMDb and TVDB', await address('IMDb') === 'https://www.imdb.com/title/tt0000102/' && await address('TVDB') === 'https://thetvdb.com/dereferrer/series/102');
    check('credit for TVDB', await address('Metadata provided by TheTVDB') === 'https://thetvdb.com');
    check('state of each season', /^8 episodes\|4 of 10 aired\|Airs from \w+ \d+, \d{4}\|Not aired yet$/.test(await states(page)), await states(page));
    const boxes = dialog(page).getByRole('checkbox');
    check('a box for the two that can be requested, and for all', await boxes.count() === 3);
    const send = dialog(page).locator('.hopparrSeasonsAction .button-submit');
    check('nothing to send yet', await send.isDisabled() && await send.innerText() === 'Request');
    await season(page, 'All seasons').click();
    check('all of them', await boxes.evaluateAll(all => all.every(box => box.checked)) && await send.innerText() === 'Request 2 seasons');
    await season(page, 'Season 1').click();
    check('all but one', await boxes.first().evaluate(box => box.indeterminate && !box.checked) && await send.innerText() === 'Request 1 season');
    await season(page, 'Season 3').click({ force: true });
    check('a season without a box can\'t be chosen', await send.innerText() === 'Request 1 season');
    await page.waitForTimeout(5500);
    check('polling keeps the choice', await season(page, 'Season 2').getByRole('checkbox').isChecked());
    await shot(page, 'desktop-series-dialog-en');
    await season(page, 'Season 1').click();
    await send.click();
    await appears('spinner while searching', dialog(page).locator('.hopparrSpinner'), 1000);
    check('nothing can be changed meanwhile', await boxes.evaluateAll(all => all.every(box => box.disabled)));
    await shot(page, 'desktop-series-sending-en');
    await dialog(page).locator('.hopparrSpinner').waitFor({ state: 'detached' });
    check('each season\'s result in its row', /^Downloading · \d+%\|Downloading · \d+%\|Airs/.test(await states(page)), await states(page));
    check('nothing left to request', await boxes.count() === 0 && !await send.isVisible());
    await shot(page, 'desktop-series-requested-en');
    await appears('one follows until it is complete', season(page, 'Season 1').getByText('In the library'), 25000);
    await appears('the other until the next episode', season(page, 'Season 2').getByText('Up to date'), 10000);
    await dialog(page).getByRole('button', { name: 'Go to the show' }).click();
    await page.waitForURL(/#\/details\?id=/);
    await appears('the way to the series, found by its TVDB ID', page.locator('#itemDetailPage:not(.hide)').getByText('Strange Skies').first());
    const first = 'Strange Skies · Season 1 is ready to watch!,Strange Skies · Season 2: 4 new episodes';
    check('a toast for the season, and one for the batch of episodes', (await toasts(page)).sort().join() === first, (await toasts(page)).join());

    noErrors(page);
}

/** The list of requests, and the toasts while a season airs. Needs a freshly started stub. */
async function seriesAiring() {
    const page = await login('anna', 'en-US', DESKTOP);
    await openShow(page, 'skies', 'Strange Skies');
    await requestSeasons(page, 'Season 2');
    await appears('up to date', season(page, 'Season 2').getByText('Up to date'), 25000);
    await closeDialog(page);
    await openShow(page, 'keepers', 'The Lighthouse Keepers');
    check('one episode', (await states(page)).endsWith('|1 episode'), await states(page));
    await requestSeasons(page, 'Season 2');
    await appears('a long search goes on', season(page, 'Season 2').getByText(/Requested|Logged/));
    await appears('not found yet', season(page, 'Season 2').getByText('Logged, this may take longer'), 15000);
    await closeDialog(page);
    await search(page, 'harbor');
    await openDialog(page, 'Winter Harbor');
    await dialog(page).getByRole('button', { name: 'Request' }).click();
    await dialog(page).locator('.hopparrSpinner').waitFor({ state: 'detached' });
    await closeDialog(page);
    await openRequests(page);
    await row(page, 'Winter Harbor').waitFor();
    const titles = await page.locator('.hopparrRowTitle').allInnerTexts();
    check('movies and seasons in one list, newest first', /^Winter Harbor \(2021\)\|The Lighthouse Keepers · Season 2\|Strange Skies · Season 2$/.test(titles.join('|')), titles.join('|'));
    await appears('how many episodes, and the next one', row(page, 'Strange Skies · Season 2').getByText(/^4 of 10 episodes · next on \w+day, \w+ \d+$/));
    check('no bar when nothing downloads', await page.locator('.hopparrRow .itemProgressBar').count() === 0);
    await row(page, 'Keepers').click();
    await appears('nothing of it is there: the dialog', season(page, 'Season 2').getByText('Logged, this may take longer'));
    check('without a way to it', !await dialog(page).getByRole('button', { name: 'Go to the show' }).isVisible());
    await closeDialog(page);

    // The other episodes arrive.
    const revisit = async () => {
        await page.reload();
        await page.waitForFunction(() => window.ApiClient);
        await recordToasts(page);
        await page.waitForTimeout(6500);
    };
    await revisit();
    check('no toast for what is known', (await toasts(page)).length === 0, (await toasts(page)).join());
    await stub(page, 'series/102/2/arrive');
    await revisit();
    check('one for the next episode', (await toasts(page)).join() === 'Strange Skies · Season 2: 1 new episode', (await toasts(page)).join());
    await appears('it is counted', row(page, 'Strange Skies · Season 2').getByText('5 of 10 episodes'));
    for (let episode = 6; episode <= 10; episode++) await stub(page, 'series/102/2/arrive');
    await revisit();
    check('one for the complete season', (await toasts(page)).join() === 'Strange Skies · Season 2 is ready to watch!', (await toasts(page)).join());
    await stub(page, 'series/102/2/Downloading');
    await revisit();
    await appears('a bar while something downloads', row(page, 'Strange Skies · Season 2').locator('.itemProgressBar'));
    await page.mouse.move(0, 0);
    await shot(page, 'desktop-series-requests-en');
    await row(page, 'Strange Skies').click();
    await page.waitForURL(/#\/details\?id=/, { timeout: 8000 }).then(() => check('its row opens the series', true), () => check('its row opens the series', false, page.url()));
    noErrors(page);
}

/** Seasons that others requested or that can't be requested, and episodes that still download. Needs a freshly started stub. */
async function seriesOthers() {
    const page = await login('anna', 'en-US', DESKTOP);
    await openShow(page, 'river', 'Riverside Stories');
    await appears('denied: why, as text', season(page, 'Season 1').getByText('It is on another service, <b>sorry</b>.'));
    await appears('and until when', season(page, 'Season 1').getByText(/^Can be requested again from \w+ \d+, \d{4}$/));
    await appears('somebody else\'s', season(page, 'Season 2').getByText('Waiting for approval'));
    check('that can be joined, not the denied one', await season(page, 'Season 2').getByRole('checkbox').count() === 1 && await season(page, 'Season 1').getByRole('checkbox').count() === 0);
    await requestSeasons(page, 'Season 2', 'Season 3');
    check('joined', await season(page, 'Season 2').getByRole('checkbox').count() === 0);
    await appears('one\'s own waits too', season(page, 'Season 3').getByText('Waiting for approval'));
    await shot(page, 'desktop-series-waiting-en');
    await stub(page, 'series/105/2/Searching');
    await appears('approved', season(page, 'Season 2').getByText('Requested'), 70000);
    await appears('denied', season(page, 'Season 3').getByText('Request denied'));
    await closeDialog(page);
    await openRequests(page);
    await appears('my requests: denied, and why', row(page, 'Riverside Stories · Season 3').getByText('It is on another service, <b>sorry</b>.'));
    check('one\'s own and the joined one', await page.locator('.hopparrRow').count() === 2);

    await openShow(page, 'forbidden', 'Forbidden Stories');
    await requestSeasons(page, 'All seasons');
    await appears('a refusal says why', dialog(page).getByText('You can\'t request shows'));
    check('instead of the button', !await dialog(page).getByRole('button', { name: 'Request' }).isVisible());
    check('and nothing was requested', await states(page) === '6 episodes|6 episodes', await states(page));
    await shot(page, 'desktop-series-refused-en');
    await season(page, 'Season 2').click();
    check('until another one is chosen', await dialog(page).getByRole('button', { name: 'Request 1 season' }).isVisible() && !await dialog(page).getByText('You can\'t request shows').isVisible());
    await closeDialog(page);

    // Partly in the library, and an episode that can be watched while it downloads.
    await openShow(page, 'ferry', 'The Night Ferry');
    check('what is there', /^In the library\|Downloading · \d+%\|3 of 8 in the library$/.test(await states(page)), await states(page));
    await shot(page, 'desktop-series-partly-en');
    await dialog(page).getByRole('button', { name: 'Go to the show' }).click();
    await page.waitForURL(/#\/details\?id=/);
    await appears('the way to the series, found by its IMDb ID', page.locator('#itemDetailPage:not(.hide)').getByText('The Night Ferry').first());
    const episodes = await showIds(page);
    await openItem(page, episodes['The Night Ferry 2x2']);
    await appears('notice on the episode\'s page', notice(page).getByText('Still downloading: 95%'));
    await appears('with the warning', notice(page).getByText('Better wait about 45 minutes'));
    await page.waitForTimeout(1000);
    await shot(page, 'desktop-series-notice-en');
    for (const other of ['The Night Ferry 2x1', 'The Night Ferry 1x2', 'Long Night 1x2']) {
        await openItem(page, episodes[other]);
        await page.waitForTimeout(1500);
        check(`none for ${other}`, await notice(page).count() === 0);
    }
    await openItem(page, episodes['The Night Ferry 2x2']);
    await notice(page).waitFor();
    await stub(page, 'series/103/2/Ready');
    await notice(page).waitFor({ state: 'detached', timeout: 8000 }).then(() => check('gone when it is complete', true), () => check('gone when it is complete', false));
    noErrors(page);
}

const requestMore = page => page.locator('#itemDetailPage:not(.hide) .hopparrRequestMore');

/** More seasons of a show, from its own page. Needs a freshly started stub. */
async function requestingMore() {
    const page = await login('anna', 'en-US', DESKTOP);
    const ids = await showIds(page);
    await openItem(page, ids['Strange Skies']);
    await appears('card on a show, found by its TVDB ID', requestMore(page).getByText('Request more'));
    // Jellyfin draws the seasons when it has them, and again after some changes.
    const seasons = page.locator('#itemDetailPage:not(.hide) #childrenContent .card[data-type="Season"]');
    await seasons.first().waitFor();
    const place = () => requestMore(page).evaluate(card => {
        const season = card.previousElementSibling, [own, other, ownName, otherName] = ['.cardScalable', '.textActionButton'].flatMap(part => [card, season].map(node => node.querySelector(part).getBoundingClientRect()));
        return { isAfterSeason: season.dataset.type === 'Season', isLast: !card.nextElementSibling, isAsLarge: Math.abs(own.width - other.width) < 1 && Math.abs(own.height - other.height) < 1, isLevel: Math.abs(own.top - other.top) < 1 && Math.abs(ownName.bottom - otherName.bottom) < 1 };
    });
    check('after the last season, and as large', Object.values(await place()).every(Boolean), JSON.stringify(await place()));
    await seasons.first().evaluate(season => { season.parentElement.innerHTML = season.outerHTML; });
    await page.waitForTimeout(200);
    check('also when they are drawn again', await requestMore(page).count() === 1 && Object.values(await place()).every(Boolean), JSON.stringify(await place()));
    await page.waitForTimeout(1000);
    await shot(page, 'desktop-request-more-en');
    const address = page.url();
    await requestMore(page).locator('.cardImageContainer').click();
    await appears('opens the dialog', season(page, 'Season 1'));
    check('without a way to where one is', !await dialog(page).getByRole('button', { name: 'Go to the show' }).isVisible());
    await shot(page, 'desktop-request-more-dialog-en');
    await requestSeasons(page, 'Season 1');
    await appears('a season is requested', season(page, 'Season 1').getByText('Downloading'));
    await closeDialog(page);
    check('still on the show', page.url() === address, page.url());
    await page.waitForTimeout(1000);
    check('with one card', await requestMore(page).count() === 1 && await requestMore(page).isVisible());

    await openItem(page, ids['The Night Ferry']);
    await appears('card on a show, found by its IMDb ID', requestMore(page));
    await requestMore(page).getByText('Request more').click();
    await appears('opens that show', dialog(page).getByRole('heading', { name: 'The Night Ferry' }));
    await closeDialog(page);
    // Jellyfin uses the same page again for these.
    for (const other of ['Long Night', 'The Night Ferry S2', 'The Night Ferry 2x1']) {
        await openItem(page, ids[other]);
        await page.waitForTimeout(1500);
        check(`none for ${other}`, await requestMore(page).count() === 0);
    }
    noErrors(page);
}

async function requestingMorePhone() {
    const page = await login('anna', 'hu-HU', PHONE);
    await openItem(page, (await showIds(page))['The Night Ferry']);
    await appears('hu: a button on phones', page.locator('#itemDetailPage:not(.hide) .sectionTitle > .hopparrRequestMore').getByText('Kérek még'));
    const place = await requestMore(page).evaluate(button => {
        const [own, title] = [button, button.parentElement.firstElementChild].map(node => node.getBoundingClientRect());
        return { title: button.parentElement.firstElementChild.innerText, right: innerWidth - own.right, left: title.left, offset: (own.top + own.bottom - title.top - title.bottom) / 2 };
    });
    check('at the right of the seasons\' title, as far from the edge as that', place.title === 'Évadok' && Math.abs(place.right - place.left) < 2 && Math.abs(place.offset) < 3, JSON.stringify(place));
    check('and no card', await requestMore(page).count() === 1);
    check('fits the screen', await page.evaluate(() => document.documentElement.scrollWidth) <= 390);
    await requestMore(page).scrollIntoViewIfNeeded();
    await page.waitForTimeout(1000);
    await shot(page, 'phone-request-more-hu');
    await requestMore(page).tap();
    await appears('hu: opens the dialog', season(page, '2. évad'));
    await closeDialog(page);
    noErrors(page);
}

/** On a phone, in Hungarian, with awkward texts. Needs a freshly started stub. */
async function seriesPhone() {
    const page = await login('anna', 'hu-HU', PHONE);
    const fits = () => page.evaluate(() => document.documentElement.scrollWidth <= 390 && [...document.querySelectorAll('.hopparrDialog')].every(d => d.scrollWidth <= d.clientWidth && d.getBoundingClientRect().bottom <= innerHeight));
    await openShow(page, 'csatorna', 'A <b>titkos</b> csatorna');
    check('HTML stays text', await page.title() !== 'hacked' && await dialog(page).locator('img[src="x"]').count() === 0);
    check('a single season: no "all"', !await season(page, 'Minden évad').isVisible());
    await closeDialog(page);

    await search(page, 'folyó slow');
    await card(page, 'Folyóparti történetek').waitFor();
    check('hu: movies are looked for, above the series', (await page.locator('.hopparrSearch > div').first().innerText()).replaceAll(/\s+/g, ' ').trim() === 'Filmek Továbbiak keresése…', await page.locator('.hopparrSearch > div').first().innerText());
    check('hu: which fits the screen', await fits());
    await shot(page, 'phone-search-series-first-hu');
    await card(page, 'Lassú folyó').waitFor();
    await shot(page, 'phone-search-both-hu');

    await openShow(page, 'krimisorozat', 'A rendkívül hosszú című, minden évadában új helyszínen játszódó tengerparti krimisorozat');
    check('a long list fits the screen', await fits());
    await shot(page, 'phone-series-long-hu');
    await season(page, '20. évad').tap();
    await season(page, '24. évad').tap();
    const [send, close] = [dialog(page).getByRole('button', { name: 'Kérek 2 évadot' }), dialog(page).locator('.hopparrDialogClose')];
    const inView = locator => locator.evaluate(node => { const box = node.getBoundingClientRect(); return box.top >= 0 && box.bottom <= innerHeight; });
    check('the button and the X stay in view', await inView(send) && await inView(close));
    // Whatever part of the dialog is on the screen, the strip with the X covers its whole width, so no box is cut by the X itself.
    const strip = await dialog(page).locator('.hopparrDialogTop').evaluate(top => {
        const [bar, button, all] = [top, top.firstElementChild, top.parentElement].map(node => node.getBoundingClientRect());
        const hit = document.elementFromPoint(bar.left + 10, bar.bottom - 2);
        return { isWide: Math.abs(bar.width - all.width) < 1, hasButton: button.bottom <= bar.bottom && button.top >= bar.top, isAtTop: Math.abs(bar.top - all.top) < 1,
            isOpaque: !/, 0(\.\d+)?\)$|transparent/.test(getComputedStyle(top).backgroundColor), isOver: top.contains(hit), scrolled: top.parentElement.scrollTop > 0 };
    });
    check('nothing scrolls under the X', Object.values(strip).every(Boolean), JSON.stringify(strip));
    await shot(page, 'phone-series-long-end-hu');
    await closeDialog(page);

    await openShow(page, 'égbolt', 'Különös égbolt');
    check('hu: states', /^8 rész\|10 részből 4 ment le\|Kezdés: \d{4}\. \S+ \d+\.\|Még nem kezdődött el$/.test(await states(page)), await states(page));
    await shot(page, 'phone-series-dialog-hu');
    await season(page, 'Minden évad').tap();
    await dialog(page).getByRole('button', { name: 'Kérek 2 évadot' }).tap();
    await appears('hu: result', season(page, '2. évad').getByText('Letöltődik'));
    await page.waitForTimeout(500);
    await shot(page, 'phone-series-requested-hu');
    await closeDialog(page);
    await openRequests(page);
    await appears('hu: the season\'s title', row(page, 'Különös égbolt · 2. évad').getByText('Letöltődik'));
    await appears('hu: episodes and the next one', row(page, 'Különös égbolt · 2. évad').getByText(/^(10 részből \d megvan · )?következő: \S+ \d+\., \S+$/));
    check('fits the screen', await fits());
    await shot(page, 'phone-series-requests-hu');
    await page.waitForFunction(() => window.toasts.length === 2, null, { timeout: 30000 });
    check('hu: toasts', (await toasts(page)).sort().join() === 'Különös égbolt · 1. évad megnézhető!,Különös égbolt · 2. évad: 4 új rész', (await toasts(page)).join());
    await appears('hu: up to date', row(page, 'Különös égbolt · 2. évad').getByText('Naprakész'));

    await page.evaluate(() => localStorage.setItem(`${ApiClient.getCurrentUserId()}-appTheme`, 'light'));
    await page.reload();
    await page.locator('.hopparrRow').first().waitFor();
    await openShow(page, 'folyóparti', 'Folyóparti történetek');
    await season(page, '4. évad').tap();
    await shot(page, 'phone-series-light-hu');
    noErrors(page);
}

/** Changes the limits of all users, as an admin would. */
const setLimits = (page, movies, series) => page.request.put('http://127.0.0.1:8080/api/admin/users/limits', {
    headers: { 'X-Hopparr-Secret': 'stub-secret', 'X-Hopparr-User': 'admin', 'X-Hopparr-Admin': 'true' },
    data: { movies: { global: movies, users: [] }, series: { global: series, users: [] } },
});
const send = (page, path, body) => page.evaluate(([path, body]) => ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl(path), data: JSON.stringify(body), contentType: 'application/json' }), [path, body]);
const words = async locator => (await locator.innerText()).replace(/\s+/g, ' ');
const boxOf = locator => locator.evaluate(node => { const { left, right, top, bottom, width } = node.getBoundingClientRect(); return { left, right, top, bottom, width }; });

/** How much one can still request, and lists that start with five. */
async function quota() {
    const page = await login('anna', 'en-US', DESKTOP);
    const [part, reminder] = [index => page.locator('.hopparrQuotaPart').nth(index), dialog(page).locator('.hopparrQuotaReminder')];
    await openRequests(page);
    await appears('the box', page.locator('.hopparrQuota .paperList'));
    check('without limits it says so', await words(part(0)) === 'Movies No limit' && await words(part(1)) === 'Shows No limit', `${await words(part(0))}, ${await words(part(1))}`);
    check('and has no bars', await page.locator('.hopparrQuota .itemProgressBar').count() === 0);
    await search(page, 'winterland');
    await openDialog(page, 'Winterland');
    check('nothing next to the button either', await reminder.innerText() === '');
    await closeDialog(page);

    // Six more, of both kinds together with the seeded ones.
    const found = JSON.parse((await api(page, 'Hopparr/Search?q=e&lang=en')).body).filter(movie => !movie.request);
    await Promise.all(found.slice(0, 6).map(movie => send(page, 'Hopparr/Requests', { tmdbId: movie.tmdbId }).catch(() => {})));
    const all = JSON.parse((await api(page, 'Hopparr/Requests?lang=en')).body).length + JSON.parse((await api(page, 'Hopparr/Series/Requests?lang=en')).body).length;
    const winterSun = (await itemIds(page))['Winter Sun'];
    for (let i = 1; i <= 7; i++) await send(page, 'Hopparr/Reports', { itemId: winterSun, problem: 'Other', message: `Number ${i}` });
    await setLimits(page, { count: all + 1, days: 7 }, { count: 3, days: 14 });
    await page.reload();
    await openRequests(page);
    const lists = page.locator('.hopparrLists .itemsContainer');
    const rows = index => lists.nth(index).locator('.hopparrRow');
    await rows(1).first().waitFor();
    check('there are enough to test it', all > 5, all);
    check('five requests and five reports', await rows(0).count() === 5 && await rows(1).count() === 5, `${await rows(0).count()}, ${await rows(1).count()}`);
    check('the newest reports', (await rows(1).first().innerText()).includes('Number 7') && (await rows(1).last().innerText()).includes('Number 3'));
    const more = page.getByRole('button', { name: 'Load more' });
    check('a button at the end of each', await more.count() === 2 && (await boxOf(more.first())).top > (await boxOf(rows(0).last())).bottom - 1);
    const [box, list] = [await boxOf(page.locator('.hopparrQuota .paperList')), await boxOf(lists.first())];
    check('the box is at the right, level with the list', box.left >= list.right && Math.abs(box.top - list.top) < 20, JSON.stringify([box, list]));
    await shot(page, 'desktop-quota-en');
    await more.last().click();
    check('more reports', await rows(1).count() === 7 && await more.count() === 1);
    check('the first new one has the focus', await rows(1).nth(5).evaluate(node => node === document.activeElement));
    await more.first().click();
    check('more requests', await rows(0).count() === Math.min(10, all), await rows(0).count());
    await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight));
    await page.waitForTimeout(300);
    const [scrolled, header] = [await boxOf(page.locator('.hopparrQuota .paperList')), await boxOf(page.locator('.MuiAppBar-root, .skinHeader').first())];
    check('it was scrolled', await page.evaluate(() => window.scrollY) > 150, await page.evaluate(() => window.scrollY));
    check('the box stays in view, below the header', scrolled.top >= header.bottom && scrolled.bottom <= 850, JSON.stringify([scrolled, header]));
    await shot(page, 'desktop-quota-scrolled-en');

    // Next to the button.
    const movies = await words(part(0)), left = Number(/^Movies (\d+) of/.exec(movies)?.[1]);
    check('what is left', /^Movies \d+ of \d+ movies left this week$/.test(movies) && left > 0, movies);
    check('other times are said in days', /^Shows \d of 3 seasons left in 14 days$/.test(await words(part(1))), await words(part(1)));
    await setLimits(page, { count: all, days: 7 }, { count: 3, days: 14 });
    await page.reload();
    await part(0).waitFor();
    const { title } = JSON.parse((await api(page, 'Hopparr/Search?q=e&lang=en')).body).find(movie => !movie.request);
    await search(page, title);
    await openDialog(page, title);
    await appears('in the dialog of a movie', reminder.getByText(/^Requests left: \d$/));
    const [button, note] = [await boxOf(dialog(page).getByRole('button', { name: 'Request', exact: true })), await boxOf(reminder)];
    check('beside the button', note.left >= button.right && note.top < button.bottom && note.bottom > button.top, JSON.stringify([button, note]));
    await shot(page, 'desktop-quota-dialog-en');
    await closeDialog(page);
    await openShow(page, 'riverside', 'Riverside Stories');
    await appears('and of a show', reminder.getByText(/^Requests left: \d$/));
    await shot(page, 'desktop-quota-seasons-en');
    await closeDialog(page);
    await setLimits(page, { count: 0, days: 7 }, { count: 0, days: 14 });
    await page.reload();
    await openShow(page, 'riverside', 'Riverside Stories');
    await appears('with nothing left', reminder.getByText('Requests left: 0', { exact: true }));
    await closeDialog(page);

    // The search shows no more than 16 of a kind.
    const many = JSON.parse((await api(page, 'Hopparr/Search?q=e&lang=en')).body).length;
    await search(page, 'e');
    const cards = page.locator('.hopparrSearch .itemsContainer').first().locator('.hopparrCard');
    // Those of the search before stay for a moment.
    await cards.nth(5).waitFor();
    check('at most 16 movies', await cards.count() === Math.min(16, many), `${await cards.count()} of ${many}`);
    noErrors(page);
}

/** Jellyfin would show all of up to 800 results at once. */
async function longSearch() {
    const page = await login('anna', 'en-US', DESKTOP);
    const asked = [];
    page.on('request', request => { if (/[?&]searchTerm=winter/i.test(request.url())) asked.push(new URL(request.url())); });
    await page.route(/\/Items\?.*limit=800/i, async route => {
        const response = await route.fetch();
        const answer = await response.json();
        const many = Type => Array.from({ length: 90 }, (_, i) => ({ ...answer.Items[0], Id: `${Type}${i}`.padEnd(32, '0'), Type, Name: `${Type} ${i}` }));
        await route.fulfill({ response, json: { ...answer, Items: [...many('Episode'), ...many('Movie'), ...many('Series')] } });
    });
    await search(page, 'winter');
    const row = title => page.locator('.searchResults .verticalSection').filter({ has: page.getByRole('heading', { name: title, exact: true }) }).locator('.card');
    await appears('Jellyfin\'s movies', row('Movies').first());
    for (const title of ['Movies', 'Shows', 'Episodes']) check(`20 of its ${title}`, await row(title).count() === 20, await row(title).count());
    check('the best ones, in their order', /Movie 0/.test(await row('Movies').first().innerText()) && /Movie 19/.test(await row('Movies').last().innerText()));
    check('as few of the smaller rows', asked.length > 1 && asked.every(url => ['20', '800'].includes(url.searchParams.get('limit') ?? url.searchParams.get('Limit'))), asked.map(url => url.pathname + url.searchParams.get('limit')).join());
    await appears('and ours below', page.locator('.hopparrSearch .card').first());
    noErrors(page);
}

async function quotaPhone() {
    const page = await login('anna', 'hu-HU', PHONE);
    await setLimits(page, { count: 9, days: 7 }, { count: 0, days: 30 });
    await openRequests(page);
    const box = page.locator('.hopparrQuota .paperList');
    await appears('hu: the box', box.getByText(/^A heti 9 filmből még \d maradt$/));
    await appears('hu: in days', box.getByText('A 30 napra járó 0 évadból még 0 maradt'));
    const [quota, title, list] = [await boxOf(box), await boxOf(page.locator('.hopparrRequests > h1')), await boxOf(page.locator('.hopparrLists'))];
    check('between the title and the list', quota.top >= title.bottom && quota.bottom <= list.top, JSON.stringify([title, quota, list]));
    check('fits the screen', await page.evaluate(() => document.documentElement.scrollWidth) <= 390);
    await shot(page, 'phone-quota-hu');
    await openShow(page, 'folyóparti', 'Folyóparti történetek');
    await appears('hu: next to the button', dialog(page).locator('.hopparrQuotaReminder').getByText('Hátralévő kérések: 0', { exact: true }));
    await shot(page, 'phone-quota-dialog-hu');
    await closeDialog(page);
    noErrors(page);
}

const scenarios = { longSearch, quota, quotaPhone, series, seriesAiring, seriesOthers, seriesPhone, requestingMore, requestingMorePhone, reporting, reportingPhone, watching, watchingPhone, twoPeople, languageSetting, lightTheme, desktopEnglish, phoneHungarian, legacyLayout, containerDown };
await scenarios[process.argv[2]]();
await finish();
