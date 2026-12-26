// The scenarios of browser-check.mjs about what is trending on the home screen.
import { api, appears, check, DESKTOP, login, noErrors, PHONE, shot } from './browser.mjs';

const rows = page => page.locator('.hopparrTrending > .verticalSection:not(.hopparrReserved)');
const card = (page, title) => rows(page).locator('.card', { has: page.getByText(title, { exact: true }) });
const dialog = page => page.locator('.hopparrDialog');
const stub = (page, path) => page.request.post(`http://127.0.0.1:8080/stub/${path}`);
const go = (page, address) => page.evaluate(address => { location.hash = address; }, address);

async function closeDialog(page) {
    await dialog(page).locator('.hopparrDialogClose').click();
    await dialog(page).waitFor({ state: 'detached' });
}

/** Whatever is on the home screen, from the top down. */
const headings = page => page.locator('#homeTab h2.sectionTitle:visible').allInnerTexts();

/** With an episode seen, the test server's library has something for "Next Up". */
const setPlayed = (page, isPlayed) => page.evaluate(async isPlayed => {
    const userId = ApiClient.getCurrentUserId();
    const { Items } = await ApiClient.getItems(userId, { Recursive: true, IncludeItemTypes: 'Episode' });
    const { Id } = Items.find(item => item.SeriesName.startsWith('The Night Ferry') && item.ParentIndexNumber === 1 && item.IndexNumber === 1);
    await (isPlayed ? ApiClient.markPlayed(userId, Id, new Date()) : ApiClient.markUnplayed(userId, Id));
}, isPlayed);

/**
 * Sets which section has which place, as the user's settings do; without any, Jellyfin's own order.
 * @returns The home screen of another browser, because the web client remembers the settings for a while, too.
 */
async function arrange(page, ...sections) {
    await page.evaluate(async sections => {
        const userId = ApiClient.getCurrentUserId();
        const preferences = await ApiClient.getDisplayPreferences('usersettings', userId, 'emby');
        for (let i = 0; i < 10; i++) preferences.CustomPrefs[`homesection${i}`] = sections.length ? sections[i] ?? 'none' : null;
        await ApiClient.updateDisplayPreferences('usersettings', preferences, userId, 'emby');
    }, sections);
    const arranged = await login('anna', 'en-US', DESKTOP);
    await rows(arranged).first().waitFor();
    await arranged.waitForTimeout(1500);
    return arranged.locator('.hopparrTrending');
}

/** What the rows come right after: Jellyfin's section with this number. */
const placeOf = trending => trending.evaluate(node => /\bsection\d/.exec(node.previousElementSibling?.className)?.[0]);

/** Needs a freshly started stub. */
export async function trending() {
    // Jellyfin's web client remembers what is next up for a while, also after a reload, but not in another browser.
    const other = await login('anna', 'en-US', DESKTOP);
    await setPlayed(other, true);
    await arrange(other); // A run that was interrupted may have left another order.
    const page = await login('anna', 'en-US', DESKTOP);
    await appears('en: both rows', rows(page).nth(1));
    await page.getByText('Recently Added in Movies').waitFor();
    await page.getByText('Next Up').waitFor();
    const order = 'My Media,Next Up,Trending movies this week,Trending shows this week,Recently Added in Movies,Recently Added in Shows';
    check('between "Next Up" and what was added', (await headings(page)).join() === order, (await headings(page)).join());
    const size = selector => page.locator(selector).first().evaluate(node => [node.offsetWidth, node.querySelector('.cardScalable').offsetHeight].join());
    check('as large as Jellyfin\'s own cards', await size('.hopparrTrending .card') === await size('.section6 .card'), `${await size('.hopparrTrending .card')} ${await size('.section6 .card')}`);
    await shot(page, 'desktop-trending-en');

    check('marks what is in the library', await card(page, 'The Lost Winter').locator('.cardIndicators').count() === 1 && await card(page, 'The Lost Winter').getByText('In the library').count() === 1);
    check('and only that', await card(page, 'Winter Harbor').locator('.cardIndicators').count() === 0 && await card(page, 'Winter Harbor').getByText('2021').isVisible());
    check('says what became of a request', await card(page, 'Slow River').getByText(/^Downloading · /).isVisible() && !await card(page, 'Slow River').getByText('2017').isVisible());
    const heights = await rows(page).first().locator('.card').evaluateAll(cards => [...new Set(cards.map(card => card.offsetHeight))]);
    check('all are equally high', heights.length === 1, heights.join());

    // Scrolling sideways, with Jellyfin's own buttons.
    const first = await rows(page).first().locator('.card').first().boundingBox();
    check('one pair of buttons', await rows(page).first().locator('.emby-scrollbuttons').count() === 1);
    await rows(page).first().locator('.emby-scrollbuttons-button').last().click();
    await page.waitForTimeout(800);
    check('they scroll the row', (await rows(page).first().locator('.card').first().boundingBox()).x < first.x - 200);
    await rows(page).first().locator('.emby-scrollbuttons-button').first().click();
    await page.waitForTimeout(800);

    // What is missing opens the dialog.
    const shownCard = await card(page, 'Winter Harbor').elementHandle();
    await card(page, 'Winter Harbor').hover();
    await card(page, 'Winter Harbor').getByRole('button', { name: 'Request' }).click();
    await appears('a missing movie opens the dialog', dialog(page).getByText('A lighthouse keeper'));
    await dialog(page).getByRole('button', { name: 'Request' }).click();
    await appears('where it can be requested', dialog(page).getByText('Logged, this may take longer'));
    await closeDialog(page);
    await appears('the card behind it follows', card(page, 'Winter Harbor').getByText('Logged, this may take longer'));
    check('which has stayed', await shownCard.evaluate(node => node.isConnected));
    await card(page, 'The Lighthouse Keepers').locator('.hopparrCardPoster').focus();
    await page.keyboard.press('Enter');
    await appears('a missing series does too, with the keyboard', dialog(page).getByText('Season 5'));
    await closeDialog(page);

    // What is in the library opens as Jellyfin opens it.
    await card(page, 'The Lost Winter').locator('.hopparrCardPoster').click();
    await page.waitForURL(/#\/details\?id=/);
    await appears('one in the library opens its page', page.locator('#itemDetailPage').getByText('Winter Sun').first());
    await page.goBack();
    await appears('back at the home screen', rows(page).nth(1));
    await page.getByText('Recently Added in Movies').waitFor();
    check('the rows are there once, in their place', (await headings(page)).join() === order, (await headings(page)).join());
    await card(page, 'The Night Ferry').locator('.hopparrCardPoster').click();
    await page.waitForURL(/#\/details\?id=/);
    await appears('and a series', page.locator('#itemDetailPage').getByText('The Night Ferry').first());
    await page.goBack();
    await rows(page).nth(1).waitFor();
    for (const [title, text] of [['Old Summer', 'Added to the library a moment ago.'], ['The Old Mill', 'Season 2']]) {
        await card(page, title).locator('.hopparrCardPoster').click();
        await appears(`${title}, which this user can't see, opens the dialog`, dialog(page).getByText(text));
        await closeDialog(page);
    }

    // Leaving and coming back, in every way.
    for (const address of ['#/home?tab=1', '#/home', '#/search', '#/home', '#/hopparr', '#/home']) {
        await go(page, address);
        await page.waitForTimeout(700);
    }
    await rows(page).nth(1).waitFor();
    await page.waitForTimeout(1000);
    check('after leaving and returning: still once', (await headings(page)).join() === order, (await headings(page)).join());
    check('on one home screen', await page.locator('.hopparrTrending').count() === 1);

    // The place is kept free until the answer is there.
    await go(page, '#/search');
    await page.locator('#searchPage').waitFor();
    let release;
    const held = new Promise(resolve => { release = resolve; });
    await page.route('**/Hopparr/Movies/Trending*', async route => { await held; await route.continue(); });
    await go(page, '#/home');
    const added = page.getByText('Recently Added in Movies');
    await added.waitFor();
    await page.waitForTimeout(1500);
    const before = (await added.boundingBox()).y;
    check('nothing of ours is seen while it waits', !(await headings(page)).join().includes('Trending'), (await headings(page)).join());
    release();
    await rows(page).nth(1).waitFor();
    await page.waitForTimeout(500);
    const moved = Math.abs((await added.boundingBox()).y - before);
    check('nothing moves when the rows come', moved < 2, moved);
    await page.unroute('**/Hopparr/Movies/Trending*');

    // The sections as a user can arrange them.
    let place = await placeOf(await arrange(page, 'nextup', 'latestmedia', 'resume'));
    check('after "Next Up", wherever it is', place === 'section0', place);
    place = await placeOf(await arrange(page, 'smalllibrarytiles', 'resume', 'resumeaudio', 'latestmedia'));
    check('without it after the last "Continue"', place === 'section2', place);
    const alone = await arrange(page, 'smalllibrarytiles', 'latestmedia');
    check('else at the top', await alone.evaluate(node => node === node.parentElement.firstElementChild));
    await arrange(page);

    // Without an answer.
    await stub(page, 'trending/503');
    for (const time of ['at first', 'and later']) {
        await page.reload();
        await page.getByText('Recently Added in Movies').waitFor();
        await page.waitForTimeout(1500);
        check(`nothing is shown when it fails, ${time}`, await page.locator('.hopparrTrending > *').count() === 0);
        check('and the rest is', (await headings(page)).join() === 'My Media,Next Up,Recently Added in Movies,Recently Added in Shows', (await headings(page)).join());
    }
    await stub(page, 'trending/404');
    check('an older container is such a failure', (await api(page, 'Hopparr/Movies/Trending?lang=en')).status === 404);
    await stub(page, 'trending/200');
    await setPlayed(page, false);
    noErrors(page);
}

export async function trendingPhone() {
    const page = await login('admin', 'hu-HU', PHONE);
    await appears('hu: movies', rows(page).getByText('A hét felkapott filmjei'));
    await appears('hu: series', rows(page).getByText('A hét felkapott sorozatai'));
    check('HTML in data stays text', await card(page, 'A tél <b>királynője</b>').count() === 1);
    check('fits the screen', await page.evaluate(() => document.documentElement.scrollWidth) <= 390);
    await rows(page).first().scrollIntoViewIfNeeded();
    await shot(page, 'phone-trending-hu');
    await card(page, 'A világítótorony őrei').locator('.hopparrCardPoster').tap();
    await appears('hu: a missing one opens the dialog', dialog(page).getByText('Öt évtized egy világítótoronyban'));
    await closeDialog(page);
    await card(page, 'Az elveszett tél').locator('.hopparrCardPoster').tap();
    await page.waitForURL(/#\/details\?id=/);
    await appears('hu: one in the library opens its page', page.locator('#itemDetailPage').getByText('Winter Sun').first());
    noErrors(page);
}
