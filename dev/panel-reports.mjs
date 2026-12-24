// The scenarios of panel-check.mjs about the tab Problems.
import { appears, check, DESKTOP, login, noErrors, PHONE, shot } from './browser.mjs';
import { button, ID, openPanel, openTab, STUB, toast, visible } from './panel.mjs';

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
    await appears('nothing yet', visible(page, '.hopparrEmpty').getByText('Nobody has reported a problem.'));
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
    check('open ones first', (await visible(page, 'h2').allInnerTexts()).join() === 'Open,Closed');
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
    await appears('leads to the movie\'s releases', visible(page, '.hopparrMovieHeader').getByText('Winter Sun'));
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

async function reportsPhone() {
    const page = await login('admin', 'hu-HU', PHONE);
    const id = await page.evaluate(async () => (await ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Movie', SearchTerm: 'Winter Sun' })).Items[0].Id);
    await send(page, id, 'Subtitles', 'Két másodperccel késik.');
    await openPanel(page);
    await openTab(page, 'Hibák');
    await appears('hu: report', visible(page, '.hp-list-row').getByText('Két másodperccel késik.'));
    await appears('hu: ignore', visible(page, '.hp-list-row').getByRole('button', { name: 'Figyelmen kívül hagyás' }));
    check('fits the screen', await page.evaluate(() => document.documentElement.scrollWidth) <= 390);
    await page.waitForTimeout(800);
    await shot(page, 'panel-reports-phone-hu');
    noErrors(page);
}

export const reportScenarios = { reports, reportsPhone };
