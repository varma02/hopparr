// The scenarios of panel-check.mjs about the manual search of movies and files from qBittorrent, and the parts of desktopEnglish there.
import { appears, check, DESKTOP, login, noErrors, PHONE, shot } from './browser.mjs';
import {
    button, closed, closeSearch, found, header, modal, openMedia, openSite, openTab, ready, release, row, search, toast, visible,
} from './panel.mjs';

const labelled = (page, label) => search(page).getByLabel(label, { exact: true });
const releases = page => search(page).locator('.hopparrRelease');

/** From a request to its releases, one of which is downloaded. */
export async function requestReleases(page) {
    await button(row(page, 'The Silent Quay'), 'Search manually').click();
    await appears('releases', search(page).getByRole('heading', { name: 'Manual search: The Silent Quay (2012)' }));
    await appears('over the page of the movie', header(page).getByText('The Silent Quay (2012)'));
    await appears('acceptable releases', search(page).locator('h3').getByText('Hopparr could pick these (3)'));
    await appears('rejected releases', search(page).locator('h3').getByText('Hopparr would not pick these (36)'));
    check('it starts at the top', await search(page).evaluate(dialog => dialog.scrollTop) === 0, await search(page).evaluate(dialog => dialog.scrollTop));
    const box = await search(page).boundingBox();
    check('the dialog fits the screen', box.y >= 0 && box.y + box.height <= 850, JSON.stringify(box));
    const close = await button(search(page), 'Close').boundingBox();
    check('its button is in view', close.y + close.height <= box.y + box.height, JSON.stringify(close));
    check('only the releases', await search(page).locator('.hopparrThumb').count() === 0);
    await appears('all reasons', search(page).locator('.hopparrProblem').getByText('quality not in the profile, too small, blocked word, language not accepted'));
    check('link to the site', await search(page).locator('.hopparrReleaseName').first().getAttribute('href') === 'https://site.example/torrent/11000');
    const [action, reason] = [await button(release(page, 'CAM'), 'Download').boundingBox(), await release(page, 'CAM').locator('.hopparrProblem').boundingBox()];
    check('reasons are under the button', reason.y >= action.y + action.height && Math.abs(reason.x - action.x) < 5, JSON.stringify([action, reason]));
    await appears('upload date', release(page, '720p.BluRay').getByText('Uploaded: Mar 5, 2024', { exact: true }));
    await appears('guessed audio', release(page, '1080p.BluRay.x264.HUN').getByText('Audio: Hungarian (guessed from the name)', { exact: true }));
    check('only where it is a guess', await release(page, '720p.BluRay').getByText('guessed').count() === 0);
    await shot(page, 'panel-releases-en');
    await release(page, 'CAM').scrollIntoViewIfNeeded();
    await shot(page, 'panel-releases-rejected-en');
    const sizes = () => releases(page).evaluateAll(rows => rows.slice(3).map(row => parseFloat(row.innerText.match(/([\d.,]+) [GM]iB/)[1])));
    await labelled(page, 'Sort by').selectOption('Smallest');
    const ascending = await sizes();
    check('smallest first', ascending.every((size, i) => i === 0 || ascending[i - 1] <= size), ascending.join());
    await labelled(page, 'Sort by').selectOption('Largest');
    const descending = await sizes();
    check('largest first', descending.length === 36 && descending[0] > descending[35] && descending.every((size, i) => i === 0 || descending[i - 1] >= size), descending.join());
    await labelled(page, 'Sort by').selectOption('Best');
    check('nothing is grayed out here', await search(page).locator('.hopparrOwned').count() === 0);
    const remux = release(page, 'REMUX');
    await button(remux, 'Download').click();
    const confirm = modal(page);
    await appears('confirmation names the reason', confirm.getByText('too large'));
    await shot(page, 'panel-confirm-en');
    await button(confirm, 'Cancel').click();
    await closed(page);
    await page.waitForTimeout(500);
    check('cancel downloads nothing', await releases(page).count() === 39);
    await button(remux, 'Download').click();
    await button(confirm, 'Download').click();
    await toast(page, 'download started', 'Download started');
    await appears('back at the requests, with the torrent', row(page, 'The Silent Quay').getByText('REMUX'));
}

/** Movies that the library lacks. */
export async function movieSearch(page) {
    await button(row(page, 'The Silent Quay'), 'Search manually').click();
    await release(page, 'REMUX').waitFor();
    await appears('the downloading release says so', release(page, 'REMUX').getByText('Downloading', { exact: true }));
    check('and can\'t be downloaded again', await button(release(page, 'REMUX'), 'Download').isDisabled());
    await closeSearch(page);
    await openMedia(page, 'Movies', 'Winterland');
    await button(header(page), 'Manual search').click();
    await appears('no releases', search(page).locator('p').getByText('nCore has no release of this movie'));
}

/** Other words for the movie that {@link movieSearch} ends with. */
export async function otherWords(page) {
    const words = labelled(page, 'Search nCore with other words for this movie');
    check('nothing typed yet, the title as an example', await words.inputValue() === '' && await words.getAttribute('placeholder') === 'Winterland (2024)', await words.getAttribute('placeholder'));
    const searchWords = async typed => {
        await words.fill(typed);
        await button(search(page), 'Search').click();
    };
    await searchWords('nothing');
    await appears('nothing with these words', search(page).locator('p').getByText('no release with these words'));
    await searchWords('Vinterland & more');
    await button(release(page, 'Vinterland.&.more'), 'Download').click();
    await button(modal(page), 'Download').click();
    await appears('downloaded for this movie', row(page, 'Winterland').getByText('Vinterland.&.more'));
}

/** A slow answer for one movie must not replace what was opened since. */
export async function slowReleases(page) {
    await openMedia(page, 'Movies', 'Winter Harbor');
    await button(header(page), 'Manual search').click();
    await closeSearch(page);
    await openMedia(page, 'Movies', 'Queen of Winter');
    await page.waitForTimeout(2500);
    check('stale releases dropped', await header(page).getByText('Queen of Winter').count() >= 1 && await search(page).count() === 0);
}

/** What stands above a movie's releases, on both screens. */
async function searchDialog() {
    for (const [device, locale, title, words, find, sortBy, open] of [
        [DESKTOP, 'en-US', 'The Silent Quay', 'Search nCore with other words for this movie', 'Search', 'Sort by', 'Search manually'],
        [PHONE, 'hu-HU', 'A néma kikötő', 'Keresés az nCore-on más szavakkal ehhez a filmhez', 'Keresés', 'Rendezés', 'Kézi keresés'],
    ]) {
        const page = await login('admin', locale, device);
        const isPhone = device === PHONE;
        await openSite(page);
        await button(row(page, title), open).click();
        await search(page).waitFor();
        const sort = labelled(page, sortBy);
        check('there from the start, without an order to choose', await sort.isDisabled() && await releases(page).count() === 0);
        await shot(page, `panel-search-loading-${isPhone ? 'phone-hu' : 'en'}`);
        await ready(page);
        check('sorting works once there are releases', await sort.isEnabled());
        const box = await search(page).boundingBox();
        check('fits the screen', box.x >= 0 && box.x + box.width <= device.viewport.width && box.y >= 0 && box.y + box.height <= device.viewport.height, JSON.stringify(box));
        await shot(page, `panel-search-${isPhone ? 'phone-hu' : 'en'}`);

        const same = await search(page).elementHandle();
        await sort.selectOption('Smallest');
        await labelled(page, words).fill('other words');
        await button(search(page), find).click();
        check('it stays while other words are searched', await same.evaluate(node => node.isConnected) && await sort.isDisabled());
        await release(page, 'other.words').waitFor();
        const sizes = (await releases(page).allInnerTexts()).map(text => parseFloat(text.match(/([\d.,]+) GiB/)[1].replace(',', '.')));
        check('the chosen order is kept', await sort.inputValue() === 'Smallest' && sizes.length === 2 && sizes[0] <= sizes[1], sizes.join());
        await page.goBack();
        await search(page).waitFor({ state: 'detached' });
        check('back closes it, and the page stays', await header(page).count() === 1);
        await page.goBack();
        await appears('and then leads to the requests', row(page, title));
        await page.goForward();
        await header(page).waitFor();
        await page.waitForTimeout(1000);
        check('forward does not open the search again', await search(page).count() === 0);
        noErrors(page);
    }
}

/** A file from qBittorrent for a movie that no release is found for. */
async function manualImport() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openMedia(page, 'Movies', 'Winterland');
    const open = () => button(header(page), 'Import from existing download').click();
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
    check('cancel stays here', await header(page).getByText('Winterland (2024)').count() === 1);
    await open();
    await torrents.filter({ hasText: 'xyz-0042' }).click();
    await modal(page).getByText('video.mkv').click();
    await button(modal(page), 'Use this file').click();
    await toast(page, 'import started', 'goes into the library');
    await appears('it is the movie\'s request now', row(page, 'Winterland').getByText('xyz-0042-<b>unreadable</b>.name: video.mkv'));
    noErrors(page);
}

export const searchScenarios = { searchDialog, manualImport };
