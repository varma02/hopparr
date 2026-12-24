// The scenarios of panel-check.mjs about the tab Requests, and the parts of desktopEnglish there.
import { appears, check, DESKTOP, login, noErrors, shot } from './browser.mjs';
import { banner, button, closed, modal, names, openPanel, openSite, openTab, place, row, scrollToEnd, STUB, toast, visible } from './panel.mjs';

/** The first look, and a site that has changed. */
export async function requestsAtFirst(page) {
    await appears('attention: no credentials', banner(page, 'user name and password are not set'));
    await appears('attention: no webhook', banner(page, 'No Discord webhook'));
    await row(page, 'Paper Lanterns').waitFor();
    const order = await visible(page, 'h2').allInnerTexts();
    check('those that need the admin come first', order.join() === 'Needs you,In progress,Denied requests,Finished', order.join());
    check('the tab counts them', await visible(page, '.hopparrCount').innerText() === '10');
    await appears('failure in plain words', row(page, 'Last Tram Home').getByText('not mounted at the same path'));
    await appears('when it can be watched', row(page, 'Nine Bridges').getByText(/^Can be watched in about .*(minutes?|hours?)$/));
    await shot(page, 'panel-requests-en');

    await page.request.post(`${STUB}/site/LayoutChanged`);
    await openTab(page, 'Requests');
    await appears('attention: a changed site, also without credentials', banner(page, 'unexpected page'));
    check('next to the missing credentials', await banner(page, 'user name and password are not set').count() === 1);
    await page.request.post(`${STUB}/site/LoginRequired`);
}

export async function approveAndDeny(page) {
    await button(row(page, 'Paper Lanterns'), 'Approve').click();
    await appears('approved', row(page, 'Paper Lanterns').getByText(/Searching|Downloading/));
    check('no more approve button', await button(row(page, 'Paper Lanterns'), 'Approve').count() === 0);
    await button(row(page, 'Last Tram Home'), 'Deny').click();
    await appears('says who reads the reason', modal(page).getByText('Whoever requested it sees this'));
    await button(modal(page), 'Cancel').click();
    await closed(page);
    check('cancel denies nothing', await button(row(page, 'Last Tram Home'), 'Deny').count() === 1);
    await button(row(page, 'Last Tram Home'), 'Deny').click();
    await modal(page).getByLabel('Reason (optional)').fill('Not for <i>children</i>');
    await shot(page, 'panel-deny-en');
    await button(modal(page), 'Deny').click();
    await closed(page);
    await appears('denied', row(page, 'Last Tram Home').getByText('Denied', { exact: true }));
    await appears('until when it can\'t be requested', row(page, 'Last Tram Home').getByText('Can be requested again from'));
    await appears('with the reason, as text', row(page, 'Last Tram Home').getByText('Reason: Not for <i>children</i>'));
    await button(row(page, 'The Silent Quay'), 'Deny').click();
    await modal(page).waitFor();
    await page.keyboard.press('Escape');
    await closed(page);
}

/** Everything that can be done with a request, besides approving and denying. */
async function requests() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    const group = title => visible(page, '.hp-list').filter({ hasText: title }).evaluate(list => list.previousElementSibling.textContent);

    const bridges = row(page, 'Nine Bridges');
    await bridges.waitFor();
    const reel = row(page, 'The Long Reel');
    check('size as a badge', (await reel.locator('.hp-badge').allInnerTexts()).join() === 'Downloading,17.4 GiB', (await reel.locator('.hp-badge').allInnerTexts()).join());
    await appears('when it can be watched, and the whole download', reel.getByText('Can be watched in about 26 minutes · Download time left: 1 hour 30 minutes', { exact: true }));
    await appears('one that can be watched', row(page, 'Slow River').getByText(/^Can be watched already · Download time left: /));
    const [bar, percent] = [await reel.locator('.hp-progress').boundingBox(), await reel.getByText('12%', { exact: true }).boundingBox()];
    check('percentage at the end of the bar', percent.x > bar.x + bar.width && Math.abs(percent.y + percent.height / 2 - bar.y - bar.height / 2) < 3, JSON.stringify([bar, percent]));
    const [manually, pause, stop] = await Promise.all(['Search manually', 'Pause', 'Stop'].map(name => button(reel, name).boundingBox()));
    check('pause and stop below the search, in one column', pause.y >= manually.y + manually.height && pause.y === stop.y && Math.abs(pause.x - manually.x) < 1
        && Math.abs(stop.x + stop.width - manually.x - manually.width) < 1 && Math.abs(pause.width - stop.width) < 1, JSON.stringify([manually, pause, stop]));
    await reel.scrollIntoViewIfNeeded();
    await shot(page, 'panel-in-progress-en');
    check('what a download offers', await names(bridges) === 'Search manually,Pause,Stop', await names(bridges));
    await button(bridges, 'Pause').click();
    await appears('paused has its own badge', bridges.getByText('Paused', { exact: true }));
    check('in place of the other, without time left', await bridges.getByText(/Downloading|time left|Can be watched in/).count() === 0);
    check('and can be resumed', await names(bridges) === 'Search manually,Resume,Stop');
    await button(bridges, 'Resume').click();
    await appears('resumed', bridges.getByText('Downloading', { exact: true }));
    await button(bridges, 'Stop').click();
    await appears('stopping says what happens', modal(page).getByText('The torrent is removed from qBittorrent. The request then waits for you'));
    const deleteFiles = modal(page).getByLabel('Also delete torrent files');
    check('the files go too by default', await deleteFiles.isChecked());
    await appears('and what keeping them is good for', modal(page).getByText('If you keep them, the same release later continues'));
    await shot(page, 'panel-stop-en');
    await button(modal(page), 'Cancel').click();
    await closed(page);
    check('cancel stops nothing', await button(bridges, 'Stop').count() === 1);
    await button(bridges, 'Stop').click();
    await button(modal(page), 'Stop').click();
    await appears('stopped', bridges.getByText('Stopped', { exact: true }));
    await button(reel, 'Stop').click();
    await modal(page).getByText('Also delete torrent files').click();
    await shot(page, 'panel-stop-keep-en');
    await button(modal(page), 'Stop').click();
    await reel.getByText('Stopped', { exact: true }).waitFor();
    const stops = JSON.stringify(await (await page.request.get(`${STUB}/stops`)).json());
    check('the files were deleted once and kept once', stops === '[{"deleteFiles":true},{"deleteFiles":false}]', stops);
    check('it needs the admin', await group('Nine Bridges') === 'Needs you' && await visible(page, '.hopparrCount').innerText() === '12');
    check('who can do three things', await names(bridges) === 'Search again,Search manually,Deny', await names(bridges));
    await button(bridges, 'Search again').click();
    await appears('searching again', bridges.getByText(/^(Searching|Downloading)$/));
    check('failed can also be searched again', await names(row(page, 'Last Tram Home')) === 'Search again,Search manually,Deny', await names(row(page, 'Last Tram Home')));

    check('denied movies are a group', await group('Closed Gate') === 'Denied requests');
    await shot(page, 'panel-requests2-en');
    await button(row(page, 'Closed Gate'), 'Allow again').click();
    await button(row(page, 'Closed Gate'), 'Allow again').waitFor({ state: 'detached' });
    check('allowed again: only finished', await group('Closed Gate') === 'Finished' && await row(page, 'Closed Gate').getByText('Can be requested again').count() === 0);

    // An import that failed starts at its own torrent.
    const shores = row(page, 'Two Shores');
    check('an import without a torrent has no file to choose', await button(row(page, 'Last Tram Home'), 'Choose the file').count() === 0);
    await button(shores, 'Choose the file').click();
    await appears('its videos', modal(page).getByText('Two.Shores.2010.Part.Two.1080p.mkv'));
    check('with their sizes', (await modal(page).locator('.hopparrChoice').allInnerTexts()).map(text => text.split('\n').at(-1)).join() === '7 GiB,6 GiB,1 GiB');
    check('none is chosen yet', await button(modal(page), 'Use this file').isDisabled());
    await modal(page).getByText('Part.Two').click();
    await shot(page, 'panel-choose-file-en');
    await button(modal(page), 'Use this file').click();
    await toast(page, 'import started', 'goes into the library');
    await appears('the request goes on with it', shores.getByText(/Part\.Two\.1080p\.mkv/));
    check('still on the requests', (await page.locator('.hopparrTabs [aria-current=true]').innerText()).includes('Requests'));
    noErrors(page);
}

/** Finished requests are loaded while scrolling, and polling keeps them. */
async function longRequests() {
    const page = await login('admin', 'en-US', DESKTOP);
    await page.request.post(`${STUB}/finished/120`);
    const asked = [];
    page.on('request', request => { if (/Admin\/requests\?/.test(request.url())) asked.push(Number(new URL(request.url()).searchParams.get('finished'))); });
    await openPanel(page);
    const old = visible(page, '.hopparrRequest').filter({ hasText: 'Old Request' });
    const loaded = async (name, count) => {
        await page.waitForFunction(count => [...document.querySelectorAll('.hopparrRequest')].filter(row => row.innerText.includes('Old Request')).length === count, count, { timeout: 8000 }).catch(() => {});
        check(name, await old.count() === count, await old.count());
    };
    // One of the 50 is not an old one.
    await loaded('50 finished ones at first', 49);
    await page.waitForTimeout(6000);
    check('no more while the end is far away', asked.length > 1 && asked.every(finished => finished === 50), asked.join());
    await scrollToEnd(page);
    await loaded('50 more at the end', 99);
    const [before, kept] = [await place(page, '.hopparrRequest'), await old.nth(60).elementHandle()];
    await page.waitForTimeout(11000);
    check('polling keeps them all', asked.at(-1) === 100 && await old.count() === 99, asked.join());
    check('and the place', await place(page, '.hopparrRequest') === before && await kept.evaluate(node => node.isConnected), `${before} -> ${await place(page, '.hopparrRequest')}`);
    await shot(page, 'panel-requests-scrolled-en');

    await page.route(/Admin\/requests\?/, route => route.fulfill({ status: 502, body: '' }));
    await scrollToEnd(page);
    await appears('a failure is shown at the end', visible(page, '.hopparrListEnd').getByText('can\'t be reached'));
    await page.unroute(/Admin\/requests\?/);
    await loaded('until the next answer', 120);
    await page.waitForTimeout(1000);
    check('and then no more', await visible(page, '.hopparrListEnd').count() === 0);
    await openTab(page, 'Users');
    const count = asked.length;
    await page.waitForTimeout(6000);
    check('a hidden tab does not ask', asked.length === count);
    noErrors(page);
}

export const requestScenarios = { requests, longRequests };
