// The scenarios of panel-check.mjs about the tab Manual search and the releases of movies, and the parts of desktopEnglish there.
import { appears, check, DESKTOP, login, noErrors, PHONE, shot } from './browser.mjs';
import { button, closed, field, find, found, modal, movie, openSite, openTab, ready, release, row, toast, toMovieSearch, visible } from './panel.mjs';

/** From a request to its releases, one of which is downloaded. */
export async function requestReleases(page) {
    await button(row(page, 'The Silent Quay'), 'Search manually').click();
    await appears('releases, with the movie above them', visible(page, 'h2').getByText('The Silent Quay (2012)'));
    await appears('acceptable releases', visible(page, 'h3').getByText('Hopparr could pick these (3)'));
    await appears('rejected releases', visible(page, 'h3').getByText('Hopparr would not pick these (36)'));
    await appears('all reasons', visible(page, '.hopparrProblem').getByText('quality not in the profile, too small, blocked word, language not accepted'));
    check('link to the site', await visible(page, '.hopparrReleaseName').first().getAttribute('href') === 'https://site.example/torrent/11000');
    const [action, reason] = [await button(release(page, 'CAM'), 'Download').boundingBox(), await release(page, 'CAM').locator('.hopparrProblem').boundingBox()];
    check('reasons are under the button', reason.y >= action.y + action.height && Math.abs(reason.x - action.x) < 5, JSON.stringify([action, reason]));
    await appears('upload date', release(page, '720p.BluRay').getByText('Uploaded: Mar 5, 2024', { exact: true }));
    await appears('guessed audio', release(page, '1080p.BluRay.x264.HUN').getByText('Audio: Hungarian (guessed from the name)', { exact: true }));
    check('only where it is a guess', await release(page, '720p.BluRay').getByText('guessed').count() === 0);
    await shot(page, 'panel-releases-en');
    await release(page, 'CAM').scrollIntoViewIfNeeded();
    await shot(page, 'panel-releases-rejected-en');
    const sizes = () => visible(page, '.hopparrRelease').evaluateAll(rows => rows.slice(3).map(row => parseFloat(row.innerText.match(/([\d.,]+) [GM]iB/)[1])));
    await field(page, 'Sort by').selectOption('Smallest');
    const ascending = await sizes();
    check('smallest first', ascending.every((size, i) => i === 0 || ascending[i - 1] <= size), ascending.join());
    await field(page, 'Sort by').selectOption('Largest');
    const descending = await sizes();
    check('largest first', descending.length === 36 && descending[0] > descending[35] && descending.every((size, i) => i === 0 || descending[i - 1] >= size), descending.join());
    await field(page, 'Sort by').selectOption('Best');
    check('nothing is grayed out here', await visible(page, '.hopparrOwned').count() === 0);
    const remux = release(page, 'REMUX');
    await button(remux, 'Download').click();
    const confirm = modal(page);
    await appears('confirmation names the reason', confirm.getByText('too large'));
    await shot(page, 'panel-confirm-en');
    await button(confirm, 'Cancel').click();
    await closed(page);
    await page.waitForTimeout(500);
    check('cancel downloads nothing', await visible(page, '.hopparrRelease').count() === 39);
    await button(remux, 'Download').click();
    await button(confirm, 'Download').click();
    await toast(page, 'download started', 'Download started');
    await appears('back at the requests, with the torrent', row(page, 'The Silent Quay').getByText('REMUX'));
}

/** Finding movies. */
export async function movieSearch(page) {
    await openTab(page, 'Manual search');
    await release(page, 'REMUX').waitFor();
    await appears('the downloading release says so', release(page, 'REMUX').getByText('Downloading', { exact: true }));
    check('and can\'t be downloaded again', await button(release(page, 'REMUX'), 'Download').isDisabled());
    await toMovieSearch(page);
    await find(page, 'nothing like it');
    await appears('no such movie', visible(page, 'p').getByText('No movie or series has this title'));
    await find(page, 'tt0000002');
    await found(page, 'Winter Harbor').waitFor().catch(() => {});
    check('found by its IMDb ID', await visible(page, '.hopparrMovie').count() === 1);
    await find(page, 'summer');
    await appears('unreleased movies are found', found(page, 'Next Summer'));
    await appears('and those in the library, marked', found(page, 'Old Summer').getByText('Already in the library'));
    check('only those', await visible(page, '.hopparrMovie').getByText('Already in the library').count() === 1);
    await shot(page, 'panel-cards-en');
    await find(page, 'winterland');
    await found(page, 'Winterland').click();
    await appears('no releases', visible(page, 'p').getByText('nCore has no release of this movie'));
}

/** Other words for the movie that {@link movieSearch} ends with. */
export async function otherWords(page) {
    const words = field(page, 'Search nCore with other words for this movie');
    check('nothing typed yet, the title as an example', await words.inputValue() === '' && await words.getAttribute('placeholder') === 'Winterland');
    const searchWords = async typed => {
        await words.fill(typed);
        await button(visible(page, '.hopparrSearchForm'), 'Search').click();
    };
    await searchWords('nothing');
    await appears('nothing with these words', visible(page, 'p').getByText('no release with these words'));
    await searchWords('Vinterland & more');
    await button(release(page, 'Vinterland.&.more'), 'Download').click();
    await button(modal(page), 'Download').click();
    await appears('downloaded for this movie', row(page, 'Winterland').getByText('Vinterland.&.more'));
}

/** A slow answer for one movie must not replace what was looked for since. */
export async function slowReleases(page) {
    await openTab(page, 'Manual search');
    await toMovieSearch(page);
    await find(page, 'harbor');
    await found(page, 'Winter Harbor').click();
    await toMovieSearch(page);
    await find(page, 'queen');
    await found(page, 'Queen of Winter').waitFor();
    await page.waitForTimeout(2500);
    check('stale releases dropped', await found(page, 'Queen of Winter').count() === 1);
}

/** What stands above a movie's releases, on both screens. */
async function movieHeader() {
    for (const [device, locale, title, back, words, search, sortBy, file] of [
        [DESKTOP, 'en-US', 'The Silent Quay', 'Back to the search', 'Search nCore with other words for this movie', 'Search', 'Sort by', 'Use a file from qBittorrent'],
        [PHONE, 'hu-HU', 'A néma kikötő', 'Vissza a kereséshez', 'Keresés az nCore-on más szavakkal ehhez a filmhez', 'Keresés', 'Rendezés', 'Fájl a qBittorrentből'],
    ]) {
        const page = await login('admin', locale, device);
        const isPhone = device === PHONE;
        await openSite(page);
        await openTab(page, isPhone ? 'Kézi keresés' : 'Manual search');
        await find(page, isPhone ? 'kikötő' : 'quay', isPhone ? 'Cím vagy IMDb-azonosító' : undefined, search);
        await found(page, title).click();
        const header = visible(page, '.hopparrMovieHeader');
        await header.waitFor();
        const sort = field(page, sortBy);
        check('there from the start, without an order to choose', await sort.isDisabled() && await visible(page, '.hopparrRelease').count() === 0);
        await shot(page, `panel-header-loading-${isPhone ? 'phone-hu' : 'en'}`);
        await ready(page);
        check('sorting works once there are releases', await sort.isEnabled());
        check('with the poster', await header.locator('.hopparrThumb > img').evaluate(image => image.naturalWidth > 0));
        check('only one search field', await visible(page, 'input[type=search]').count() === 1);
        const boxes = await Promise.all([header.locator('.hopparrThumb'), header.locator('h2'), field(page, words), button(header, file), sort].map(part => part.boundingBox()));
        const [poster, , input] = boxes;
        check('title, search, file and order below each other', boxes.slice(1).every((box, i, all) => i === 0 || box.y >= all[i - 1].y + all[i - 1].height), JSON.stringify(boxes));
        check('the poster is on the left', boxes[1].x > poster.x + poster.width);
        check(isPhone ? 'but takes no width from the fields' : 'of all of them', isPhone ? input.x === poster.x && input.width > 200 : boxes.slice(1).every(box => box.x > poster.x + poster.width), JSON.stringify(boxes));
        check('the search has no card', await header.locator('.hp-card').count() === 0);
        const width = await page.evaluate(() => document.documentElement.scrollWidth);
        check('fits the screen', width <= device.viewport.width, width);
        await shot(page, `panel-header-${isPhone ? 'phone-hu' : 'en'}`);

        const same = await header.elementHandle();
        await sort.selectOption('Smallest');
        await field(page, words).fill('other words');
        await button(header, search).click();
        check('it stays while other words are searched', await same.evaluate(node => node.isConnected) && await sort.isDisabled());
        await release(page, 'other.words').waitFor();
        const sizes = (await visible(page, '.hopparrRelease').allInnerTexts()).map(text => parseFloat(text.match(/([\d.,]+) GiB/)[1].replace(',', '.')));
        check('the chosen order is kept', await sort.inputValue() === 'Smallest' && sizes.length === 2 && sizes[0] <= sizes[1], sizes.join());
        await page.goBack();
        await found(page, title).waitFor();
        await page.goForward();
        await header.waitFor();
        await button(header, back).click();
        await appears('back at what was found', found(page, title));
        check('with the last words', await visible(page, 'input[type=search]').inputValue() === (isPhone ? 'kikötő' : 'quay'));
        await page.goBack();
        await header.waitFor().then(() => check('which was a step forward', true));

        // From the other tabs.
        await openTab(page, isPhone ? 'Kérések' : 'Requests');
        await button(row(page, title), isPhone ? 'Kézi keresés' : 'Search manually').click();
        await header.waitFor();
        check('from the requests with the poster too', await header.locator('.hopparrThumb > img').count() === 1);
        await openTab(page, isPhone ? 'Filmek' : 'Movies');
        const asked = page.waitForRequest(/Items\/[\w-]+\/Images\/Primary\?maxHeight=480/);
        await button(movie(page, 'Two Cuts'), search).click();
        await asked.then(() => check('from the library with Jellyfin\'s image', true));
        noErrors(page);
    }
}

/** A file from qBittorrent for a movie that no release is found for. */
async function manualImport() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openTab(page, 'Manual search');
    await find(page, 'winterland');
    await found(page, 'Winterland').click();
    const open = () => button(page.locator('#hopparrPanel'), 'Use a file from qBittorrent').click();
    const torrents = modal(page).locator('button.hopparrChoice');
    await open();
    await torrents.first().waitFor();
    check('every torrent', await torrents.count() === 44);
    check('with size and progress', (await torrents.nth(2).innerText()).replaceAll('\n', ' ') === 'xyz-0042-<b>unreadable</b>.name 6 GiB 37%', await torrents.nth(2).innerText());
    const dialogBox = await modal(page).boundingBox();
    check('the dialog fits the screen', dialogBox.y >= 0 && dialogBox.y + dialogBox.height <= 850, JSON.stringify(dialogBox));
    await shot(page, 'panel-import-en');
    await modal(page).getByLabel('Filter by name').fill('two shores double');
    check('found by words of its name', await torrents.count() === 1);
    await modal(page).getByLabel('Filter by name').fill('nothing');
    await appears('none has that name', modal(page).getByText('no such torrent'));
    await modal(page).getByLabel('Filter by name').fill('holiday');
    await torrents.click();
    await appears('a torrent without videos', modal(page).getByText('no video in this torrent'));
    await button(modal(page), 'Other torrents').click();
    await torrents.first().waitFor();
    await button(modal(page), 'Cancel').click();
    await closed(page);
    check('cancel stays here', await visible(page, 'h2').getByText('Winterland (2024)').count() === 1);
    await open();
    await torrents.filter({ hasText: 'xyz-0042' }).click();
    await modal(page).getByText('video.mkv').click();
    await button(modal(page), 'Use this file').click();
    await toast(page, 'import started', 'goes into the library');
    await appears('it is the movie\'s request now', row(page, 'Winterland').getByText('xyz-0042-<b>unreadable</b>.name: video.mkv'));
    noErrors(page);
}

export const searchScenarios = { movieHeader, manualImport };
