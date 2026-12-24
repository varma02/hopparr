// The scenarios of panel-check.mjs about the tab Movies.
import { appears, check, DESKTOP, login, noErrors, PHONE, shot } from './browser.mjs';
import {
    button, closed, field, find, fitsPhone, found, modal, movie, openPanel, openSite, openTab, place, release, row, scrollToEnd, spinner, STUB, visible,
} from './panel.mjs';

async function movies() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    await openTab(page, 'Movies');
    await appears('list', movie(page, 'A Plain Link (2019)'));
    const resolution = title => movie(page, title).locator('.hp-badge').first().innerText();
    check('resolution as releases are named', await resolution('Locked Door') === '720p' && await resolution('Home Recording') === 'SD');
    const middles = await movie(page, 'A Plain Link').locator('.hopparrRowTitle, .hp-badge').evaluateAll(nodes => nodes.map(node => node.getBoundingClientRect()).map(box => box.y + box.height / 2));
    check('badges on the line of the title', middles.length === 3 && Math.max(...middles) - Math.min(...middles) < 3, middles.join());
    check('several versions have their own', await movie(page, 'Two Cuts').locator('.hopparrVersion .hp-badge').count() === 4 && await movie(page, 'Two Cuts').locator('.hopparrTitleRow .hp-badge').count() === 0);
    for (const fact of ['1080p', '9 GiB', 'Audio: Hungarian, English', 'Subtitles: Hungarian', 'Link to a download'])
        await appears(`fact: ${fact}`, movie(page, 'A Plain Link').getByText(fact, { exact: true }));
    await appears('path', movie(page, 'A Plain Link').getByText('/media/movies/A Plain Link (2019)/A Plain Link (2019).mkv'));
    check('broken link stands out', await movie(page, 'Broken Compass').locator('.hopparrProblem').getByText('Broken link').count() === 1);
    check('two versions, each with its buttons', await button(movie(page, 'Two Cuts'), 'Delete').count() === 2);
    const kinds = movie(page, 'Other Kinds');
    check('one search for each movie', await button(movie(page, 'Two Cuts'), 'Search').count() === 1);
    check('the other kinds can\'t be deleted', await kinds.getByRole('button').count() === 1);
    for (const reason of ['no file here any more', 'Outside Hopparr', 'folder is itself a link', 'DVD or Blu-ray folder']) await appears(`says why: ${reason}`, kinds.getByText(reason));
    check('hostile title and path stay text', await page.title() !== 'hacked' && await visible(page, '.hopparrLibraryMovie').locator('img[src="x"], b, i').count() === 0
        && await movie(page, '<b>bold</b>').getByText('<i>x</i>').count() === 1);
    await shot(page, 'panel-movies-en');
    const first = () => visible(page, '.hopparrLibraryMovie').first().innerText();
    const byTitle = await first();
    await field(page, 'Sort by').selectOption('TitleDescending');
    await page.waitForTimeout(1000);
    check('sorted the other way at once', await first() !== byTitle, await first());
    await field(page, 'Sort by').selectOption('Newest');
    await page.waitForTimeout(1000);
    const years = await visible(page, '.hopparrLibraryMovie .hopparrRowTitle').evaluateAll(titles => titles.map(title => Number(title.innerText.match(/\((\d{4})\)/)?.[1])).filter(Boolean));
    check('newest first', years.length > 40 && years.every((year, i) => i === 0 || years[i - 1] >= year), years.join());
    await field(page, 'Sort by').selectOption('Title');
    await find(page, 'tt7777777');
    await movie(page, 'Home Recording').waitFor().catch(() => {});
    check('found by its IMDb ID', await visible(page, '.hopparrLibraryMovie').count() === 1);
    await find(page, 'nothing like it');
    await appears('no match', visible(page, 'p').getByText('No movie in the library has this title'));

    // Search for other versions.
    await find(page, 'no tmdb');
    await button(movie(page, 'No TMDB ID'), 'Search').click();
    await appears('without a TMDB ID: by its IMDb ID', found(page, 'Winter Harbor'));
    check('found one', await visible(page, '.hopparrMovie').count() === 1);
    await openTab(page, 'Movies');
    await find(page, 'no identity');
    await button(movie(page, 'No Identity'), 'Search').click();
    await page.waitForTimeout(1000);
    check('without any ID: by its title', await field(page, 'Title or IMDb ID').inputValue() === 'No Identity');
    await openTab(page, 'Movies');
    await appears('the list is as it was', movie(page, 'No Identity'));
    await find(page, 'two cuts');
    await button(movie(page, 'Two Cuts'), 'Search').click();
    await appears('releases', visible(page, 'h3').getByText('Hopparr could pick these (3)'));
    check('in the manual search tab', (await page.locator('.hopparrTabs [aria-current=true]').innerText()).includes('Manual search'));
    const owned = visible(page, '.hopparrOwned');
    check('both versions are marked', await owned.count() === 2 && await owned.getByText('Already in the library').count() === 2);
    check('with a remove button in place of the download', await button(owned, 'Remove').count() === 2 && await button(owned, 'Download').count() === 0);
    check('the others can be downloaded', await button(visible(page, '.hopparrRelease'), 'Download').count() === 37);
    await owned.last().scrollIntoViewIfNeeded();
    await shot(page, 'panel-versions-en');
    await button(owned.last(), 'Remove').click();
    await appears('the deletion dialog, for that version', modal(page).getByText('Two Cuts (2011) - 720p.hu.srt'));
    await button(modal(page), 'Cancel').click();
    await closed(page);
    check('cancel keeps the list', await owned.count() === 2);
    await button(owned.last(), 'Remove').click();
    await button(modal(page), 'Delete').click();
    await button(modal(page), 'Close').click();
    await closed(page);
    await release(page, 'REMUX').waitFor();
    check('the list is up to date', await owned.count() === 1);
    await button(release(page, 'REMUX'), 'Download').click();
    const confirm = modal(page);
    await appears('confirmation', confirm.getByText('too large'));
    await button(confirm, 'Download').click();
    await appears('downloads as another version', row(page, 'Two Cuts').getByText('Another version', { exact: true }));
    await shot(page, 'panel-extra-en');

    // Delete only from the library.
    await openTab(page, 'Movies');
    await movie(page, 'Two Cuts').waitFor();
    check('the removed version is gone here too', await button(movie(page, 'Two Cuts'), 'Delete').count() === 1);
    const startDeletion = async (title, version = 0) => {
        await find(page, title);
        await button(movie(page, title), 'Delete').nth(version).click();
        await modal(page).getByRole('button', { name: 'Delete', exact: true }).waitFor();
    };
    const press = name => modal(page).getByRole('button', { name, exact: true }).click();
    await startDeletion('Two Cuts');
    await page.keyboard.press('Escape');
    await closed(page).then(() => check('Escape closes the dialog', true));
    await startDeletion('Two Cuts');
    await appears('names the files', modal(page).getByText('Two Cuts (2011) - 1080p.hu.srt'));
    await appears('the download stays', modal(page).getByText('/downloads/Two Cuts (2011)/Two Cuts (2011) - 1080p.mkv'));
    await appears('has seeded enough', modal(page).getByText('has seeded long enough'));
    check('only the library by default', await modal(page).getByLabel('Only from the library').isChecked());
    await press('Cancel');
    await closed(page);
    check('cancel deletes nothing', await button(movie(page, 'Two Cuts'), 'Delete').count() === 1);
    await startDeletion('Two Cuts');
    await press('Delete');
    await appears('shows what was left behind', modal(page).getByText('poster.jpg'));
    await press('Close');
    await closed(page);
    await appears('the last version takes the movie with it', visible(page, 'p').getByText('No movie in the library'));

    // A real file.
    await startDeletion('Home Recording');
    await appears('real file: data is lost', modal(page).locator('.hp-alert').getByText('lost for good'));
    check('no choice without torrents', await modal(page).locator('input[type=radio]').count() === 0);
    await page.waitForFunction(() => document.activeElement.textContent === 'Cancel', null, { timeout: 3000 }).then(() => check('Enter does not delete', true), () => check('Enter does not delete', false));
    await shot(page, 'panel-delete-real-en');
    await press('Cancel');
    await closed(page);

    // Two movies on one torrent.
    await startDeletion('Double Feature One');
    await appears('seeding time in words', modal(page).getByText('still has to seed for 2 days 3 hours'));
    await appears('only for nCore', modal(page).getByText('means nothing for torrents from elsewhere'));
    await appears('the other movie', modal(page).getByText('Double Feature Two (2003).mkv'));
    await modal(page).getByLabel('Also the torrent and its files').check();
    await shot(page, 'panel-delete-en');
    await press('Delete');
    await appears('own confirmation', modal(page).getByRole('heading', { name: 'Really delete all of this?' }));
    const losses = await modal(page).innerText();
    check('names everything that is lost', ['Double.Feature.Collection', 'Double Feature One (2001).mkv', 'Double Feature One (2001).hu.srt', 'Double Feature Two (2003).mkv'].every(name => losses.includes(name)), losses);
    await shot(page, 'panel-delete-confirm-en');
    check('Enter goes back here', await page.evaluate(() => document.activeElement.textContent) === 'Back');
    await press('Back');
    check('going back returns to the harmless choice', await modal(page).getByLabel('Only from the library').isChecked());
    await modal(page).getByLabel('Also the torrent and its files').check();
    await press('Delete');
    await press('Delete all of this');
    await appears('deleted', modal(page).getByRole('heading', { name: 'Deleted' }));
    await press('Close');
    await closed(page);
    await find(page, 'Double Feature');
    await appears('both movies are gone', visible(page, 'p').getByText('No movie in the library'));

    // Something changed since the preview.
    await startDeletion('Changing Tides');
    let posts = 0;
    page.on('request', request => { if (request.method() === 'POST' && request.url().includes('/deletion')) posts++; });
    await press('Delete');
    await appears('new preview after a change', modal(page).getByText('Changing Tides (2016).mkv.new'));
    await appears('says that nothing was deleted', modal(page).getByText('Nothing was deleted'));
    await page.waitForTimeout(1500);
    check('no retry by itself', posts === 1, posts);
    await press('Delete');
    await appears('deleted after accepting the new one', modal(page).getByRole('heading', { name: 'Deleted' }));
    await press('Close');
    await closed(page);
    await startDeletion('Locked Door');
    await press('Delete');
    await appears('missing permissions', modal(page).getByText('missing permissions'));
    await press('Cancel');
    await closed(page);

    await page.request.post(`${STUB}/empty/true`);
    await find(page, '');
    await appears('empty library', visible(page, 'p').getByText('Jellyfin has no movies yet'));
    noErrors(page);
}

/** The movies are loaded while scrolling. */
async function longMovies() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await openTab(page, 'Movies');
    const rows = visible(page, '.hopparrLibraryMovie');
    const starts = [];
    page.on('request', request => { if (/library\/movies\?/i.test(request.url())) starts.push(Number(new URL(request.url()).searchParams.get('start'))); });
    const loaded = async (name, count) => {
        await page.waitForFunction(count => document.querySelectorAll('.hopparrLibraryMovie').length === count, count, { timeout: 8000 }).catch(() => {});
        check(name, await rows.count() === count, await rows.count());
    };
    await loaded('50 at first', 50);
    await page.waitForTimeout(1000);
    check('no more while the end is far away', await rows.count() === 50);

    // The next page is slow, then fails, then works.
    let answer = route => new Promise(resolve => setTimeout(resolve, 1500)).then(() => route.fulfill({ status: 502, body: '' }));
    await page.route(/library\/movies\?.*start=50/i, route => answer(route));
    await scrollToEnd(page);
    await appears('a spinner while loading', spinner(page), 1000);
    await appears('a failure is shown at the end', visible(page, '.hopparrListEnd').getByText('can\'t be reached'));
    check('the loaded ones stay', await rows.count() === 50);
    await shot(page, 'panel-movies-failed-en');
    answer = route => route.continue();
    const before = await place(page, '.hopparrLibraryMovie');
    await button(visible(page, '.hopparrListEnd'), 'Try again').click();
    await loaded('trying again loads the next ones', 100);
    check('without a jump', await place(page, '.hopparrLibraryMovie') === before, `${before} -> ${await place(page, '.hopparrLibraryMovie')}`);
    check('only that page was loaded again', starts.join() === '50,50', starts.join());
    await scrollToEnd(page);
    await loaded('to the last one', 133);
    await scrollToEnd(page);
    await page.waitForTimeout(1000);
    check('and then no more', starts.at(-1) === 100 && await visible(page, '.hopparrListEnd').count() === 0, starts.join());
    const titles = await rows.locator('.hopparrRowTitle').allInnerTexts();
    check('each once', new Set(titles).size === 133);

    // Deleting one in the middle.
    const doomed = movie(page, 'Shelf Filler 060');
    await doomed.evaluate(node => window.scrollBy(0, node.getBoundingClientRect().top - 400));
    const [atTop, kept] = [await place(page, '.hopparrLibraryMovie'), await movie(page, 'Shelf Filler 059').elementHandle()];
    await button(doomed, 'Delete').click();
    await button(modal(page), 'Delete').click();
    await button(modal(page), 'Close').click();
    await closed(page);
    await loaded('one less after a deletion', 132);
    check('the list has not moved', await place(page, '.hopparrLibraryMovie') === atTop && await kept.evaluate(node => node.isConnected), `${atTop} -> ${await place(page, '.hopparrLibraryMovie')}`);
    await shot(page, 'panel-movies-scrolled-en');

    // A new search or order starts at the top.
    await field(page, 'Sort by').selectOption('TitleDescending');
    await loaded('a new order starts with the first ones', 50);
    const top = await rows.first().evaluate(row => row.getBoundingClientRect().top);
    check('at the top', (await rows.first().innerText()).includes('Shelf Filler 120') && top > 0, `${top} ${await rows.first().innerText()}`);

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
    await loaded('a tall screen is filled without scrolling', 100);
    noErrors(page);
}

async function moviesPhone() {
    const page = await login('admin', 'hu-HU', PHONE);
    await openSite(page);
    await openTab(page, 'Filmek');
    await movie(page, 'A Plain Link').waitFor();
    const fits = name => fitsPhone(page, name, `panel-phone-${name}-hu`);
    await fits('movies');
    await movie(page, '<b>bold</b>').scrollIntoViewIfNeeded();
    await fits('movies2');
    const [title, badge] = [await movie(page, 'onerror').locator('.hopparrRowTitle').boundingBox(), await movie(page, 'onerror').locator('.hp-badge').first().boundingBox()];
    check('badges wrap below a title that is too long', badge.y >= title.y + title.height, JSON.stringify([title, badge]));
    await button(movie(page, 'Double Feature One'), 'Törlés').tap();
    await appears('seeding time', modal(page).getByText('még ennyit kell seedelni: 2 nap 3 óra'));
    await fits('delete');
    await modal(page).getByLabel('A torrentet és a fájljait is').check();
    await modal(page).getByRole('button', { name: 'Törlés', exact: true }).tap();
    await appears('confirmation', modal(page).getByText('Törlöm mindezt'));
    await fits('delete-confirm');
    await page.goBack();
    await closed(page).then(() => check('phone "back" closes the dialog', true));
    await button(movie(page, 'Double Feature One'), 'Keresés').tap();
    await appears('releases', visible(page, '.hopparrOwned').getByText('Már a könyvtárban van'));
    await visible(page, '.hopparrOwned').scrollIntoViewIfNeeded();
    await fits('versions');
    noErrors(page);
}

export const movieScenarios = { movies, longMovies, moviesPhone };
