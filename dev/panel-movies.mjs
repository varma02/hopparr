// The scenarios of panel-check.mjs about the tab Movies and the pages of the movies.
import { appears, check, DESKTOP, login, noErrors, PHONE, shot } from './browser.mjs';
import {
    button, closed, closeSearch, field, file, find, fitsPhone, found, header, modal, openMedia, openPanel, openSite, openTab, place, ready, release, row, scrollToEnd, search,
    spinner, STUB, toast, visible,
} from './panel.mjs';

const cards = page => visible(page, '.hopparrMovie');
const press = (page, name) => modal(page).getByRole('button', { name, exact: true }).click();

/** The grid. */
async function movies() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    check('no tab for the manual search', await page.locator('.hopparrTabs').getByText('Manual search').count() === 0);
    await openTab(page, 'Movies');
    const plain = found(page, 'A Plain Link');
    await appears('posters', plain);
    check('title and year below', await plain.locator('.hopparrRowTitle').innerText() === 'A Plain Link' && await plain.locator('.hopparrMuted').innerText() === '2019');
    const [picture, size] = await Promise.all([plain.locator('.hopparrThumb'), plain.locator('.hopparrPosterSize')].map(part => part.boundingBox()));
    check('the size in the top right corner', await plain.locator('.hopparrPosterSize').innerText() === '9 GiB'
        && size.y - picture.y < 12 && picture.x + picture.width - size.x - size.width < 12 && size.y >= picture.y, JSON.stringify([picture, size]));
    check('of all versions', await found(page, 'Two Cuts').locator('.hopparrPosterSize').innerText() === '14 GiB');
    check('none when it is unknown', await found(page, 'Broken Compass').locator('.hopparrPosterSize').count() === 0);
    check('several beside each other', await cards(page).evaluateAll(all => all[0].getBoundingClientRect().top === all[1].getBoundingClientRect().top));
    check('a hostile title stays text', await page.title() !== 'hacked' && await cards(page).locator('img[src="x"]').count() === 0);
    await shot(page, 'panel-movies-en');

    const first = () => cards(page).first().innerText();
    const byTitle = await first();
    await field(page, 'Sort by').selectOption('TitleDescending');
    await page.waitForTimeout(1000);
    check('sorted the other way at once', await first() !== byTitle, await first());
    await field(page, 'Sort by').selectOption('Newest');
    await page.waitForTimeout(1000);
    const years = (await cards(page).locator('.hopparrMuted').allInnerTexts()).map(Number).filter(Boolean);
    check('newest first', years.length > 40 && years.every((year, i) => i === 0 || years[i - 1] >= year), years.join());
    await field(page, 'Sort by').selectOption('Title');
    await find(page, 'tt7777777');
    await found(page, 'Home Recording').waitFor().catch(() => {});
    check('found by its IMDb ID', await cards(page).count() === 1);
    await find(page, 'nothing like it');
    await appears('no match', visible(page, 'p').getByText('No movie in the library has this title'));

    // Also TMDB.
    const everywhere = page.locator('#hopparrPanel').getByLabel('Also search TMDB');
    check('not by default', !await everywhere.isChecked());
    const calls = [];
    page.on('request', request => { if (/Admin\/movies\?/.test(request.url())) calls.push(request.url()); });
    await find(page, 'summer');
    await found(page, 'Old Summer').waitFor();
    check('only the library', await cards(page).count() === 1 && calls.length === 0);
    await everywhere.check();
    await appears('at once when it is turned on', visible(page, 'h2').getByText('Not in the library', { exact: true }));
    await appears('unreleased movies are found', found(page, 'Next Summer'));
    const heading = await visible(page, 'h2').getByText('Not in the library').boundingBox();
    check('below the library', (await found(page, 'Old Summer').boundingBox()).y < heading.y && (await found(page, 'Next Summer').boundingBox()).y > heading.y);
    check('what the library has is there once', await found(page, 'Old Summer').count() === 1);
    check('they have no size', await found(page, 'Next Summer').locator('.hopparrPosterSize').count() === 0);
    await shot(page, 'panel-cards-en');
    await find(page, 'nothing like it');
    await appears('neither has it', visible(page, 'p').getByText('TMDB found no other movie.'));
    await appears('and the library says so, too', visible(page, 'p').getByText('No movie in the library has this title'));
    await find(page, 'harbor slow');
    await appears('the library does not wait', visible(page, 'p').getByText('No movie in the library has this title'), 2000);
    check('while TMDB is asked', await visible(page, '.hp-loading').count() === 1);
    await find(page, 'summer');
    await found(page, 'Next Summer').waitFor();
    await page.waitForTimeout(3000);
    check('a late answer is dropped', await found(page, 'Winter Harbor').count() === 0 && await found(page, 'Next Summer').count() === 1);
    // The library can know it by another title.
    await page.route(/Admin\/movies\?/, route => route.fulfill({ json: [{ tmdbId: 8, title: 'Another Title', originalTitle: 'Another Title', year: 1999, posterUrl: null, isInLibrary: true }] }));
    await find(page, 'another');
    await appears('one that Jellyfin has under another title', found(page, 'Another Title'));
    check('is not said to be missing', (await found(page, 'Another Title').boundingBox()).y < (await visible(page, 'h2').getByText('Not in the library').boundingBox()).y);
    await page.unroute(/Admin\/movies\?/);
    await page.route(/Admin\/movies\?/, route => route.fulfill({ status: 503, json: { code: 'ServiceUnavailable' } }));
    await find(page, 'summer');
    await appears('TMDB is down', visible(page, 'p').getByText('isn\'t answering'));
    check('the library is there all the same', await found(page, 'Old Summer').count() === 1);
    await page.unroute(/Admin\/movies\?/);

    await everywhere.uncheck();
    await page.request.post(`${STUB}/empty/true`);
    await find(page, '');
    await appears('empty library', visible(page, 'p').getByText('Jellyfin has no movies yet'));
    noErrors(page);
}

/** The page of a movie, and its files. */
async function moviePage() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openMedia(page, 'Movies', 'Old Summer');
    for (const text of ['Old Summer (1999)', 'Added to the library a moment ago.', '1 hour 44 minutes', 'Drama, Crime', '1080p', '9 GiB', 'Audio: Hungarian, English', 'Subtitles: Hungarian', '/media/movies/Old Summer (1999)'])
        await appears(`says: ${text}`, header(page).getByText(text, { exact: true }));
    check('IDs, with links', await header(page).locator('a').evaluateAll(links => links.map(link => `${link.innerText} ${link.href}`).join())
        === 'IMDb: tt0000008 https://www.imdb.com/title/tt0000008,TMDB: 8 https://www.themoviedb.org/movie/8', await header(page).locator('a').evaluateAll(links => links.map(link => `${link.innerText} ${link.href}`).join()));
    const idTops = await header(page).locator('a').evaluateAll(links => links.map(link => link.getBoundingClientRect().top));
    check('which have a line of their own', new Set(idTops).size === 1
        && await header(page).locator('.hopparrFact:not(a)').evaluateAll((facts, top) => facts.every(fact => fact.getBoundingClientRect().bottom <= top), idTops[0]), idTops.join());
    check('no button leads back, the tab and the arrow do', await header(page).getByRole('button').count() === 3);
    check('with the poster', await header(page).locator('.hopparrThumb > img').evaluate(image => image.naturalWidth > 0));
    const actions = header(page).locator('.hopparrButtons');
    check('three buttons', (await actions.getByRole('button').allInnerTexts()).map(text => text.split('\n').at(-1)).join() === 'Import from existing download,Manual search,Remove');
    check('every file', await visible(page, '.hopparrFile').count() === 3 && await button(visible(page, '.hopparrFile'), 'Delete').count() === 3);
    for (const fact of ['1080p', '9 GiB', 'Audio: Hungarian, English', 'Subtitles: Hungarian', 'Link to a download'])
        await appears(`fact: ${fact}`, file(page, '.mkv').getByText(fact, { exact: true }));
    await appears('small ones have a size', file(page, 'poster.jpg').getByText('0.4 MiB', { exact: true }));
    await shot(page, 'panel-movie-en');
    await page.goBack();
    await appears('back at the grid', found(page, 'Old Summer'));
    check('with what was typed', await field(page, 'Title or IMDb ID').inputValue() === 'Old Summer');

    const open = title => openMedia(page, 'Movies', title);
    await open('Next Summer');
    check('one that is not in the library has no files', await visible(page, '.hopparrFile').count() === 0 && await button(header(page), 'Remove').count() === 0);
    await appears('and says so', visible(page, 'p').getByText('No files yet', { exact: true }));
    await appears('below the heading', visible(page, 'h2').getByText('Files', { exact: true }));
    await shot(page, 'panel-movie-missing-en');
    await open('No Identity');
    await appears('without an ID it says why there is no search', header(page).getByText('Identify it in Jellyfin first'));
    check('but it can be removed', (await actions.getByRole('button').allInnerTexts()).map(text => text.split('\n').at(-1)).join() === 'Remove');
    await open('Broken Compass');
    check('a broken link stands out', await visible(page, '.hopparrFile .hopparrProblem').getByText('Broken link').count() === 1);
    await open('Other Kinds');
    for (const reason of ['no file here any more', 'Outside Hopparr', 'folder is itself a link', 'DVD or Blu-ray folder']) await appears(`says why: ${reason}`, visible(page, '.hopparrFile').getByText(reason));
    check('those can\'t be deleted', await button(file(page, 'Other Kinds (1999) - disc.mkv'), 'Delete').count() === 0);
    await open('onerror');
    check('hostile names stay text', await page.title() !== 'hacked' && await page.locator('#hopparrPanel').locator('img[src="x"], b, i').count() === 0
        && await visible(page, '.hopparrFile').getByText('<i>x</i>').count() === 1);

    // Its releases.
    await open('Two Cuts');
    await button(header(page), 'Manual search').click();
    await ready(page);
    const owned = search(page).locator('.hopparrOwned');
    check('both versions are marked', await owned.count() === 2 && await owned.getByText('Already in the library').count() === 2);
    check('with a remove button in place of the download', await button(owned, 'Remove').count() === 2 && await button(owned, 'Download').count() === 0);
    check('the others can be downloaded', await button(search(page).locator('.hopparrRelease'), 'Download').count() === 37);
    await button(owned.last(), 'Remove').click();
    await appears('the deletion dialog, for that version', modal(page).getByText('Two Cuts (2011) - 720p.hu.srt'));
    await page.keyboard.press('Escape');
    await closed(page);
    check('Escape closes only the upper dialog', await owned.count() === 2);
    await button(owned.last(), 'Remove').click();
    await press(page, 'Delete');
    await press(page, 'Close');
    await closed(page);
    await search(page).locator('.hopparrWaiting').waitFor({ state: 'detached' });
    await release(page, 'REMUX').waitFor();
    check('the list is up to date', await owned.count() === 1);
    await closeSearch(page);
    await file(page, '720p').first().waitFor({ state: 'detached' });
    check('and the page', await visible(page, '.hopparrFile').count() === 3);
    await button(header(page), 'Manual search').click();
    await button(release(page, 'REMUX'), 'Download').click();
    await appears('confirmation', modal(page).getByText('too large'));
    await press(page, 'Download');
    await toast(page, 'download started', 'Download started');
    await appears('downloads as another version', row(page, 'Two Cuts').getByText('Another version', { exact: true }));
    check('the dialogs are gone', await search(page).count() === 0);
    noErrors(page);
}

/** Deleting files, and whole movies. */
async function movieDeletion() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    const open = title => openMedia(page, 'Movies', title);
    const startRemoval = async title => {
        await open(title);
        await button(header(page), 'Remove').click();
        await modal(page).getByRole('button', { name: 'Delete', exact: true }).waitFor();
    };
    await open('Two Cuts');
    await button(file(page, 'poster.jpg'), 'Delete').click();
    await appears('names the file', modal(page).getByRole('heading', { name: 'Delete: Two Cuts (2011) · poster.jpg' }));
    check('a picture goes alone', (await modal(page).locator('ul').allInnerTexts()).join() === '/media/movies/Two Cuts (2011)/poster.jpg');
    check('and has no torrent', await modal(page).locator('input[type=radio]').count() === 0);
    await press(page, 'Cancel');
    await closed(page);
    check('cancel deletes nothing', await visible(page, '.hopparrFile').count() === 5);
    await button(file(page, '720p.mkv'), 'Delete').click();
    await appears('a video goes with its subtitles', modal(page).getByText('Two Cuts (2011) - 720p.hu.srt'));
    await appears('the download stays', modal(page).getByText('The downloaded files stay.'));
    await appears('has seeded enough', modal(page).getByText('has seeded long enough'));
    check('only the library by default', await modal(page).getByLabel('Only from the library').isChecked());
    await press(page, 'Delete');
    await appears('deleted', modal(page).getByRole('heading', { name: 'Deleted' }));
    await press(page, 'Close');
    await closed(page);
    await file(page, '720p').first().waitFor({ state: 'detached' });
    check('the page stays, without it', await visible(page, '.hopparrFile').count() === 3 && await header(page).getByText('9 GiB', { exact: true }).count() === 1);

    await button(header(page), 'Remove').click();
    check('everything goes with the movie', (await modal(page).locator('ul').first().innerText()).split('\n').length === 3 && await modal(page).getByText('poster.jpg').count() === 1);
    await press(page, 'Delete');
    await press(page, 'Close');
    await closed(page);
    await appears('back at the grid, without it', visible(page, 'p').getByText('No movie in the library'));

    await startRemoval('Home Recording');
    await appears('real file: data is lost', modal(page).locator('.hp-alert').getByText('lost for good'));
    check('which one', (await modal(page).locator('ul').last().innerText()).endsWith('Home Recording (2008).mkv'));
    await page.waitForFunction(() => document.activeElement.textContent === 'Cancel', null, { timeout: 3000 }).then(() => check('Enter does not delete', true), () => check('Enter does not delete', false));
    await shot(page, 'panel-delete-real-en');
    await press(page, 'Cancel');
    await closed(page);

    // Two movies on one torrent.
    await startRemoval('Double Feature One');
    await appears('seeding time in words', modal(page).getByText('still has to seed for 2 days 3 hours'));
    await appears('only for nCore', modal(page).getByText('means nothing for torrents from elsewhere'));
    await appears('the other movie', modal(page).getByText('Double Feature Two (2003).mkv'));
    await modal(page).getByLabel('Also the torrent and its files').check();
    await shot(page, 'panel-delete-en');
    await press(page, 'Delete');
    await appears('own confirmation', modal(page).getByRole('heading', { name: 'Really delete all of this?' }));
    const losses = await modal(page).innerText();
    check('names everything that is lost', ['Double.Feature.Collection', 'Double Feature One (2001).mkv', 'Double Feature One (2001).hu.srt', 'Double Feature Two (2003).mkv'].every(name => losses.includes(name)), losses);
    await shot(page, 'panel-delete-confirm-en');
    check('Enter goes back here', await page.evaluate(() => document.activeElement.textContent) === 'Back');
    await press(page, 'Back');
    check('going back returns to the harmless choice', await modal(page).getByLabel('Only from the library').isChecked());
    await modal(page).getByLabel('Also the torrent and its files').check();
    await press(page, 'Delete');
    await press(page, 'Delete all of this');
    await appears('deleted', modal(page).getByRole('heading', { name: 'Deleted' }));
    await press(page, 'Close');
    await closed(page);
    await find(page, 'Double Feature');
    await appears('both movies are gone', visible(page, 'p').getByText('No movie in the library'));

    // Something changed since the preview.
    await startRemoval('Changing Tides');
    let posts = 0;
    page.on('request', request => { if (request.method() === 'POST' && /\/deletion(\?|$)/.test(request.url())) posts++; });
    await press(page, 'Delete');
    await appears('new preview after a change', modal(page).getByText('new-since-then.srt'));
    await appears('says that nothing was deleted', modal(page).getByText('Nothing was deleted'));
    await page.waitForTimeout(1500);
    check('no retry by itself', posts === 1, posts);
    await press(page, 'Delete');
    await appears('deleted after accepting the new one', modal(page).getByRole('heading', { name: 'Deleted' }));
    await press(page, 'Close');
    await closed(page);
    await startRemoval('Locked Door');
    await press(page, 'Delete');
    await appears('missing permissions', modal(page).getByText('missing permissions'));
    await press(page, 'Cancel');
    await closed(page);
    noErrors(page);
}

/** The movies are loaded while scrolling. */
async function longMovies() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await openTab(page, 'Movies');
    const all = cards(page);
    const starts = [];
    page.on('request', request => { if (/library\/movies\?/i.test(request.url())) starts.push(Number(new URL(request.url()).searchParams.get('start'))); });
    const loaded = async (name, count) => {
        await page.waitForFunction(count => document.querySelectorAll('.hopparrMovie').length === count, count, { timeout: 8000 }).catch(() => {});
        check(name, await all.count() === count, await all.count());
    };
    await loaded('50 at first', 50);
    await page.waitForTimeout(1000);
    check('no more while the end is far away', await all.count() === 50);

    // The next page is slow, then fails, then works.
    let answer = route => new Promise(resolve => setTimeout(resolve, 1500)).then(() => route.fulfill({ status: 502, body: '' }));
    await page.route(/library\/movies\?.*start=50/i, route => answer(route));
    await scrollToEnd(page);
    await appears('a spinner while loading', spinner(page), 1000);
    await appears('a failure is shown at the end', visible(page, '.hopparrListEnd').getByText('can\'t be reached'));
    check('the loaded ones stay', await all.count() === 50);
    await shot(page, 'panel-movies-failed-en');
    answer = route => route.continue();
    const before = await place(page, '.hopparrMovie');
    await button(visible(page, '.hopparrListEnd'), 'Try again').click();
    await loaded('trying again loads the next ones', 100);
    check('without a jump', await place(page, '.hopparrMovie') === before, `${before} -> ${await place(page, '.hopparrMovie')}`);
    check('only that page was loaded again', starts.join() === '50,50', starts.join());
    await scrollToEnd(page);
    await loaded('to the last one', 133);
    await scrollToEnd(page);
    await page.waitForTimeout(1000);
    check('and then no more', starts.at(-1) === 100 && await visible(page, '.hopparrListEnd').count() === 0, starts.join());
    const titles = await all.locator('.hopparrRowTitle').allInnerTexts();
    check('each once', new Set(titles).size === 133);

    // To a movie in the middle, and back.
    const chosen = found(page, 'Shelf Filler 060');
    await chosen.evaluate(node => window.scrollBy(0, node.getBoundingClientRect().top - 400));
    await page.waitForTimeout(300);
    const [atTop, kept, loads] = [await place(page, '.hopparrMovie'), await chosen.elementHandle(), starts.length];
    await chosen.click();
    await header(page).waitFor();
    check('its page starts at the top', await page.evaluate(() => window.scrollY) < 100, await page.evaluate(() => window.scrollY));
    await page.goBack();
    await chosen.waitFor();
    await page.waitForTimeout(500);
    check('back where the grid was left', await place(page, '.hopparrMovie') === atTop, `${atTop} -> ${await place(page, '.hopparrMovie')}`);
    check('nothing was loaded for that', starts.length === loads && await kept.evaluate(node => node.isConnected));
    await shot(page, 'panel-movies-scrolled-en');

    // A new order starts at the top.
    await field(page, 'Sort by').selectOption('TitleDescending');
    await loaded('a new order starts with the first ones', 50);
    const top = await all.first().evaluate(card => card.getBoundingClientRect().top);
    check('at the top', (await all.first().innerText()).includes('Shelf Filler 120') && top > 0, `${top} ${await all.first().innerText()}`);

    // A hidden tab loads nothing.
    await scrollToEnd(page);
    await loaded('scrolled on', 100);
    await openTab(page, 'Users');
    const count = starts.length;
    await scrollToEnd(page);
    await page.waitForTimeout(1000);
    check('nothing is loaded from another tab', starts.length === count);

    // A screen that is higher than a page of movies.
    await page.setViewportSize({ width: 1360, height: 9000 });
    await openTab(page, 'Movies');
    await find(page, '');
    await loaded('a tall screen is filled without scrolling', 133);
    noErrors(page);
}

async function moviesPhone() {
    const page = await login('admin', 'hu-HU', PHONE);
    await openSite(page);
    await openTab(page, 'Filmek');
    await found(page, 'A Plain Link').waitFor();
    const fits = name => fitsPhone(page, name, `panel-phone-${name}-hu`);
    await fits('movies');
    check('two beside each other', await cards(page).evaluateAll(all => all[0].getBoundingClientRect().top === all[1].getBoundingClientRect().top && all[2].getBoundingClientRect().top > all[0].getBoundingClientRect().top));
    const open = async title => {
        await openTab(page, 'Filmek');
        await find(page, title, 'Cím vagy IMDb-azonosító', 'Keresés');
        await found(page, title).tap();
        await header(page).waitFor();
    };
    await open('onerror');
    await fits('movie-long');
    await open('Double Feature One');
    await fits('movie');
    await visible(page, '.hopparrFile').last().scrollIntoViewIfNeeded();
    await fits('movie-files');
    await button(header(page), 'Törlés').tap();
    await appears('seeding time', modal(page).getByText('még ennyit kell seedelni: 2 nap 3 óra'));
    await fits('delete');
    await modal(page).getByLabel('A torrentet és a fájljait is').check();
    await modal(page).getByRole('button', { name: 'Törlés', exact: true }).tap();
    await appears('confirmation', modal(page).getByText('Törlöm mindezt'));
    await fits('delete-confirm');
    await page.goBack();
    await closed(page).then(() => check('phone "back" closes the dialog', true));
    await button(header(page), 'Kézi keresés').tap();
    await appears('releases', search(page).locator('.hopparrOwned').getByText('Már a könyvtárban van'));
    await fits('versions');
    await page.goBack();
    await search(page).waitFor({ state: 'detached' }).then(() => check('and the search', true));
    check('the page is still there', await header(page).count() === 1);
    noErrors(page);
}

/** A container from before the pages existed. */
async function oldContainer() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await page.route(/Admin\/media\//, route => route.fulfill({ status: 404, body: '' }));
    await openTab(page, 'Movies');
    await found(page, 'A Plain Link').click();
    await appears('says that the container is too old', visible(page, 'p').getByText('needs a newer Hopparr container'));
    await page.unroute(/Admin\/media\//);
    await page.goBack();
    await found(page, 'A Plain Link').click();
    await appears('and tries again the next time', header(page));

    // Its scan finds problems, but tells less about them.
    const item = { itemId: 'a'.repeat(32), kind: 'Movie', title: 'Old Movie', year: 2001, season: null, episode: null, episodeTitle: null, posterItemId: 'a'.repeat(32), tmdbId: 1, imdbId: null, tvdbId: null };
    await page.route(/Admin\/reports\?/, route => route.fulfill({ json: { reports: [{
        report: { id: 'a'.repeat(32), item, problem: 'Quality', message: null, status: 'Open', createdAt: new Date().toISOString() }, reporter: null,
        finding: { numbers: [], files: ['Old.Movie.2001.CAM.mkv'], rejections: ['QualityNotAllowed'] },
    }], hasMore: false } }));
    await openTab(page, 'Problems');
    await appears('problems of an older scan', visible(page, '.hopparrPath').getByText('Old.Movie.2001.CAM.mkv'));
    noErrors(page);
}

/** Answers that come late or not at all, and what changes without the panel. */
async function slowPages() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    const slow = (url, time = 1500) => page.route(url, async route => {
        await new Promise(resolve => setTimeout(resolve, time));
        await route.continue();
    });
    const focused = () => page.evaluate(() => document.activeElement.innerText.split('\n').at(-1));

    // A dialog that was asked for on a page that was left since.
    await openMedia(page, 'Movies', 'Two Cuts');
    await slow(/deletion-preview/);
    await button(header(page), 'Remove').click();
    await page.goBack();
    await found(page, 'Two Cuts').waitFor();
    await page.waitForTimeout(2500);
    check('a late dialog does not open elsewhere', await modal(page).count() === 0 && await found(page, 'Two Cuts').count() === 1);
    check('the card has the focus again', await page.evaluate(() => document.activeElement.classList.contains('hopparrMovie')), await focused());
    await page.unroute(/deletion-preview/);
    await openTab(page, 'Requests');
    await slow(/Admin\/library\/series\//);
    await button(row(page, 'Common Ground (2014) · Season 3'), 'Search manually').click();
    await button(header(page), 'Manual search').click();
    await search(page).first().waitFor();
    await page.waitForTimeout(2500);
    check('one search, although it was asked for twice', await search(page).count() === 1);
    await closeSearch(page);
    await page.unroute(/Admin\/library\/series\//);

    // The search that was asked for from elsewhere fails.
    await openTab(page, 'Requests');
    await page.route(/Admin\/library\/series\//, route => route.fulfill({ status: 503, json: { code: 'ServiceUnavailable' } }));
    await button(row(page, 'Common Ground (2014) · Season 3'), 'Search manually').click();
    await toast(page, 'a search that can\'t open says so', 'isn\'t answering');
    await page.unroute(/Admin\/library\/series\//);

    // The focus goes back to what opened a dialog.
    await openMedia(page, 'Movies', 'Two Cuts');
    await button(header(page), 'Remove').focus();
    await page.keyboard.press('Enter');
    await modal(page).waitFor();
    await page.keyboard.press('Escape');
    await closed(page);
    await page.waitForTimeout(500);
    check('the button has the focus again', await focused() === 'Remove', await focused());

    // The page can't be loaded again after a deletion.
    await button(file(page, 'poster.jpg'), 'Delete').click();
    await press(page, 'Delete');
    await page.route(/Admin\/media\/movies\?/, route => route.fulfill({ status: 503, json: { code: 'ServiceUnavailable' } }));
    await press(page, 'Close');
    await toast(page, 'says that it failed', 'isn\'t answering');
    await page.unroute(/Admin\/media\/movies\?/);
    await page.goBack();
    await found(page, 'Two Cuts').first().click();
    await header(page).waitFor();
    check('and is up to date the next time', await visible(page, '.hopparrFile').count() === 4 && await file(page, 'poster.jpg').count() === 0, await visible(page, '.hopparrFile').count());

    // Jellyfin lists a removed movie for a while.
    await openTab(page, 'Movies');
    const answer = page.waitForResponse(/library\/movies\?.*Two/);
    await find(page, 'Two Cuts');
    const listed = await (await answer).json();
    await found(page, 'Two Cuts').first().click();
    await header(page).waitFor();
    await page.route(/library\/movies\?/, route => route.fulfill({ json: listed }));
    await button(header(page), 'Remove').click();
    await press(page, 'Delete');
    await press(page, 'Close');
    await closed(page);
    await appears('a removed movie is not shown any more', visible(page, 'p').getByText('No movie in the library'));
    check('although Jellyfin still has it', listed.movies.length === 1);
    await page.unroute(/library\/movies\?/);

    // What a download brings shows after a while.
    let loads = 0;
    page.on('request', request => { if (/library\/movies\?/.test(request.url())) loads++; });
    const tabs = async () => {
        await openTab(page, 'Users');
        await openTab(page, 'Movies');
        await page.waitForTimeout(500);
    };
    await tabs();
    check('not loaded again at once', loads === 0, loads);
    await page.evaluate(() => { const now = Date.now; Date.now = () => now() + 60_000; });
    await tabs();
    check('but after a while', loads === 1, loads);
    noErrors(page);
}

export const movieScenarios = { movies, moviePage, movieDeletion, longMovies, moviesPhone, oldContainer, slowPages };
