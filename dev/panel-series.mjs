// The scenarios of panel-check.mjs that are about series. Each needs a freshly started stub.
import { api, appears, check, DESKTOP, login, PHONE, shot } from './browser.mjs';
import {
    button, faintTexts, field, find, formOf, found, modal, openPanel, openTab, place, release, row, scrollToEnd, setTheme, STUB, THEMES, toast, visible,
} from './panel.mjs';

/** A series in the library, one of its seasons there, and an episode in that. */
const show = (page, title) => visible(page, '.hopparrLibrarySeries').filter({ hasText: title });
const season = (scope, name) => scope.locator('.hopparrSeasonPart').filter({ has: scope.page().getByText(name, { exact: true }) });
const episode = (scope, name) => scope.locator('.hopparrVersion').filter({ hasText: name });
const badges = scope => scope.locator('.hp-badge').allInnerTexts().then(texts => texts.join('|'));
const toggle = (scope, name) => scope.locator('.hopparrDisclosure').filter({ hasText: name }).first().click();
const names = scope => scope.getByRole('button').allInnerTexts().then(texts => texts.map(name => name.split('\n').at(-1)).join());
const calls = async page => (await page.request.get(`${STUB}/series/calls`)).json();
const ready = page => visible(page, '.hopparrRelease').first().waitFor();
const closed = page => modal(page).waitFor({ state: 'detached' });
const adminApi = async (page, path) => JSON.parse((await api(page, `Hopparr/Admin/${path}`)).body);

async function openSite(page) {
    await page.request.post(`${STUB}/site/Ok`);
    await openPanel(page);
}

/** From the manual search to the releases of a series. */
async function openSeries(page, title) {
    await openTab(page, 'Manual search');
    await visible(page, '.hopparrMovieHeader, .hopparrSearchForm').first().waitFor();
    const back = button(visible(page, '.hopparrMovieHeader'), 'Back to the search');
    if (await back.count() > 0) await back.click();
    await find(page, title);
    await found(page, title).click();
    await ready(page);
}

async function noErrors(page) {
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** Requests of seasons beside those of movies, and what can be done with them. */
async function seriesRequests() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    const copper = row(page, 'Copper Valley');
    await copper.waitFor();
    const titles = await visible(page, '.hp-list').first().locator('.hopparrRowTitle').allInnerTexts();
    check('movies and seasons by date', titles.slice(0, 4).join('|') === 'Paper Lanterns (2016)|Riverside Stories (2016) · Season 2|Two Shores (2010)|Stopped Clock (2013)'
        || titles.slice(0, 4).join('|') === 'Paper Lanterns (2016)|Riverside Stories (2016) · Season 2|Stopped Clock (2013)|Two Shores (2010)', titles.join('|'));
    check('the tab counts both', titles.length === 10 && await visible(page, '.hopparrCount').innerText() === '10', titles.length);

    check('episodes beside the status', await badges(copper) === 'Downloading|3 of 10 episodes', await badges(copper));
    await appears('time left', copper.getByText(/^Download time left: /));
    await appears('one download', copper.getByText('Copper.Valley.S03E05.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE · E05 · 1.3 GiB · 81%'));
    await appears('and the other', copper.getByText('Copper.Valley.S03E06.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE · E06 · 1.4 GiB · 12%'));
    await appears('missing episodes in short', copper.getByText('Missing: E04, E07-E09', { exact: true }));
    await appears('next episode', copper.getByText(/^Next episode: \w+ \d+, \d{4}$/));
    await appears('who wants it', copper.getByText(/^Requested by: kata · /));
    await copper.scrollIntoViewIfNeeded();
    await shot(page, 'series-requests-en');
    check('waiting for approval: nothing is missing yet', await row(page, 'Riverside Stories (2016) · Season 2').getByText('Missing:').count() === 0);
    const courier = row(page, 'Weekly Courier');
    check('one that airs is up to date', await badges(courier) === 'Up to date|4 of 10 episodes' && await names(courier) === 'Search manually,Stop', `${await badges(courier)} ${await names(courier)}`);
    check('HTML stays text', await page.title() !== 'hacked' && await row(page, '<b>Loud</b> & <i>Clear</i>').locator('b, i').count() === 0);

    // Pause, resume and stop.
    check('what a download offers', await names(copper) === 'Search manually,Pause,Stop', await names(copper));
    await button(copper, 'Pause').click();
    await appears('paused', copper.getByText('Paused', { exact: true }));
    check('without time left', await copper.getByText('time left').count() === 0);
    await button(copper, 'Resume').click();
    await appears('resumed', copper.getByText('Downloading', { exact: true }));
    await button(copper, 'Stop').click();
    await appears('stopping keeps what is there', modal(page).getByText('Episodes in the library stay'));
    check('the files go too by default', await modal(page).getByLabel('Also delete torrent files').isChecked());
    await shot(page, 'series-stop-en');
    await button(modal(page), 'Stop').click();
    await appears('stopped', copper.getByText('Stopped', { exact: true }));
    await appears('what is missing now', copper.getByText('Missing: E04-E09', { exact: true }));
    check('the season was stopped', JSON.stringify(await calls(page)) === '[{"deleteFiles":true}]', JSON.stringify(await calls(page)));
    check('and counts', await visible(page, '.hopparrCount').innerText() === '11');

    await button(courier, 'Stop').click();
    await appears('one that airs can be stopped too', modal(page).getByText('no longer waits for new episodes'));
    await button(modal(page), 'Stop').click();
    await appears('it waits no longer', courier.getByText('Stopped', { exact: true }));

    // A season that failed.
    const orchard = row(page, 'Glass Orchard');
    await appears('failure in plain words', orchard.getByText('The download is packed in RAR files.'));
    await appears('with its detail', orchard.getByText('/downloads/Glass.Orchard.S01/glass.orchard.r00'));
    check('what it offers', await names(orchard) === 'Choose the file,Search again,Search manually,Deny', await names(orchard));
    await button(orchard, 'Choose the file').click();
    await appears('starts at its own torrent', modal(page).getByText('Glass.Orchard.S01E01.1080p.WEB-DL.mkv'));
    await button(modal(page), 'Cancel').click();
    await closed(page);
    await button(orchard, 'Search again').click();
    await appears('searched again', orchard.getByText(/^(Searching|Downloading)$/));

    // Approve, deny and allow.
    const riverside = number => row(page, `Riverside Stories (2016) · Season ${number}`);
    await button(riverside(2), 'Approve').click();
    await appears('approved', riverside(2).getByText(/^(Searching|Downloading)$/));
    await button(row(page, 'Loud'), 'Deny').click();
    await appears('the dialog names the season', modal(page).getByRole('heading', { name: 'Deny: <b>Loud</b> & <i>Clear</i> (2011) · Season 1' }));
    await modal(page).getByLabel('Reason (optional)').fill('Too <i>loud</i>');
    await button(modal(page), 'Deny').click();
    await appears('denied, with the reason as text', row(page, 'Loud').getByText('Reason: Too <i>loud</i>'));
    const group = title => visible(page, '.hp-list').filter({ hasText: title }).evaluate(list => list.previousElementSibling.textContent);
    check('denied ones of both kinds are a group', await group('Loud') === 'Denied requests' && await group('Closed Gate') === 'Denied requests');
    await button(row(page, 'Loud'), 'Allow again').click();
    await button(row(page, 'Loud'), 'Allow again').waitFor({ state: 'detached' });
    check('allowed again: finished', await group('Loud') === 'Finished');

    await button(row(page, 'Common Ground'), 'Search manually').click();
    await ready(page);
    check('leads to the releases of its season', await field(page, 'Season').inputValue() === '3' && await visible(page, 'h2').getByText('Common Ground (2014)').count() === 1);
    await page.goBack();
    await appears('and back', row(page, 'Common Ground'));
    await noErrors(page);
}

/** More than 120 finished requests of each kind, whose dates overlap only in part. */
async function seriesRequestsLong() {
    const page = await login('admin', 'en-US', DESKTOP);
    await page.request.post(`${STUB}/finished/130`);
    await page.request.post(`${STUB}/series/finished/125`);
    await openSite(page);
    const old = visible(page, '.hopparrRequest').filter({ hasText: /Old Request|Past Series/ });
    await old.first().waitFor();
    // The movies are one a day, and the seasons, half a day later, one every other day.
    const expected = [
        ...Array.from({ length: 130 }, (_, i) => ({ age: 10 + i + 1, title: `Old Request ${`${i + 1}`.padStart(3, '0')}` })),
        ...Array.from({ length: 125 }, (_, i) => ({ age: 10.5 + 2 * (i + 1), title: `Past Series ${`${i + 1}`.padStart(3, '0')}` })),
    ].sort((a, b) => a.age - b.age).map(({ title }) => title);
    const shown = () => old.locator('.hopparrRowTitle').evaluateAll(titles => titles.map(title => title.innerText.split(' (')[0]));
    const lengths = [];
    const step = async () => {
        const titles = await shown();
        lengths.push(titles.length);
        check(`${titles.length} shown: none skipped, none repeated, in order`, titles.join() === expected.slice(0, titles.length).join(),
            `${titles.findIndex((title, i) => title !== expected[i])}: ${titles.slice(0, 5)}`);
        return titles.length;
    };
    await step();
    check('some wait until the other list has caught up', lengths[0] > 50 && lengths[0] < 99, lengths[0]);
    await scrollToEnd(page);
    await page.waitForFunction(count => document.querySelectorAll('.hopparrRequest').length > count + 40, lengths[0]);
    await step();
    const [before, kept] = [await place(page, '.hopparrRequest'), await old.nth(100).elementHandle()];
    await page.waitForTimeout(11000);
    check('polling keeps the place', await place(page, '.hopparrRequest') === before && await kept.evaluate(node => node.isConnected), `${before} -> ${await place(page, '.hopparrRequest')}`);
    await shot(page, 'series-requests-scrolled-en');
    for (let i = 0; i < 8 && await old.count() < 255; i++) {
        await scrollToEnd(page);
        await page.waitForTimeout(900);
        await step();
    }
    check('to the last of both', await old.count() === 255, await old.count());
    await page.waitForTimeout(1000);
    check('and then no more', await visible(page, '.hopparrListEnd').count() === 0);
    await noErrors(page);
}

/** Finding a series, and the releases of its seasons. */
async function seriesSearch() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openTab(page, 'Manual search');
    await find(page, 'river late');
    await appears('movies are there', found(page, 'Slow River'));
    check('while series are looked for', await visible(page, '.hp-loading').count() === 1 && await found(page, 'Riverside Stories').count() === 0);
    await appears('then the series', found(page, 'Riverside Stories'));
    check('each says what it is', await badges(found(page, 'Riverside Stories')) === 'Series' && await badges(found(page, 'Slow River')) === 'Movie', await badges(found(page, 'Slow River')));
    check('and it looks no more', await visible(page, '.hp-loading').count() === 0);
    await find(page, 'river slow');
    await appears('series do not wait for movies either', found(page, 'Riverside Stories'), 2000);
    check('which are still looked for', await found(page, 'Slow River').count() === 0 && await visible(page, '.hopparrSearchingCard').innerText() === 'Looking for movies…');
    await page.mouse.move(0, 0);
    await shot(page, 'series-cards-searching-en');
    await found(page, 'Slow River').waitFor();

    // Those whose title fits best come first, whatever they are and whichever kind answers first.
    const titles = () => visible(page, '.hopparrMovie .hopparrRowTitle').allInnerTexts().then(all => all.join('|'));
    const answer = (kind, delay, ...names) => page.route(new RegExp(`Admin/${kind}\\?`), async route => {
        await new Promise(resolve => setTimeout(resolve, delay));
        await route.fulfill({ json: names.map((name, i) => {
            const [title, originalTitle = title] = name.split('/');
            return { tmdbId: 900 + i, tvdbId: 900 + i, imdbId: null, title, originalTitle, year: 2001, overview: null, posterUrl: null, isInLibrary: false };
        }) });
    });
    const inOrder = 'Another Name|Amélie!|Amelie Returns|Amelie: The Series|Amelie, Again|Finding Amelie|Poor Amelie|Not Amelie';
    for (const [movies, series] of [[0, 1200], [1200, 0]]) {
        await answer('movies', movies, 'Finding Amelie', 'Amelie Returns', 'Another Name/AMELIE', 'Amelie, Again');
        await answer('series', series, 'Poor Amelie', 'Amelie: The Series', 'Not Amelie', 'Amélie!');
        await find(page, 'amelie');
        await visible(page, '.hopparrSearchingCard').first().waitFor();
        await page.waitForFunction(() => document.querySelectorAll('.hopparrMovie').length === 4);
        check('one kind is there, the other is announced before it', await visible(page, '.hopparrMovies > *').first().innerText() === (movies ? 'Looking for movies…' : 'Looking for series…'));
        await page.waitForFunction(() => document.querySelectorAll('.hopparrMovie').length === 8);
        check('best title first, and in turns', await titles() === inOrder, await titles());
        await page.unroute(/Admin\/movies\?/);
        await page.unroute(/Admin\/series\?/);
        await find(page, 'nothing like it');
        await visible(page, 'p').getByText('No movie or series has this title').waitFor();
    }
    await find(page, 'river');
    await found(page, 'Slow River').waitFor();
    check('a series that fits better is above the movies', await titles() === 'Riverside Stories|Winter Tales of the River|Slow River', await titles());
    await find(page, 'the');
    await found(page, 'The Night Ferry').waitFor();
    await found(page, 'The Dawn Flight').waitFor();
    await page.mouse.move(0, 0);
    await shot(page, 'series-cards-en');
    await find(page, 'broken');
    await appears('says when one of the two failed', visible(page, 'p').getByText('isn\'t answering'));
    await find(page, 'nothing like it');
    await appears('neither', visible(page, 'p').getByText('No movie or series has this title'));

    // A series, and its seasons.
    await find(page, 'copper');
    await appears('some of it is in the library', found(page, 'Copper Valley').getByText('Episodes in the library'));
    await find(page, 'old mill');
    await appears('a complete series is found, too', found(page, 'The Old Mill').getByText('Episodes in the library'));
    await find(page, 'copper');
    await found(page, 'Copper Valley').click();
    const header = visible(page, '.hopparrMovieHeader');
    await header.waitFor();
    const [choice, words] = [field(page, 'Season'), field(page, 'Search nCore with other words for this season')];
    check('starts with the season that misses something', await choice.inputValue() === '3');
    await appears('how much of it is there', header.getByText('3 of 10 in the library', { exact: true }));
    await ready(page);
    const boxes = await Promise.all([header.locator('h2'), words, button(header, 'Use a file from qBittorrent'), choice, field(page, 'Sort by')].map(part => part.boundingBox()));
    check('title, search, file and choices below each other', boxes.slice(1, 4).every((box, i) => box.y >= boxes[i].y + boxes[i].height), JSON.stringify(boxes));
    check('season and order beside each other', boxes[3].y === boxes[4].y && boxes[4].x > boxes[3].x + boxes[3].width);
    const labels = async name => badges(release(page, name));
    check('a season', await labels('Copper.Valley.S03.1080p') === 'Season 3|WEB-DL 1080p|13 GiB · 1.3 GiB per episode|Seeders: 150|Uploaded: Feb 7, 2025', await labels('Copper.Valley.S03.1080p'));
    check('several seasons', (await labels('S01-S03.COMPLETE')).startsWith('Seasons 1-3|Blu-ray 720p|'), await labels('S01-S03.COMPLETE'));
    check('an episode, without a size per episode', (await labels('S03E04')).startsWith('E04|WEB-DL 1080p|1.4 GiB|'), await labels('S03E04'));
    check('several episodes', (await labels('S03E01-E03')).startsWith('E01-E03|'));
    check('another season\'s episode', (await labels('S04E01')).startsWith('Season 4 · E01|'));
    check('one whose name says nothing', (await labels('DVDRip')).startsWith('Unclear which season|'));
    await appears('not this season', release(page, 'S04.1080p').locator('.hopparrProblem').getByText('not this season', { exact: true }));
    check('one that downloads can\'t be downloaded again', (await labels('S03E05')).startsWith('Downloading|E05|') && await button(release(page, 'S03E05'), 'Download').isDisabled());
    check('one in the library can be removed', (await labels('S03E02')).startsWith('Already in the library|E02|') && await names(release(page, 'S03E02')) === 'Remove');
    await shot(page, 'series-releases-en');
    await field(page, 'Sort by').selectOption('Smallest');
    const sizes = (await visible(page, '.hopparrRelease').allInnerTexts()).slice(0, 5).map(text => parseFloat(text.match(/([\d.]+) GiB/)[1]));
    check('sorted by size', sizes.every((size, i) => i === 0 || sizes[i - 1] <= size), sizes.join());

    // Another season on the same page, and back.
    const same = await header.elementHandle();
    await choice.selectOption('1');
    await appears('searches again', visible(page, '.hopparrWaiting').getByText('Searching nCore'));
    await appears('the other season', header.getByText('8 of 8 in the library', { exact: true }));
    await release(page, 'S01E08').waitFor();
    check('the header and the order stay', await same.evaluate(node => node.isConnected) && await field(page, 'Sort by').inputValue() === 'Smallest');
    await words.fill('kupfertal');
    await button(header, 'Search').click();
    await appears('other words', release(page, 'kupfertal.S01'));
    await words.fill('nothing');
    await button(header, 'Search').click();
    await appears('nothing with these', visible(page, 'p').getByText('no release with these words'));
    await page.goBack();
    await release(page, 'S03E04').waitFor();
    check('back at the season before', await choice.inputValue() === '3' && await words.inputValue() === '');
    await page.goBack();
    await appears('back at what was found', found(page, 'Copper Valley'));
    await page.goForward();
    await page.goForward();
    await release(page, 'S01E08').waitFor();
    check('forward to the season', await choice.inputValue() === '1');
    await page.reload();
    await release(page, 'S01E08').waitFor();
    check('still there after a reload', await field(page, 'Season').inputValue() === '1');
    await button(visible(page, '.hopparrMovieHeader'), 'Back to the search').click();
    await find(page, 'nameless');
    await found(page, 'Nameless Station').click();
    await appears('no releases', visible(page, 'p').getByText('nCore has no release of this season.'));
    check('a TV without a poster', await visible(page, '.hopparrMovieHeader .hp-icon.tv').count() === 1);
    await noErrors(page);
}

/** Downloading releases of a season, with what that replaces, and removing them. */
async function seriesDownload() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openSeries(page, 'Common Ground');
    check('the season without anything', await field(page, 'Season').inputValue() === '3');
    await button(release(page, 'Common.Ground.S03.1080p'), 'Download').click();
    await toast(page, 'nothing is replaced: no question', 'Download started');
    await appears('it is the season\'s request', row(page, 'Common Ground (2014) · Season 3').getByText(/^Common\.Ground\.S03\.1080p\.WEB-DL\.H264\.HUN\.ENG-EXAMPLE · E01-E08 · 10\.4\sGiB/));

    await openTab(page, 'Manual search');
    await ready(page);
    check('which the releases know', await button(release(page, 'Common.Ground.S03.1080p'), 'Download').isDisabled());
    await button(release(page, 'S03E01-E03'), 'Download').click();
    await appears('reasons are asked about', modal(page).getByText(/ENG-EXAMPLE: language not accepted$/));
    check('without a word about replacing', await modal(page).locator('.hp-alert').count() === 0);
    await button(modal(page), 'Cancel').click();
    await closed(page);

    await openSeries(page, 'The Old Mill');
    await field(page, 'Season').selectOption('2');
    await visible(page, '.hopparrWaiting').waitFor();
    await ready(page);
    await button(release(page, 'The.Old.Mill.S02.1080p'), 'Download').click();
    await appears('says what is replaced', modal(page).getByText('Replaced in the library: E02-E03, E05-E06', { exact: true }));
    await appears('and that real files are not', modal(page).getByText('Not replaced, because they are real files: E01, E04', { exact: true }));
    await shot(page, 'series-replace-en');
    await button(modal(page), 'Cancel').click();
    await closed(page);
    check('cancel downloads nothing', await button(release(page, 'The.Old.Mill.S02.1080p'), 'Download').isEnabled());

    // Removing what came from a release.
    const single = release(page, 'S02E03');
    await button(single, 'Remove').click();
    await appears('the deletion of that episode', modal(page).getByRole('heading', { name: 'Delete: The Old Mill (2008) · Season 2' }));
    check('only of that', (await modal(page).locator('ul').first().innerText()).split('\n').join() === '/media/series/The Old Mill/Season 02/The Old Mill S02E03.mkv,/media/series/The Old Mill/Season 02/The Old Mill S02E03.hu.srt');
    await button(modal(page), 'Delete').click();
    await button(modal(page), 'Close').click();
    await closed(page);
    await button(release(page, 'S02E03'), 'Download').waitFor();
    check('the page is up to date', await visible(page, '.hopparrMovieHeader').getByText('5 of 6 in the library').count() === 1 && await field(page, 'Season').inputValue() === '2');
    await button(release(page, 'S02E03'), 'Download').click();
    await toast(page, 'a missing episode: no question', 'Download started');
    await appears('a new request of the admin', row(page, 'The Old Mill (2008) · Season 2').getByText(/S02E03\..* · E03 · 1\.4\sGiB/));
    await noErrors(page);
}

/** Files of a torrent as episodes. */
async function seriesImport() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openSeries(page, 'Common Ground');
    const open = async () => {
        await button(visible(page, '.hopparrMovieHeader'), 'Use a file from qBittorrent').click();
        await modal(page).getByLabel('Filter by name').fill('orchard');
        await modal(page).locator('button.hopparrChoice').click();
        await modal(page).locator('.hopparrEpisodeFile').first().waitFor();
    };
    const number = name => modal(page).locator('.hopparrEpisodeFile').filter({ hasText: name }).locator('input');
    const use = modal(page).locator('.hp-btn-primary');
    await open();
    check('of this season', await modal(page).getByRole('heading').innerText() === 'Use a file from qBittorrent: Common Ground (2014) · Season 3');
    const values = () => modal(page).locator('.hopparrEpisodeFile input').evaluateAll(inputs => inputs.map(input => input.value).join('|'));
    // By path: the interview, part 6, and the only one that says its season, which is not this one.
    check('files of other seasons are left out', await values() === '|6||||||', await values());
    check('one is used', (await use.innerText()).includes('Use this file'), await use.innerText());
    check('HTML stays text', await modal(page).locator('b').count() === 0);
    await button(modal(page), 'Cancel').click();
    await closed(page);

    // From the request, whose season it is.
    await openTab(page, 'Requests');
    await button(row(page, 'Glass Orchard'), 'Choose the file').click();
    await modal(page).locator('.hopparrEpisodeFile').first().waitFor();
    check('what the names say is filled in', await values() === '|6|1|2|3|4|5|', await values());
    check('all are used', (await use.innerText()).includes('Use 6 files'), await use.innerText());
    const box = await modal(page).boundingBox();
    check('the dialog fits the screen', box.y >= 0 && box.y + box.height <= 850, JSON.stringify(box));
    await shot(page, 'series-import-en');
    await number('Interview').fill('3');
    await appears('no episode twice', modal(page).getByText('Chosen more than once: E03', { exact: true }));
    check('both are marked', await modal(page).locator('input[aria-invalid=true]').count() === 2 && await use.isDisabled());
    await shot(page, 'series-import-twice-en');
    await number('S01E03').fill('');
    await modal(page).getByText('Chosen more than once').waitFor({ state: 'detached' });
    check('possible again without the other', await use.isEnabled());
    await number('Interview').fill('0');
    check('there is no episode 0', await use.isDisabled());
    await number('Interview').fill('');
    check('five are left', (await use.innerText()).includes('Use 5 files') && await use.isEnabled());
    await use.click();
    await toast(page, 'sent', 'goes into the library');
    await appears('the request goes on with them', row(page, 'Glass Orchard').getByText(/ · E01-E02, E04-E06 · 9\sGiB/));
    const [sent] = await calls(page);
    check('as chosen', sent.season === 1 && sent.files.map(file => `${file.episode}:${file.path.split('.').at(-2)}`).join() === '6:6,1:WEB-DL,2:WEB-DL,4:WEB-DL,5:WEB-DL', JSON.stringify(sent));

    await openSeries(page, 'The Old Mill');
    await field(page, 'Season').selectOption('2');
    await visible(page, '.hopparrWaiting').waitFor();
    await ready(page);
    await open();
    await number('S01E02').fill('2');
    await appears('says what is replaced', modal(page).getByText('Replaced in the library: E02, E06', { exact: true }));
    await noErrors(page);
}

/** The library's series, their seasons and episodes. */
async function librarySeries() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openTab(page, 'Series');
    const ground = show(page, 'Common Ground');
    await ground.waitFor();
    check('a row', await ground.innerText().then(text => text.replaceAll('\n', ' ').trim()) === 'Common Ground (2014) 2 seasons 17 episodes 22.1 GiB', await ground.innerText());
    check('one season', await badges(show(page, 'Changing Winds')) === '1 season|2 episodes|2.6 GiB', await badges(show(page, 'Changing Winds')));
    check('specials are no season', await badges(show(page, 'Only Extras')) === '1 episode|1.3 GiB', await badges(show(page, 'Only Extras')));
    check('50 at first', await visible(page, '.hopparrLibrarySeries').count() === 50);
    check('HTML stays text', await page.title() !== 'hacked' && await visible(page, '.hopparrLibrarySeries').locator('img[src="x"]').count() === 0);
    await shot(page, 'series-library-en');
    await toggle(ground, 'Common Ground');
    await season(ground, 'Season 1').waitFor();
    check('its seasons', await ground.locator('.hopparrSeasonName').allInnerTexts().then(texts => texts.join()) === 'Specials,Season 1,Season 2');
    const first = season(ground, 'Season 1');
    check('episodes, resolution and size of a season', await badges(first) === '8 episodes|720p|10.4 GiB', await badges(first));
    await appears('languages, and which are not everywhere', first.getByText('Audio: English, Hungarian (7/8)', { exact: true }));
    check('specials can\'t be searched', await names(season(ground, 'Specials')).then(text => text.endsWith('Remove') && !text.includes('Search')));
    check('no episodes yet', await ground.locator('.hopparrVersion').count() === 0);
    const lines = await first.locator('.hopparrSeasonName, .hp-badge, .hopparrTitleRow > .hopparrButtons').evaluateAll(nodes => nodes.map(node => node.getBoundingClientRect()).map(box => box.y + box.height / 2));
    check('all on one line', Math.max(...lines) - Math.min(...lines) < 3, lines.join());
    await toggle(first, 'Season 1');
    check('its episodes', await first.locator('.hopparrVersion').count() === 8);
    const second = episode(first, 'E02 · Chapter 2');
    for (const fact of ['720p', '1.3 GiB', 'Audio: Hungarian, English', 'Subtitles: Hungarian', 'Link to a download', '/media/series/Common Ground/Season 01/Common Ground S01E02.mkv'])
        await appears(`fact: ${fact}`, second.getByText(fact, { exact: true }));
    await ground.evaluate(node => window.scrollBy(0, node.getBoundingClientRect().top - 80));
    await shot(page, 'series-seasons-en');
    await toggle(first, 'Season 1');
    check('closed again', await first.locator('.hopparrVersion').count() === 0);
    await toggle(ground, 'Common Ground');
    check('and the series too', await ground.locator('.hopparrSeasonPart').count() === 0);

    // Odd ones.
    const odd = show(page, 'Odd Shapes');
    await toggle(odd, 'Odd Shapes');
    await toggle(odd, 'Season 1');
    await appears('a file with two episodes', episode(odd, 'E01-E02 · Double Bill'));
    await appears('one without a number', episode(odd, 'Unknown episode').getByText('folder is itself a link'));
    check('broken link stands out', await episode(odd, 'E03').locator('.hopparrProblem').getByText('Broken link').count() === 1);
    for (const [name, count] of [['E01-E02', 1], ['E03', 1], ['E04', 0], ['E05', 0], ['Unknown episode', 0]])
        check(`${name}: ${count ? 'can' : 'can\'t'} be removed`, await button(episode(odd, name), 'Remove').count() === count);

    // Searching and sorting.
    await find(page, 'tt0000208');
    await show(page, 'Quiet Engine').waitFor();
    check('found by its IMDb ID', await visible(page, '.hopparrLibrarySeries').count() === 1);
    await find(page, 'nothing like it');
    await appears('no match', visible(page, 'p').getByText('No series in the library has this title'));
    await find(page, 'quiet');
    await toggle(show(page, 'Quiet Engine'), 'Quiet Engine');
    await button(season(show(page, 'Quiet Engine'), 'Season 1'), 'Search').click();
    await ready(page);
    check('leads to the releases of the season', await field(page, 'Season').inputValue() === '1' && await visible(page, 'h2').getByText('Quiet Engine (2013)').count() === 1);
    check('of which the pack is there', await names(release(page, 'Quiet.Engine.S01.1080p')) === 'Remove');
    await page.goBack();
    await appears('the list is as it was', season(show(page, 'Quiet Engine'), 'Season 1'));
    await find(page, 'no such');
    await toggle(show(page, 'No Such Number'), 'No Such Number');
    await button(season(show(page, 'No Such Number'), 'Season 1'), 'Search').click();
    await appears('without a TVDB ID: by its IMDb ID', found(page, 'Common Ground'));
    await openTab(page, 'Series');
    await find(page, '');
    await show(page, 'Common Ground').waitFor();
    await field(page, 'Sort by').selectOption('Newest');
    await page.waitForTimeout(1000);
    check('newest first', (await visible(page, '.hopparrLibrarySeries').first().innerText()).includes('Weekly Courier'));
    await field(page, 'Sort by').selectOption('Title');
    await page.waitForTimeout(500);
    for (const count of [100, 131]) {
        await scrollToEnd(page);
        await page.waitForFunction(count => document.querySelectorAll('.hopparrLibrarySeries').length === count, count, { timeout: 8000 }).then(() => check(`${count} after scrolling`, true), () => check(`${count} after scrolling`, false));
    }
    await noErrors(page);
}

/** Removing seasons and episodes. */
async function seriesDeletion() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openTab(page, 'Series');
    const press = name => modal(page).getByRole('button', { name, exact: true }).click();
    const open = async (title, name) => {
        await find(page, title);
        await show(page, title).waitFor();
        await toggle(show(page, title), title);
        await season(show(page, title), name).waitFor();
        return season(show(page, title), name);
    };

    // A pack that two seasons share.
    let part = await open('Common Ground', 'Season 1');
    await button(part, 'Remove').click();
    await appears('names the season', modal(page).getByRole('heading', { name: 'Delete: Common Ground (2014) · Season 1' }));
    const lists = await modal(page).locator('ul').allInnerTexts();
    check('every file of it', lists[0].split('\n').length === 16 && lists[0].includes('S01E08.hu.srt') && !lists[0].includes('Season 02'));
    await appears('the downloads stay', modal(page).getByText('The downloaded files stay.', { exact: true }));
    check('its torrent, and for how long it has to seed', lists[1] === 'Common.Ground.S01-S03.COMPLETE.720p.BluRay.x264.HUN.ENG-EXAMPLE: still has to seed for 2 days 3 hours', lists[1]);
    check('and what else uses it', lists[2].split('\n').length === 8 && lists[2].split('\n').every(path => path.includes('/Season 02/')), lists[2]);
    check('the title is in view', await modal(page).evaluate(dialog => dialog.scrollTop) === 0);
    check('only the library by default', await modal(page).getByLabel('Only from the library').isChecked());
    await shot(page, 'series-delete-en');
    await modal(page).getByLabel('Also the torrent and its files').check();
    await press('Delete');
    await appears('own confirmation', modal(page).getByRole('heading', { name: 'Really delete all of this?' }));
    check('names everything', (await modal(page).locator('ul').last().innerText()).split('\n').length === 24);
    await press('Back');
    await press('Cancel');
    await closed(page);
    check('cancel deletes nothing', await badges(show(page, 'Common Ground')).then(text => text.startsWith('2 seasons|17 episodes')));

    // One episode; the seasons stay open.
    await toggle(part, 'Season 1');
    await button(episode(part, 'E03 · Chapter 3'), 'Remove').click();
    await appears('names the episode', modal(page).getByRole('heading', { name: 'Delete: Common Ground (2014) · Season 1 · E03 · Chapter 3' }));
    await press('Delete');
    await appears('what was deleted', modal(page).getByRole('heading', { name: 'Deleted' }));
    await press('Close');
    await closed(page);
    await appears('counted at the series', show(page, 'Common Ground').getByText('16 episodes', { exact: true }));
    check('gone from the season, which is still open', await badges(part.locator('.hopparrTitleRow').first()) === '7 episodes|720p|9.1 GiB' && await part.locator('.hopparrVersion').count() === 7, await badges(part.locator('.hopparrTitleRow').first()));

    // With the torrent, which takes the other season with it.
    await button(part.locator('.hopparrTitleRow').first(), 'Remove').click();
    await modal(page).getByLabel('Also the torrent and its files').check();
    await press('Delete');
    await press('Delete all of this');
    await press('Close');
    await closed(page);
    await appears('both seasons are gone', show(page, 'Common Ground').getByText('1 episode', { exact: true }).first());
    check('the specials are left', await show(page, 'Common Ground').locator('.hopparrSeasonName').allInnerTexts().then(texts => texts.join()) === 'Specials');

    // Real files, broken links and what can't be deleted.
    part = await open('The Old Mill', 'Season 2');
    await button(part, 'Remove').click();
    await appears('real files: which data is lost', modal(page).locator('.hp-alert').getByText(/not links to a download: E01, E04\. If you delete them, the data is lost for good/));
    await page.waitForFunction(() => document.activeElement.textContent === 'Cancel', null, { timeout: 3000 }).then(() => check('Enter does not delete', true), () => check('Enter does not delete', false));
    await shot(page, 'series-delete-real-en');
    await press('Cancel');
    await closed(page);
    part = await open('Odd Shapes', 'Season 1');
    await button(part, 'Remove').click();
    await appears('only what can be deleted', modal(page).getByText('S01E03.mkv'));
    check('not the others', !(await modal(page).innerText()).match(/E04|E05|unnumbered/));
    await press('Cancel');
    await closed(page);

    part = await open('Changing Winds', 'Season 1');
    await button(part, 'Remove').click();
    await press('Delete');
    await appears('something changed: nothing was deleted', modal(page).getByText('Nothing was deleted'));
    await appears('a new preview', modal(page).getByText('new-since-then.srt'));
    await press('Delete');
    await press('Close');
    await closed(page);
    await appears('the last season takes the series with it', visible(page, 'p').getByText('No series in the library'));
    part = await open('Locked Shelf', 'Season 1');
    await button(part, 'Remove').click();
    await press('Delete');
    await appears('missing permissions', modal(page).getByText('missing permissions'));
    await press('Cancel');
    await noErrors(page);
}

/** The second profile, the limit in seasons and the alert about missing episodes. */
async function seriesSettings() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openTab(page, 'Quality');
    const switchTo = name => visible(page, '.hopparrSwitch').getByRole('button', { name, exact: true });
    await switchTo('Series').waitFor();
    check('movies first', await switchTo('Movies').getAttribute('aria-pressed') === 'true' && await visible(page, '.hopparrQuality').first().getByLabel('Max. GiB').inputValue() === '10');
    check('nothing about episodes there', await visible(page, 'p').getByText('for one episode').count() === 0);
    await field(page, 'Minimum seeders').fill('4');
    await switchTo('Series').click();
    check('the profile of series', await visible(page, '.hopparrQuality').first().getByLabel('Max. GiB').inputValue() === '2' && await field(page, 'Minimum seeders').inputValue() === '1');
    await appears('sizes are per episode', visible(page, 'p').getByText('for one episode'));
    await shot(page, 'series-quality-en');
    await visible(page, '.hopparrQuality').first().getByLabel('Max. GiB').fill('2.5');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await toast(page, 'saved', 'Saved.');
    let settings = await adminApi(page, 'settings');
    check('only that of series', settings.seriesProfile.qualities[0].maxGiB === 2.5 && settings.profile.qualities[0].maxGiB === 10 && settings.profile.minSeeders === 1);
    await switchTo('Movies').click();
    check('what was typed for movies is kept', await field(page, 'Minimum seeders').inputValue() === '4');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await toast(page, 'saved too', 'Saved.');
    settings = await adminApi(page, 'settings');
    check('and saved beside the other', settings.profile.minSeeders === 4 && settings.seriesProfile.minSeeders === 1 && settings.seriesProfile.qualities[0].maxGiB === 2.5);

    // Copying from the other type, also what is not saved there.
    const cardOf = heading => visible(page, '.hp-card').filter({ has: page.getByRole('heading', { name: heading, exact: true }) });
    const [languages, rules] = [cardOf('Languages, best first'), cardOf('Other rules')];
    const chips = () => languages.locator('.hopparrRank').evaluateAll(rows => rows.map(row => [...row.querySelectorAll('.hopparrChip')].map(chip => chip.firstChild.textContent).join('+')).join('|'));
    const original = await chips();
    check('no copying of qualities', await cardOf('Qualities, best first').getByRole('button', { name: /^Use same/ }).count() === 0);
    await button(languages, 'Add a line').click();
    await languages.locator('.hopparrRank').last().getByLabel('Add…').first().selectOption('de');
    await field(page, 'Minimum seeders').fill('7');
    await field(page, 'Preferred words').fill('imax');
    await field(page, 'Blocked words').fill('cam\nts');
    const changed = await chips();
    await shot(page, 'quality-copy-en');
    await switchTo('Series').click();
    check('the series keep theirs until asked', await chips() === original && await field(page, 'Minimum seeders').inputValue() === '1');
    await button(languages, 'Use same as movies').click();
    check('languages copied, the rest not', await chips() === changed && changed.endsWith('|German') && await field(page, 'Minimum seeders').inputValue() === '1', await chips());
    await button(rules, 'Use same as movies').click();
    check('rules copied', await field(page, 'Minimum seeders').inputValue() === '7' && await field(page, 'Preferred words').inputValue() === 'imax' && await field(page, 'Blocked words').inputValue() === 'cam\nts');
    check('not the qualities', await visible(page, '.hopparrQuality').first().getByLabel('Max. GiB').inputValue() === '2.5');
    check('nothing is saved yet', JSON.stringify(await adminApi(page, 'settings')) === JSON.stringify(settings));
    await languages.locator('.hopparrRank').last().getByLabel('Add…').first().selectOption('fr');
    await button(languages.locator('.hopparrRank').first(), 'Remove').click();
    const seriesOwn = await chips();
    await switchTo('Movies').click();
    check('changing one leaves the other alone', await chips() === changed && seriesOwn !== changed, await chips());
    await button(languages.locator('.hopparrRank').last(), 'Remove').click();
    await switchTo('Series').click();
    check('in both directions', await chips() === seriesOwn, await chips());
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await toast(page, 'copy saved', 'Saved.');
    const copied = await adminApi(page, 'settings');
    check('saved for series only', copied.seriesProfile.minSeeders === 7 && copied.seriesProfile.blockedWords.join() === 'cam,ts' && copied.seriesProfile.languageTiers.at(-1).audio.join() === 'de,fr' && JSON.stringify(copied.profile) === JSON.stringify(settings.profile), JSON.stringify(copied.seriesProfile));
    await switchTo('Movies').click();
    await button(languages, 'Use same as series').click();
    check('movies can copy too', await chips() === seriesOwn, await chips());

    await openTab(page, 'Users');
    await field(page, 'Series').selectOption('Custom');
    await field(page, 'How many seasons').fill('3');
    await field(page, 'In how many days').fill('14');
    await field(page, 'anna: Series').selectOption('Custom');
    await field(page, 'How many seasons').last().fill('8');
    await shot(page, 'series-users-en');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await toast(page, 'limits saved', 'Saved.');
    settings = await adminApi(page, 'settings');
    check('global limit in seasons, none for movies', JSON.stringify(settings.globalSeriesLimit) === '{"seasons":3,"days":14}' && settings.globalLimit === null, JSON.stringify(settings.globalSeriesLimit));
    const own = await adminApi(page, 'users/series-limits');
    check('own limit in seasons', own.length === 1 && own[0].mode === 'Custom' && JSON.stringify(own[0].limit) === '{"seasons":8,"days":7}', JSON.stringify(own));
    check('and none for movies', (await adminApi(page, 'users/limits')).length === 0);
    await page.reload();
    await openTab(page, 'Users');
    await field(page, 'anna: Series').waitFor();
    check('shown again after a reload', await field(page, 'anna: Series').inputValue() === 'Custom' && await field(page, 'How many seasons').last().inputValue() === '8');

    await openTab(page, 'Settings');
    const days = field(page, 'Report a missing episode after this many days');
    check('missing episodes: after a day at first', await days.inputValue() === '1');
    await days.fill('0');
    check('not at once', !await days.evaluate(node => node.validity.valid));
    await days.fill('3');
    await button(formOf(page, 'Discord'), 'Save').click();
    await page.waitForTimeout(1000);
    check('stored', (await adminApi(page, 'settings')).missingEpisodeDays === 3);
    const reconnects = field(page, /^Reconnect to seeds faster/);
    check('the workaround is off at first', !await reconnects.isChecked());
    for (const isOn of [true, false]) {
        await reconnects.setChecked(isOn);
        if (isOn) {
            await formOf(page, 'qBittorrent').scrollIntoViewIfNeeded();
            await shot(page, 'settings-torrents-en');
        }
        await button(formOf(page, 'qBittorrent'), 'Save').click();
        await page.waitForTimeout(1000);
        const stored = await adminApi(page, 'settings');
        check(`turned ${isOn ? 'on' : 'off'}`, stored.addsUnreachablePeer === isOn && stored.missingEpisodeDays === 3);
        await page.reload();
        await openTab(page, 'Settings');
        await reconnects.waitFor();
        check('shown after a reload', await reconnects.isChecked() === isOn);
    }
    await noErrors(page);
}

/** Everything about series on a phone, in Hungarian. */
async function seriesPanelPhone() {
    const page = await login('admin', 'hu-HU', PHONE);
    await openSite(page);
    const fits = async name => {
        const width = await page.evaluate(() => Math.max(document.documentElement.scrollWidth, ...[...document.querySelectorAll('.hp-modal')].map(d => d.getBoundingClientRect().right)));
        check(`${name} fits the screen`, width <= 390, width);
        await shot(page, `series-phone-${name}-hu`);
    };
    const copper = row(page, 'Rézvölgy (2017) · 3. évad');
    await copper.waitFor();
    check('hu: episodes', await badges(copper) === 'Letöltés folyamatban|10 részből 3 megvan', await badges(copper));
    await appears('hu: missing', copper.getByText('Hiányzik: E04, E07-E09'));
    await copper.scrollIntoViewIfNeeded();
    await fits('requests');
    await row(page, 'Egy végeérhetetlenül').scrollIntoViewIfNeeded();
    await fits('requests-long');
    await button(copper, 'Kézi keresés').tap();
    await ready(page);
    await fits('releases');
    await release(page, 'S03E02').scrollIntoViewIfNeeded();
    await fits('releases2');
    await button(visible(page, '.hopparrMovieHeader'), 'Vissza a kereséshez').tap();
    await find(page, 'történetek', 'Cím vagy IMDb-azonosító', 'Keresés');
    await appears('hu: marked as a series', found(page, 'Folyóparti történetek').getByText('Sorozat', { exact: true }));
    await fits('cards');
    await find(page, 'folyó slow', 'Cím vagy IMDb-azonosító', 'Keresés');
    await found(page, 'Folyóparti történetek').waitFor();
    await appears('hu: movies are looked for', visible(page, '.hopparrSearchingCard').getByText('Filmek keresése…'));
    await fits('cards-searching');
    await appears('hu: marked as a movie', found(page, 'Lassú folyó').getByText('Film', { exact: true }));
    await find(page, 'malom', 'Cím vagy IMDb-azonosító', 'Keresés');
    await found(page, 'Az öreg malom').tap();
    await ready(page);
    await field(page, 'Évad').selectOption('2');
    await visible(page, '.hopparrWaiting').waitFor();
    await ready(page);
    await button(release(page, 'S02.1080p'), 'Letöltés').tap();
    await appears('hu: replaced', modal(page).getByText('Lecseréli a könyvtárban: E02-E03, E05-E06'));
    await fits('replace');
    await page.goBack();
    await closed(page);

    await openTab(page, 'Kérések');
    await button(row(page, 'Üvegkert'), 'Fájl kiválasztása').tap();
    await modal(page).locator('.hopparrEpisodeFile').first().waitFor();
    await fits('import');
    await button(modal(page), 'Mégse').tap();
    await closed(page);

    await openTab(page, 'Sorozatok');
    const ground = show(page, 'Common Ground');
    await ground.waitFor();
    check('hu: seasons, episodes, size', await badges(ground) === '2 évad|17 rész|22,1 GiB', await badges(ground));
    await fits('library-list');
    await toggle(ground, 'Common Ground');
    await toggle(ground, '1. évad');
    await ground.locator('.hopparrVersion').first().waitFor();
    await ground.evaluate(node => window.scrollBy(0, node.getBoundingClientRect().top - 70));
    await fits('library');
    await button(season(ground, '1. évad').locator('.hopparrTitleRow').first(), 'Törlés').tap();
    await appears('hu: seeding time', modal(page).getByText('még ennyit kell seedelni: 2 nap 3 óra'));
    await fits('delete');
    await page.goBack();
    await closed(page);
    await openTab(page, 'Minőség');
    await visible(page, '.hopparrSwitch').getByRole('button', { name: 'Sorozatok', exact: true }).tap();
    await fits('quality');
    const same = visible(page, '.hopparrForm').getByRole('button', { name: 'Legyen, mint a filmeknél' });
    check('hu: copied from the movies', await same.count() === 2);
    for (const [i, name] of [[0, 'quality-languages'], [1, 'quality-rules']]) {
        await same.nth(i).evaluate(node => window.scrollBy(0, node.getBoundingClientRect().top - 120));
        await fits(name);
    }
    await openTab(page, 'Felhasználók');
    await field(page, 'anna: Sorozatok').selectOption('Custom');
    await field(page, 'anna: Sorozatok').scrollIntoViewIfNeeded();
    await fits('users');
    await openTab(page, 'Beállítások');
    await formOf(page, 'qBittorrent').scrollIntoViewIfNeeded();
    await fits('settings');
    await noErrors(page);

    // On a desktop in Hungarian, whose names of the tabs are the longest.
    const wide = await login('admin', 'hu-HU', DESKTOP);
    await openSite(wide);
    await row(wide, 'Rézvölgy').waitFor();
    check('hu: all tabs fit a desktop', await visible(wide, '.hopparrTabs').evaluate(tabs => tabs.scrollWidth <= tabs.clientWidth), await visible(wide, '.hopparrTabs').evaluate(tabs => `${tabs.scrollWidth} ${tabs.clientWidth}`));
    await shot(wide, 'series-tabs-hu');
}

/** The views of series in each of Jellyfin's themes. */
async function seriesThemes() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await row(page, 'Copper Valley').waitFor();
    for (const theme of THEMES) {
        await setTheme(page, theme);
        const readable = async (part, scope = '#hopparrPanel') => {
            await page.waitForTimeout(400); // Colors change gradually.
            let faint = await faintTexts(page, scope);
            // Jellyfin's own white on blue.
            if (theme === 'appletv') faint = faint.filter(({ className }) => !/hp-btn-primary|playlist_add_check/.test(className));
            check(`${theme}: ${part}`, faint.length === 0, JSON.stringify(faint));
            await shot(page, `series-theme-${theme}-${part}`);
        };
        await openTab(page, 'Requests');
        await row(page, 'Copper Valley').scrollIntoViewIfNeeded();
        await readable('requests');
        await button(row(page, 'Glass Orchard'), 'Choose the file').click();
        await modal(page).locator('.hopparrEpisodeFile').first().waitFor();
        await modal(page).locator('.hopparrEpisodeFile input').first().fill('6');
        await readable('import', '.hp-modal');
        await button(modal(page), 'Cancel').click();
        await closed(page);
        await button(row(page, 'Copper Valley'), 'Search manually').click();
        await ready(page);
        await readable('releases');
        await openTab(page, 'Series');
        await show(page, 'Common Ground').waitFor();
        if (await show(page, 'Common Ground').locator('.hopparrSeasonPart').count() === 0) {
            await toggle(show(page, 'Common Ground'), 'Common Ground');
            await toggle(show(page, 'Common Ground'), 'Season 1');
        }
        await show(page, 'Common Ground').locator('.hopparrVersion').first().scrollIntoViewIfNeeded();
        await readable('library');
        await openTab(page, 'Quality');
        await visible(page, '.hopparrSwitch').getByRole('button', { name: 'Series' }).click();
        await readable('quality');
        await openTab(page, 'Users');
        await field(page, 'anna: Series').selectOption('Custom');
        await readable('users');
    }
    await noErrors(page);
}

export const seriesScenarios = {
    seriesRequests, seriesRequestsLong, seriesSearch, seriesDownload, seriesImport, librarySeries, seriesDeletion, seriesSettings, seriesPanelPhone, seriesThemes,
};
