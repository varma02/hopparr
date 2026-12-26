// The scenarios of panel-check.mjs about the tab Problems.
import { appears, check, DESKTOP, login, noErrors, PHONE, shot } from './browser.mjs';
import { button, closed, fitsPhone, header, ID, modal, openPanel, openTab, search, STUB, toast, visible } from './panel.mjs';

/** Reports a problem as the page's user, and returns the status of the answer. */
const send = (page, itemId, problem, message) => page.evaluate(async body => {
    const headers = { 'Content-Type': 'application/json' };
    ApiClient.setRequestHeaders(headers);
    return (await fetch(ApiClient.getUrl('Hopparr/Reports'), { method: 'POST', headers, body: JSON.stringify(body) })).status;
}, { itemId, problem, message });

/** Needs a freshly started stub. */
async function reports() {
    const page = await login('admin', 'en-US', DESKTOP);
    const count = visible(page, '.hopparrTabs button').filter({ hasText: 'Problems' }).locator('.hopparrCount:not(.hide)');
    const report = title => visible(page, '.hp-list-row').filter({ hasText: title }).first();
    const ids = await page.evaluate(async () => {
        const { Items } = await ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Movie,Episode' });
        return Object.fromEntries(Items.filter(item => item.Type === 'Movie' || item.SeriesName.startsWith('Long Night')).map(item => [item.Type === 'Movie' ? item.Name.split(' (')[0] : item.Type, item.Id]));
    });

    await openPanel(page);
    await page.waitForTimeout(1000);
    check('no number without reports', await count.count() === 0);
    await openTab(page, 'Problems');
    await appears('nothing yet', visible(page, '.hopparrEmpty').getByText('There are no problems.'));
    const statuses = [await send(page, ids['Winter Sun'], 'Audio', 'No Hungarian sound.\nOnly <b>English</b>.'), await send(page, ids.Episode, 'Video', ''), await send(page, ids['Slow River'], 'Other', 'Wrong movie')];
    check('sent', statuses.join() === '200,200,200', statuses.join());
    await appears('new ones appear by themselves', report('Winter Sun').getByText('No Hungarian sound.'));
    check('the message as text', (await report('Winter Sun').innerText()).includes('Only <b>English</b>.'));
    await appears('who reported it', report('Winter Sun').getByText(/Reported by: anna · /));
    check('counted', await count.innerText() === '3');
    check('a movie can be searched, an episode not', await button(report('Winter Sun'), 'Search manually').count() === 1 && await button(report('Long Night'), 'Search manually').count() === 0);
    await page.waitForTimeout(1000);
    await shot(page, 'panel-reports-en');

    await button(report('Winter Sun'), 'Resolve').click();
    await appears('resolved', report('Winter Sun').getByText('Resolved', { exact: true }));
    check('no buttons then', await report('Winter Sun').getByRole('button').count() === 0);
    await button(report('Long Night'), 'Ignore').click();
    await appears('ignored', report('Long Night').getByText('Ignored', { exact: true }));
    check('one left', await count.innerText() === '1');
    check('open ones first', (await visible(page, 'h2').allInnerTexts()).join() === 'Reported by users,Closed');
    await shot(page, 'panel-reports-closed-en');

    // Closed elsewhere in the meantime.
    const headers = { 'X-Hopparr-Secret': 'stub-secret', 'X-Hopparr-Admin': 'true', 'X-Hopparr-User': ID };
    const all = await (await page.request.get('http://127.0.0.1:8080/api/admin/reports?closed=0', { headers })).json();
    await page.evaluate(() => { Object.defineProperty(document, 'hidden', { value: true, configurable: true }); });
    await page.request.post(`http://127.0.0.1:8080/api/admin/reports/${all.reports[0].report.id}/resolve`, { headers });
    await button(report('Slow River'), 'Ignore').click();
    await toast(page, 'closed elsewhere: says so', 'This has changed in the meantime');
    await appears('and shows how it is', report('Slow River').getByText('Resolved', { exact: true }));
    check('no number any more', await count.count() === 0);
    await page.evaluate(() => { delete document.hidden; });

    // The way to another release, and back.
    await send(page, ids['Winter Sun'], 'Subtitles', '');
    await button(report('Winter Sun'), 'Search manually').click();
    // The stand-in's TMDB knows it by another title.
    await appears('leads to the movie\'s releases', search(page).getByRole('heading', { name: 'The Lost Winter' }));
    await page.goBack();
    await search(page).waitFor({ state: 'detached' });
    await page.goBack();
    await appears('and back', button(report('Winter Sun'), 'Resolve'));

    await page.request.post(`${STUB}/reports/120`);
    await visible(page, '.hp-list-row').nth(50).waitFor().then(() => check('closed ones: the first 50', true), () => check('closed ones: the first 50', false));
    for (let i = 0; i < 12 && await visible(page, '.hp-list-row').count() < 124; i++) {
        await visible(page, '.hp-list-row').last().scrollIntoViewIfNeeded();
        await page.waitForTimeout(700);
    }
    check('and the rest while scrolling', await visible(page, '.hp-list-row').count() === 124, await visible(page, '.hp-list-row').count());

    await page.evaluate(() => window.scrollTo(0, 0));
    await page.locator('#hopparrPanel').getByRole('link', { name: /^Winter Sun/ }).first().click();
    await page.waitForURL(url => url.href.replaceAll('-', '').includes(ids['Winter Sun'])).then(() => check('the title leads to the movie', true));
    noErrors(page);
}

/** Needs a freshly started stub. */
async function scan() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await openTab(page, 'Problems');
    const card = visible(page, '.hopparrScan');
    const problem = text => visible(page, '.hp-list-row').filter({ hasText: text });
    const start = button(card, 'Scan the library');
    await appears('what a scan looks for', card.getByText('missing episodes and seasons'));
    check('none before', await card.getByText('Last scan').count() === 0);
    await start.click();
    await appears('it starts', card.getByText('Asking Jellyfin what is in the library'), 3000);
    check('only once', !await start.isVisible());
    await appears('how far it is', card.getByText(/^Checked \d+ of 340…$/), 5000);
    await shot(page, 'panel-scan-running-en');
    await appears('what came out', card.getByText(/^Last scan \(.+\): 8 new, 2 solved\.$/), 8000);
    await appears('and what could not be checked', card.getByText('3 could not be checked'));
    await visible(page, '.hp-list-row').nth(7).waitFor({ timeout: 3000 }).catch(() => {}); // The list needs a moment.
    check('the problems are there without a reload', await visible(page, '.hp-list-row').count() === 8, await visible(page, '.hp-list-row').count());
    check('with a count on the tab', await visible(page, '.hopparrTabs button').filter({ hasText: 'Problems' }).locator('.hopparrCount').innerText() === '8');
    check('missing episodes', /S03[\s\S]*Missing episodes[\s\S]*E04-E06, E09[\s\S]*Found by a scan/.test(await problem('Missing episodes').innerText()), await problem('Missing episodes').innerText());
    check('missing seasons', (await problem('Missing seasons').innerText()).includes('Season 1, Season 2'), await problem('Missing seasons').innerText());
    check('quality, and why', /Winter\.Harbor\.2021\.HDCAM/.test(await problem('Quality').innerText()) && (await problem('Quality').innerText()).includes('quality not in the profile, language not accepted'), await problem('Quality').innerText());
    check('the names as text', (await problem('Wrong title').innerText()).includes('<b>Copper</b>'));
    check('no file: which one', (await problem('No playable file').innerText()).includes('/media/movies/Broken Compass (2014)/Broken Compass (2014).mkv'));
    check('no search without an ID', await button(problem('No playable file'), 'Search manually').count() === 0);
    await page.waitForTimeout(500);
    await shot(page, 'panel-scan-en');

    await button(problem('Missing seasons'), 'Search manually').click();
    await search(page).waitFor();
    await appears('leads to the series', header(page).getByText('Copper Valley'));
    check('and its first missing season', await search(page).getByLabel('Season', { exact: true }).inputValue() === '1');
    await page.goBack();
    await search(page).waitFor({ state: 'detached' });
    await page.goBack();
    await button(problem('Missing episodes'), 'Ignore').click();
    await appears('ignored like any other', problem('Missing episodes').getByText('Ignored', { exact: true }));

    await page.request.post(`${STUB}/scan/LibraryUnavailable`);
    await start.click();
    await appears('says why it stopped', card.getByText('a library or the downloads folder isn\'t available'), 12000);
    noErrors(page);
}

async function reportsPhone() {
    const page = await login('admin', 'hu-HU', PHONE);
    const id = await page.evaluate(async () => (await ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Movie', SearchTerm: 'Winter Sun' })).Items[0].Id);
    await send(page, id, 'Subtitles', 'Két másodperccel késik.');
    await openPanel(page);
    await openTab(page, 'Hibák');
    await appears('hu: report', visible(page, '.hp-list-row').getByText('Két másodperccel késik.'));
    await button(visible(page, '.hopparrScan'), 'Könyvtár ellenőrzése').click();
    await appears('hu: scan', visible(page, '.hopparrScan').getByText(/^Utolsó ellenőrzés \(.+\): 8 új, 2 megoldódott\.$/), 12000);
    await appears('hu: ignore', visible(page, '.hp-list-row').getByRole('button', { name: 'Figyelmen kívül hagyás' }));
    check('fits the screen', await page.evaluate(() => document.documentElement.scrollWidth) <= 390);
    await page.waitForTimeout(800);
    await shot(page, 'panel-reports-phone-hu');
    noErrors(page);
}

/** Needs a freshly started stub. */
async function fixes() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await openTab(page, 'Problems');
    await button(visible(page, '.hopparrScan'), 'Scan the library').click();
    const row = (title, problem) => visible(page, '.hp-list-row').filter({ hasText: title }).filter({ hasText: problem });
    const heading = name => visible(page, '.hopparrGroupHeading').filter({ has: page.getByRole('heading', { name, exact: true }) });
    const sent = async () => (await page.request.get(`${STUB}/fix`)).json();
    await appears('one group for each kind', heading('Wrong title'), 9000);
    check('in their order', (await visible(page, 'h2').allInnerTexts()).join() === 'No playable file,Quality,Wrong title,Missing episodes,Missing seasons,Folder', (await visible(page, 'h2').allInnerTexts()).join());
    check('the scan resolves its own', await button(visible(page, '.hp-list'), 'Resolve').count() === 0);
    check('a wrong title cannot be fixed', await button(row('Copper Valley', 'Wrong title'), 'Fix').count() === 0);
    check('nor what has no ID', await button(row('Broken Compass', 'No playable file'), 'Fix').count() === 0);
    check('nor a blocked folder', await button(row('Home Video', 'Folder'), 'Fix').count() === 0);
    check('and says why', (await row('Home Video', 'Folder').innerText()).includes('This has no folder of its own:'));
    check('old and new names', /Copper\.Valley\.S03\n→ .*tvdbid-201/.test(await row('Copper Valley', 'Folder').innerText()), await row('Copper Valley', 'Folder').innerText());
    check('no "Fix all" for a single one', await button(heading('Quality'), 'Fix all').count() === 0);
    await page.waitForTimeout(500);
    await shot(page, 'panel-fixes-en');

    await button(row('Winter Harbor', 'Quality'), 'Fix').click();
    await modal(page).getByText('is lost for good').waitFor();
    check('the real file, as text', (await modal(page).innerText()).includes('<b>winter</b>.mkv'));
    check('three choices, the first one chosen', await modal(page).getByRole('radio').count() === 3 && await modal(page).getByRole('radio').first().isChecked());
    await shot(page, 'panel-fix-quality-en');
    await modal(page).getByText('Remove it, but keep its torrent seeding').click();
    await button(modal(page), 'Download').click();
    await closed(page);
    check('sent', (await sent()).oldVersions === 'KeepTorrents' && (await sent()).reports.length === 1, JSON.stringify(await sent()));
    await appears('it is being fixed', row('Winter Harbor', 'Quality').getByText('Being fixed', { exact: true }));
    check('without another button for it', await button(row('Winter Harbor', 'Quality'), 'Fix').count() === 0 && await button(row('Winter Harbor', 'Quality'), 'Ignore').count() === 0);

    await button(row('Copper Valley', 'Missing seasons'), 'Fix').click();
    await appears('without a question', row('Copper Valley', 'Missing seasons').getByText('Being fixed', { exact: true }));
    await appears('nothing found', row('Copper Valley', 'Missing seasons').getByText('nCore has nothing that fits.'), 15000);
    check('to be tried again', await button(row('Copper Valley', 'Missing seasons'), 'Fix').count() === 1);
    await appears('the other one is solved', row('Winter Harbor', 'Quality').getByText('Resolved', { exact: true }), 12000);

    await button(row('Winter Harbor', 'Folder'), 'Fix').click();
    await modal(page).getByText('Files that get another name:').waitFor();
    check('only what gets another name', (await modal(page).innerText()).includes('winter.mkv → Winter Harbor (2021) [imdbid-tt0000002] - BluRay-720p.mkv') && !(await modal(page).innerText()).includes('poster.jpg'), await modal(page).innerText());
    await shot(page, 'panel-fix-folder-en');
    await button(modal(page), 'Cancel').click();
    await closed(page);
    check('cancelled', await button(row('Winter Harbor', 'Folder'), 'Fix').count() === 1);

    await button(heading('Folder'), 'Fix all').click();
    await modal(page).getByText('Movies and series whose folders get the right name: 2.').waitFor();
    await button(modal(page), 'Rename').click();
    await closed(page);
    check('both sent', (await sent()).reports.length === 2);
    await appears('how many are left', heading('Folder').getByText('Being fixed: 2'));
    await appears('one has failed', row('Copper Valley', 'Folder').getByText('The last try failed.'), 15000);
    await appears('one is solved', row('Winter Harbor', 'Folder').getByText('Resolved', { exact: true }), 12000);
    noErrors(page);
}

async function fixesPhone() {
    const page = await login('admin', 'hu-HU', PHONE);
    await openPanel(page);
    await openTab(page, 'Hibák');
    await button(visible(page, '.hopparrScan'), 'Könyvtár ellenőrzése').click();
    const heading = visible(page, '.hopparrGroupHeading').filter({ hasText: 'Mappa' });
    await appears('hu: fix all', button(heading, 'Összes javítása'), 9000);
    await heading.scrollIntoViewIfNeeded();
    await fitsPhone(page, 'the list', 'panel-fixes-phone-hu');
    await button(visible(page, '.hp-list-row').filter({ hasText: 'Winter Harbor' }).filter({ hasText: 'Minőség' }).first(), 'Javítás').click();
    await modal(page).getByText('Mi legyen a régi változattal').waitFor();
    await fitsPhone(page, 'the choice', 'panel-fix-quality-phone-hu');
    noErrors(page);
}

export const reportScenarios = { reports, scan, reportsPhone, fixes, fixesPhone };
