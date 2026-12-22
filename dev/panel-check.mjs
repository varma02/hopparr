// Checks the admin panel against the test server from dev/test-server.sh, like browser-check.mjs. Run one scenario at a time:
//   podman run --rm --pod hopparr-plugin-test --security-opt label=disable -v "$PWD/dev/.run/node:/n" -v "$PWD/dev:/d" \
//     mcr.microsoft.com/playwright:v1.66.1-noble node /d/panel-check.mjs desktopEnglish
// desktopEnglish, phoneHungarian, movies and moviesPhone each need a freshly started stub; containerDown needs it stopped.
import { api, appears, BASE, check, DESKTOP, finish, login, PHONE, shot } from './browser.mjs';

const STUB = 'http://127.0.0.1:8080/stub';
const ID = '00000000-0000-0000-0000-000000000001';
const PASSWORD = 'n0t-a-real-password';
const visible = (page, selector) => page.locator(`#hopparrPanel:not(.hide) ${selector}:visible`);
const row = (page, title) => visible(page, '.hopparrRequest').filter({ hasText: title });
const button = (scope, name) => scope.getByRole('button', { name, exact: true }).and(scope.locator(':visible'));
const field = (page, label) => page.locator('#hopparrPanel').getByLabel(label, { exact: true }).and(page.locator(':visible'));
const formOf = (page, heading) => page.locator('#hopparrPanel .hopparrForm').filter({ has: page.getByRole('heading', { name: heading, exact: true }) });
const banner = (page, text) => page.locator('#hopparrPanel .hopparrAttention').filter({ hasText: text });
const modal = page => page.locator('.hp-modal.opened');
const openTab = (page, name) => page.locator('.hopparrTabs').getByRole('button', { name, exact: true }).click();

async function openPanel(page) {
    await page.goto(`${BASE}/web/#/configurationpage?name=Hopparr`);
    await visible(page, '.hopparrTabs').waitFor();
}

async function toast(page, name, text) {
    await page.waitForFunction(text => window.toasts.some(toast => toast.includes(text)), text, { timeout: 12000 })
        .then(() => check(name, true), async () => check(name, false, await page.evaluate(() => window.toasts.join(' | '))));
    await page.evaluate(() => { window.toasts.length = 0; });
}

async function desktopEnglish() {
    const page = await login('admin', 'en-US', DESKTOP);
    await page.evaluate(() => { location.hash = '#/dashboard'; });
    await page.locator('a[href*="configurationpage?name=Hopparr"]').click();
    await appears('opens from the dashboard menu', visible(page, '.hopparrTabs'));

    await appears('attention: no credentials', banner(page, 'user name and password are not set'));
    await appears('attention: no webhook', banner(page, 'No Discord webhook'));
    await row(page, 'Paper Lanterns').waitFor();
    const order = await visible(page, 'h2').allInnerTexts();
    check('those that need the admin come first', order.join() === 'Needs you,In progress,Finished', order.join());
    check('the tab counts them', await visible(page, '.hopparrCount').innerText() === '3');
    await appears('failure in plain words', row(page, 'Last Tram Home').getByText('not mounted at the same path'));
    await appears('ETA', row(page, 'Nine Bridges').getByText(/Time left: .*minutes?/));
    await shot(page, 'panel-requests-en');

    await page.request.post(`${STUB}/site/LayoutChanged`);
    await openTab(page, 'Requests');
    await appears('attention: a changed site, also without credentials', banner(page, 'unexpected page'));
    check('next to the missing credentials', await banner(page, 'user name and password are not set').count() === 1);
    await page.request.post(`${STUB}/site/LoginRequired`);

    // Settings, with the errors on the way.
    await button(row(page, 'The Silent Quay'), 'Search manually').click();
    await appears('manual search without a login says so', visible(page, 'p').getByText('nCore needs a new login first'));
    await banner(page, 'user name').click();
    await appears('attention opens the settings', formOf(page, 'nCore login'));
    await button(formOf(page, 'nCore login'), 'Log in').click();
    await toast(page, 'login before credentials', 'Save the nCore user name and password first');
    await field(page, 'User name').fill('tester');
    await field(page, 'Password').fill(PASSWORD);
    await button(formOf(page, 'nCore'), 'Save').click();
    await toast(page, 'credentials saved', 'Saved.');
    check('password field is emptied', await field(page, 'Password').inputValue() === '');
    check('password is never returned', !(await api(page, 'Hopparr/Admin/site')).body.includes(PASSWORD));
    await appears('attention: login needed', banner(page, 'nCore needs a new login'));
    await field(page, '2FA code').fill('111111');
    await button(formOf(page, 'nCore login'), 'Log in').click();
    await toast(page, 'wrong code', 'nCore refused the login');
    await field(page, '2FA code').fill('123456');
    await button(formOf(page, 'nCore login'), 'Log in').click();
    await toast(page, 'logged in', 'Logged in to nCore');
    await banner(page, 'nCore').waitFor({ state: 'detached' }).then(() => check('attention is gone', true));
    check('no test message without a webhook', await button(formOf(page, 'Discord'), 'Send a test message').isDisabled());
    await field(page, 'Webhook address').fill('https://example.com/hook');
    await button(formOf(page, 'Discord'), 'Save').click();
    await toast(page, 'other hosts refused', 'isn\'t valid');
    await field(page, 'Webhook address').fill('https://discord.com/api/webhooks/1/abc');
    await button(formOf(page, 'Discord'), 'Save').click();
    await toast(page, 'webhook saved', 'Saved.');
    await button(formOf(page, 'Discord'), 'Send a test message').click();
    await toast(page, 'test message', 'Test message sent');
    await button(formOf(page, 'Discord'), 'Save').click();
    check('an empty webhook is not sent', JSON.parse((await api(page, 'Hopparr/Admin/discord')).body).isWebhookSet);
    check('messages are Hungarian at first', await field(page, 'Language of the messages').inputValue() === 'hu');
    await page.evaluate(() => { window.toasts.length = 0; });
    await field(page, 'Language of the messages').selectOption('en');
    await toast(page, 'message language saved at once', 'Saved.');
    check('and stored', JSON.parse((await api(page, 'Hopparr/Admin/settings')).body).alertLanguage === 'en');
    await field(page, 'Search again after this many hours').fill('12');
    await button(formOf(page, 'Automatic search'), 'Save').click();
    await toast(page, 'retry interval saved', 'Saved.');
    const denial = field(page, 'Can\'t be requested for this many days');
    check('denied movies: three months at first', await denial.inputValue() === '90');
    const denialDays = async () => JSON.parse((await api(page, 'Hopparr/Admin/settings')).body).denialDays;
    for (const [typed, stored] of [['', null], ['30', 30]]) {
        await page.evaluate(() => { window.toasts.length = 0; });
        await denial.fill(typed);
        await button(formOf(page, 'Denied movies'), 'Save').click();
        await toast(page, `denied movies "${typed}" saved`, 'Saved.');
        check(`stored as ${stored}`, await denialDays() === stored);
    }
    await shot(page, 'panel-settings-denied-en');
    await button(formOf(page, 'Discord'), 'Remove the webhook').click();
    await button(modal(page), 'Cancel').click();
    await modal(page).waitFor({ state: 'detached' });
    check('webhook kept when cancelled', JSON.parse((await api(page, 'Hopparr/Admin/discord')).body).isWebhookSet);
    await button(formOf(page, 'Discord'), 'Remove the webhook').click();
    await button(modal(page), 'Remove the webhook').click();
    await appears('webhook removed', banner(page, 'No Discord webhook'));
    await page.request.post(`${STUB}/library/CannotLink`);
    await button(formOf(page, 'Library'), 'Check again').click();
    await appears('library problem with its detail', formOf(page, 'Library').getByText('Permission denied'));
    await page.request.post(`${STUB}/site/LayoutChanged`);
    await openTab(page, 'Requests');
    await appears('attention: library', banner(page, 'can\'t create links'));
    await appears('attention: site changed', banner(page, 'unexpected page'));
    await shot(page, 'panel-attention-en');
    await page.request.post(`${STUB}/library/Ok`);
    await page.request.post(`${STUB}/site/Ok`);

    // Approve and deny.
    await button(row(page, 'Paper Lanterns'), 'Approve').click();
    await appears('approved', row(page, 'Paper Lanterns').getByText(/Searching|Downloading/));
    check('no more approve button', await button(row(page, 'Paper Lanterns'), 'Approve').count() === 0);
    await button(row(page, 'Last Tram Home'), 'Deny').click();
    await appears('says who reads the reason', modal(page).getByText('Whoever requested the movie sees this'));
    await button(modal(page), 'Cancel').click();
    await modal(page).waitFor({ state: 'detached' });
    check('cancel denies nothing', await button(row(page, 'Last Tram Home'), 'Deny').count() === 1);
    await button(row(page, 'Last Tram Home'), 'Deny').click();
    await modal(page).getByLabel('Reason (optional)').fill('Not for <i>children</i>');
    await shot(page, 'panel-deny-en');
    await button(modal(page), 'Deny').click();
    await modal(page).waitFor({ state: 'detached' });
    await appears('denied', row(page, 'Last Tram Home').getByText('Denied', { exact: true }));
    await appears('until when it can\'t be requested', row(page, 'Last Tram Home').getByText('Can be requested again from'));
    await appears('with the reason, as text', row(page, 'Last Tram Home').getByText('Reason: Not for <i>children</i>'));
    await button(row(page, 'The Silent Quay'), 'Deny').click();
    await modal(page).waitFor();
    await page.keyboard.press('Escape');
    await modal(page).waitFor({ state: 'detached' });

    // Manual search.
    await button(row(page, 'The Silent Quay'), 'Search manually').click();
    await appears('acceptable releases', visible(page, 'h3').getByText('Hopparr could pick these (3)'));
    await appears('rejected releases', visible(page, 'h3').getByText('Hopparr would not pick these (36)'));
    await appears('all reasons', visible(page, '.hopparrProblem').getByText('quality not in the profile, too small, blocked word, language not accepted'));
    check('link to the site', await visible(page, '.hopparrReleaseName').first().getAttribute('href') === 'https://site.example/torrent/11000');
    await shot(page, 'panel-releases-en');
    const sizes = () => visible(page, '.hopparrRelease').evaluateAll(rows => rows.slice(3).map(row => parseFloat(row.innerText.match(/([\d.,]+) [GM]iB/)[1])));
    await field(page, 'Sort by').selectOption('Smallest');
    const ascending = await sizes();
    check('smallest first', ascending.every((size, i) => i === 0 || ascending[i - 1] <= size), ascending.join());
    await field(page, 'Sort by').selectOption('Largest');
    const descending = await sizes();
    check('largest first', descending.length === 36 && descending[0] > descending[35] && descending.every((size, i) => i === 0 || descending[i - 1] >= size), descending.join());
    await field(page, 'Sort by').selectOption('Best');
    check('nothing is grayed out here', await visible(page, '.hopparrOwned').count() === 0);
    const remux = visible(page, '.hopparrRelease').filter({ hasText: 'REMUX' }).first();
    await button(remux, 'Download').click();
    const confirm = modal(page);
    await appears('confirmation names the reason', confirm.getByText('too large'));
    await shot(page, 'panel-confirm-en');
    await button(confirm, 'Cancel').click();
    await confirm.waitFor({ state: 'detached' });
    await page.waitForTimeout(500);
    check('cancel downloads nothing', await visible(page, '.hopparrRelease').count() === 39);
    await button(remux, 'Download').click();
    await button(confirm, 'Download').click();
    await toast(page, 'download started', 'Download started');
    await appears('back at the requests, with the torrent', row(page, 'The Silent Quay').getByText('REMUX'));

    await openTab(page, 'Manual search');
    const find = async title => {
        await field(page, 'Movie title or IMDb ID').fill(title);
        await button(visible(page, '.hopparrSearchForm'), 'Search').click();
    };
    await find('nothing like it');
    await appears('no such movie', visible(page, 'p').getByText('No released movie'));
    await find('tt0000002');
    await row(page, 'Winter Harbor').waitFor().catch(() => {});
    check('found by its IMDb ID', await visible(page, '.hopparrRequest').count() === 1, await visible(page, '.hopparrRequest').allInnerTexts());
    await find('winterland');
    await button(row(page, 'Winterland'), 'Show releases').click();
    await appears('no releases', visible(page, 'p').getByText('nCore has no release'));
    await find('old summer');
    await button(row(page, 'Old Summer'), 'Show releases').click();
    await button(visible(page, '.hopparrRelease').first(), 'Download').click();
    await toast(page, 'refused download', 'already in the library');
    // A slow answer for one movie must not replace what was looked for since.
    await find('harbor');
    await button(row(page, 'Winter Harbor'), 'Show releases').click();
    await find('queen');
    await row(page, 'Queen of Winter').waitFor();
    await page.waitForTimeout(2500);
    check('stale releases dropped', await row(page, 'Queen of Winter').count() === 1);

    // Quality profile.
    await openTab(page, 'Quality');
    const ranks = visible(page, '.hopparrQuality');
    await ranks.first().waitFor();
    const quality = name => visible(page, '.hopparrRank').filter({ hasText: name });
    const down = button(quality('Blu-ray 720p'), 'Move down');
    await down.click();
    check('focus stays on the button', await down.evaluate(node => node === document.activeElement));
    await button(quality('HDTV 720p'), 'Remove').click();
    await page.getByLabel('Add a quality…').selectOption('Remux2160');
    await quality('Remux 2160p').getByLabel('Max. GiB').fill('40.5');
    await quality('WEBRip 720p').getByLabel('Last resort GiB').fill('');
    const lastTier = visible(page, '.hopparrRank').last();
    await button(lastTier, 'Move up').click();
    await button(visible(page, '.hopparrForm'), 'Add a line').click();
    await visible(page, '.hopparrRank').last().getByLabel('Add…').first().selectOption('de');
    await button(visible(page, '.hopparrRank').last(), 'Remove: German').click();
    await visible(page, '.hopparrRank').last().getByLabel('Add…').first().selectOption('en');
    await visible(page, '.hopparrRank').last().getByLabel('Add…').last().selectOption('hu');
    await field(page, 'Minimum seeders').fill('3');
    await page.getByLabel('Blocked words').fill(' cam \n\nhun sub ');
    await openTab(page, 'Requests');
    await openTab(page, 'Quality');
    check('edits survive switching tabs', await field(page, 'Minimum seeders').inputValue() === '3');
    await shot(page, 'panel-quality-en');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await toast(page, 'profile saved', 'Saved.');
    const { profile, retryHours } = JSON.parse((await api(page, 'Hopparr/Admin/settings')).body);
    check('order', profile.qualities.map(q => q.quality).join() === 'WebDl1080,BluRay720,WebRip1080,WebDl720,WebRip720,BluRay1080,Remux1080,Hdtv1080,Remux2160', JSON.stringify(profile.qualities));
    check('sizes', profile.qualities[8].maxGiB === 40.5 && profile.qualities[8].minGiB === null && profile.qualities[4].lastResortGiB === null);
    check('language tiers', JSON.stringify(profile.languageTiers) === JSON.stringify([
        { audio: ['hu', 'original'], subtitles: [] }, { audio: [], subtitles: ['hu'] }, { audio: ['hu'], subtitles: [] }, { audio: ['en'], subtitles: ['hu'] },
    ]), JSON.stringify(profile.languageTiers));
    check('words and seeders', profile.blockedWords.join('|') === 'cam|hun sub' && profile.minSeeders === 3);
    check('other settings untouched', retryHours === 12);

    // Users.
    await openTab(page, 'Users');
    await appears('administrators are exempt', visible(page, '.hopparrLimit').filter({ hasText: 'admin' }).getByText('Administrator, no limit applies'));
    await field(page, 'Limit').selectOption('Custom');
    await field(page, 'Movies').fill('3');
    await field(page, 'anna').selectOption('Custom');
    await field(page, 'Movies').last().fill('10');
    await field(page, 'In how many days').last().fill('30');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await toast(page, 'limits saved', 'Saved.');
    await shot(page, 'panel-users-en');
    const annaId = await page.evaluate(async () => (await ApiClient.getUsers()).find(user => user.Name === 'anna').Id);
    const limits = async () => JSON.parse((await api(page, 'Hopparr/Admin/users/limits')).body);
    check('own limit stored', (await limits()).some(l => l.userId.replaceAll('-', '') === annaId && l.mode === 'Custom' && l.limit.movies === 10 && l.limit.days === 30));
    check('global limit stored', JSON.stringify(JSON.parse((await api(page, 'Hopparr/Admin/settings')).body).globalLimit) === '{"movies":3,"days":7}');
    await page.reload();
    await openTab(page, 'Users');
    await field(page, 'anna').waitFor();
    check('shown again after a reload', await field(page, 'anna').inputValue() === 'Custom' && await field(page, 'Movies').last().inputValue() === '10');
    await field(page, 'anna').selectOption('Blocked');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await page.waitForTimeout(1000);
    check('blocked', (await limits())[0].mode === 'Blocked');
    await field(page, 'anna').selectOption('Global');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await page.waitForTimeout(1000);
    check('back to the global limit', (await limits()).length === 0);
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

async function phoneHungarian() {
    const page = await login('admin', 'hu-HU', PHONE);
    await openPanel(page);
    await page.request.post(`${STUB}/site/Ok`);
    await row(page, 'Papírlámpások').waitFor();
    const fits = async name => {
        const width = await page.evaluate(() => document.documentElement.scrollWidth);
        check(`${name} fits the screen`, width <= 390, width);
        await shot(page, `panel-phone-${name}-hu`);
    };
    await fits('requests');
    await button(row(page, 'A néma kikötő'), 'Kézi keresés').click();
    await appears('releases', visible(page, '.hopparrRelease'));
    await fits('releases');
    await openTab(page, 'Minőség');
    await visible(page, '.hopparrQuality').first().waitFor();
    await button(visible(page, '.hopparrRank').nth(1), 'Feljebb').tap();
    check('moved by tapping', (await visible(page, '.hopparrQualityName').first().innerText()) === 'WEB-DL 1080p');
    await fits('quality');
    await visible(page, '.hopparrLanguages').first().scrollIntoViewIfNeeded();
    await fits('languages');
    await openTab(page, 'Felhasználók');
    await field(page, 'anna').selectOption('Custom');
    await fits('users');
    await openTab(page, 'Beállítások');
    await formOf(page, 'nCore').waitFor();
    await fits('settings');
    await formOf(page, 'Discord').scrollIntoViewIfNeeded();
    await fits('settings2');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

const movie = (page, title) => visible(page, '.hopparrLibraryMovie').filter({ hasText: title });

async function movies() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await page.request.post(`${STUB}/site/Ok`);
    await openTab(page, 'Movies');
    await appears('list', movie(page, 'A Plain Link (2019)'));
    check('50 on the first page', await visible(page, '.hopparrLibraryMovie').count() === 50);
    await appears('position in the list', visible(page, '.hopparrPager').getByText('1–50 / 131'));
    for (const fact of ['1080p', '9 GiB', 'Audio: Hungarian, English', 'Subtitles: Hungarian', 'Link to a download'])
        await appears(`fact: ${fact}`, movie(page, 'A Plain Link').getByText(fact, { exact: true }));
    await appears('path', movie(page, 'A Plain Link').getByText('/media/movies/A Plain Link (2019)/A Plain Link (2019).mkv'));
    check('broken link stands out', await movie(page, 'Broken Compass').locator('.hopparrProblem').getByText('Broken link').count() === 1);
    check('two versions, each with its buttons', await button(movie(page, 'Two Cuts'), 'Delete').count() === 2);
    const kinds = movie(page, 'Other Kinds');
    check('no buttons for the other kinds', await kinds.getByRole('button').count() === 0);
    for (const reason of ['no file here any more', 'Outside Hopparr', 'folder is itself a link', 'DVD or Blu-ray folder']) await appears(`says why: ${reason}`, kinds.getByText(reason));
    check('hostile title and path stay text', await page.title() !== 'hacked' && await visible(page, '.hopparrLibraryMovie').locator('img[src="x"], b, i').count() === 0
        && await movie(page, '<b>bold</b>').getByText('<i>x</i>').count() === 1);
    await shot(page, 'panel-movies-en');
    await button(visible(page, '.hopparrPager'), 'Next').click();
    await appears('next page', visible(page, '.hopparrPager').getByText('51–100 / 131'));
    await button(visible(page, '.hopparrPager'), 'Next').click();
    await appears('last page', visible(page, '.hopparrPager').getByText('101–131 / 131'));
    check('no page after the last', await button(visible(page, '.hopparrPager'), 'Next').isDisabled());
    const find = async title => {
        await field(page, 'Movie title or IMDb ID').fill(title);
        await button(visible(page, '.hopparrSearchForm'), 'Search').click();
    };
    await find('');
    const first = () => visible(page, '.hopparrLibraryMovie').first().innerText();
    await visible(page, '.hopparrPager').getByText('1–50 / 131').waitFor();
    const byTitle = await first();
    await field(page, 'Sort by').selectOption('TitleDescending');
    await page.waitForTimeout(1000);
    check('sorted the other way at once', await first() !== byTitle, await first());
    await field(page, 'Sort by').selectOption('Newest');
    await page.waitForTimeout(1000);
    const years = await visible(page, '.hopparrLibraryMovie .hopparrRowTitle').evaluateAll(titles => titles.map(title => Number(title.innerText.match(/\((\d{4})\)/)?.[1])).filter(Boolean));
    check('newest first', years.length > 40 && years.every((year, i) => i === 0 || years[i - 1] >= year), years.join());
    await field(page, 'Sort by').selectOption('Title');
    await find('tt7777777');
    await movie(page, 'Home Recording').waitFor().catch(() => {});
    check('found by its IMDb ID', await visible(page, '.hopparrLibraryMovie').count() === 1);
    await find('nothing like it');
    await appears('no match', visible(page, 'p').getByText('No movie in the library has this title'));

    // Replace.
    await find('no identity');
    await button(movie(page, 'No Identity'), 'Replace').click();
    await appears('unidentified movie', visible(page, 'p').getByText('Identify it there first'));
    await button(page.locator('#hopparrPanel'), 'Back to the movies').click();
    await appears('back to the same search', movie(page, 'No Identity'));
    await find('broken');
    await button(movie(page, 'Broken Compass'), 'Replace').click();
    await appears('says that the old one stays', visible(page, 'p').getByText('stays playable until the new one'));
    await appears('releases', visible(page, 'h3').getByText('Hopparr could pick these (3)'));
    check('in the manual search tab', (await page.locator('.hopparrTabs [aria-current=true]').innerText()).includes('Manual search'));
    const owned = visible(page, '.hopparrOwned');
    check('only the downloaded release is grayed out', await owned.count() === 1);
    await appears('it says why', owned.getByText('Already in the library'));
    check('and can\'t be downloaded again', await button(owned, 'Download').isDisabled());
    await shot(page, 'panel-replace-en');
    await button(visible(page, '.hopparrRelease').filter({ hasText: 'REMUX' }).first(), 'Download').click();
    const confirm = modal(page);
    await appears('same confirmation', confirm.getByText('too large'));
    await button(confirm, 'Download').click();
    await appears('request says what it replaces', row(page, 'Broken Compass').getByText('Replaces: /media/movies/Broken Compass (2014)/Broken Compass (2014).mkv'));

    // Delete only from the library.
    await openTab(page, 'Movies');
    const startDeletion = async (title, version = 0) => {
        await find(title);
        await button(movie(page, title), 'Delete').nth(version).click();
        await modal(page).getByRole('button', { name: 'Delete', exact: true }).waitFor();
    };
    const press = name => modal(page).getByRole('button', { name, exact: true }).click();
    const gone = () => modal(page).waitFor({ state: 'detached' });
    await startDeletion('Two Cuts', 1);
    await page.keyboard.press('Escape');
    await gone().then(() => check('Escape closes the dialog', true));
    await startDeletion('Two Cuts', 1);
    await appears('names the files', modal(page).getByText('Two Cuts (2011) - 720p.hu.srt'));
    await appears('the download stays', modal(page).getByText('/downloads/Two Cuts (2011)/Two Cuts (2011) - 720p.mkv'));
    await appears('has seeded enough', modal(page).getByText('has seeded long enough'));
    check('only the library by default', await modal(page).getByLabel('Only from the library').isChecked());
    await press('Cancel');
    await gone();
    check('cancel deletes nothing', await button(movie(page, 'Two Cuts'), 'Delete').count() === 2);
    await startDeletion('Two Cuts', 1);
    await press('Delete');
    await appears('shows what was left behind', modal(page).getByText('poster.jpg'));
    await press('Close');
    await gone();
    await page.waitForTimeout(500);
    check('the other version stays', await button(movie(page, 'Two Cuts'), 'Delete').count() === 1);

    // A real file.
    await startDeletion('Home Recording');
    await appears('real file: data is lost', modal(page).locator('.hp-alert').getByText('lost for good'));
    check('no choice without torrents', await modal(page).locator('input[type=radio]').count() === 0);
    await page.waitForFunction(() => document.activeElement.textContent === 'Cancel', null, { timeout: 3000 }).then(() => check('Enter does not delete', true), () => check('Enter does not delete', false));
    await shot(page, 'panel-delete-real-en');
    await press('Cancel');
    await gone();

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
    await gone();
    await find('Double Feature');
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
    await gone();
    await startDeletion('Locked Door');
    await press('Delete');
    await appears('missing permissions', modal(page).getByText('missing permissions'));
    await press('Cancel');
    await gone();

    await page.request.post(`${STUB}/empty/true`);
    await find('');
    await appears('empty library', visible(page, 'p').getByText('Jellyfin has no movies yet'));
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

async function moviesPhone() {
    const page = await login('admin', 'hu-HU', PHONE);
    await openPanel(page);
    await page.request.post(`${STUB}/site/Ok`);
    await openTab(page, 'Filmek');
    await movie(page, 'A Plain Link').waitFor();
    const fits = async name => {
        const width = await page.evaluate(() => Math.max(document.documentElement.scrollWidth, ...[...document.querySelectorAll('.hp-modal')].map(d => d.getBoundingClientRect().right)));
        check(`${name} fits the screen`, width <= 390, width);
        await shot(page, `panel-phone-${name}-hu`);
    };
    await fits('movies');
    await movie(page, '<b>bold</b>').scrollIntoViewIfNeeded();
    await fits('movies2');
    await button(movie(page, 'Double Feature One'), 'Törlés').tap();
    await appears('seeding time', modal(page).getByText('még ennyit kell seedelni: 2 nap 3 óra'));
    await fits('delete');
    await modal(page).getByLabel('A torrentet és a fájljait is').check();
    await modal(page).getByRole('button', { name: 'Törlés', exact: true }).tap();
    await appears('confirmation', modal(page).getByText('Törlöm mindezt'));
    await fits('delete-confirm');
    await page.goBack();
    await modal(page).waitFor({ state: 'detached' }).then(() => check('phone "back" closes the dialog', true));
    await button(movie(page, 'Double Feature One'), 'Csere').tap();
    await appears('releases', visible(page, '.hopparrRelease'));
    await fits('replace');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** Every error the container can answer has its own text, in both languages. */
async function errors() {
    const codes = ['InvalidInput', 'MovieNotFound', 'RequestNotFound', 'WrongStatus', 'SiteLoginRequired', 'SiteCredentialsMissing', 'SiteLoginRejected',
        'SiteLayoutChanged', 'DiscordWebhookMissing', 'MovieNotIdentified', 'LibraryFileUntouchable', 'LibraryChanged', 'LibraryNotWritable', 'ServiceUnavailable'].map(code => ({ code }));
    const answers = [...codes, ...['NotReleased', 'AlreadyInLibrary', 'UserBlocked', 'Denied'].map(reason => ({ reason })), {}];
    for (const locale of ['en-US', 'hu-HU']) {
        const page = await login('admin', locale, DESKTOP);
        await openPanel(page);
        let answer;
        await page.route('**/Hopparr/Admin/requests/*/deny*', route => route.fulfill({ status: 409, json: answer }));
        const deny = button(row(page, /Silent Quay|néma kikötő/), locale === 'en-US' ? 'Deny' : 'Elutasítás');
        await deny.waitFor();
        await deny.click();
        const confirm = modal(page).getByRole('button', { name: locale === 'en-US' ? 'Deny' : 'Elutasítás', exact: true });
        const texts = [];
        for (answer of answers) {
            await page.evaluate(() => { window.toasts.length = 0; });
            await confirm.click();
            await page.waitForFunction(() => window.toasts.length > 0);
            texts.push(await page.evaluate(() => window.toasts[0]));
        }
        console.log(texts.join('\n'));
        check(`${locale}: each has its own text`, new Set(texts).size === answers.length && !texts.some(text => !text || text.includes('undefined')));
    }
}

/** What a normal user gets, also with forged headers. */
async function forbidden() {
    const page = await login('anna', 'en-US', DESKTOP);
    const forged = { 'X-Hopparr-Admin': 'true', 'X-Hopparr-User': '00000000-0000-0000-0000-000000000001', 'X-Hopparr-Secret': 'stub-secret' };
    for (const path of ['requests', 'settings', 'site', 'discord', 'library', 'users/limits', 'movies/1/releases', 'library/movies', `library/movies/${ID}/releases`, `library/movies/${ID}/versions/${ID}/deletion`]) {
        check(`${path} refused`, (await api(page, `Hopparr/Admin/${path}`, forged)).status === 403);
    }
    const write = await page.evaluate(async id => {
        const headers = { 'Content-Type': 'application/json' };
        ApiClient.setRequestHeaders(headers);
        const call = async (method, path) => (await fetch(ApiClient.getUrl(`Hopparr/Admin/${path}`), { method, headers, body: '{}' })).status;
        return [await call('PUT', 'site/credentials'), await call('PUT', 'discord'), await call('POST', 'site/login'), await call('PUT', 'settings'),
            await call('POST', `library/movies/${id}/versions/${id}/deletion`), await call('POST', `library/movies/${id}/versions/${id}/replace`)].join();
    }, ID);
    check('writing refused', write === '403,403,403,403,403,403', write);
    check('without a login', await page.evaluate(async () => (await fetch(ApiClient.getUrl('Hopparr/Admin/settings'))).status) === 401);
    await page.goto(`${BASE}/web/#/configurationpage?name=Hopparr`);
    await page.waitForTimeout(3000);
    check('the panel does not open', await page.locator('.hopparrTabs:visible').count() === 0);
}

/** With the stub stopped. The admin finds out why, and can still reach and repair the connection. */
async function containerDown() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await appears('attention: unreachable', banner(page, 'can\'t be reached'));
    await banner(page, 'can\'t be reached').click();
    const connection = formOf(page, 'Connection');
    const test = async (name, expected) => {
        await button(connection, 'Test connection').click();
        await appears(name, connection.getByText(expected));
    };
    await test('unreachable', 'can\'t be reached at this address');
    await shot(page, 'panel-down-en');
    await field(page, 'Container URL').fill('hopparr:8080');
    await test('address without http://', 'can\'t be reached at this address');
    await field(page, 'Container URL').fill('http://127.0.0.1:8080');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** A wrong secret, saved and then repaired in the panel. */
async function connection() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await openTab(page, 'Settings');
    await field(page, 'Shared secret').fill('wrong');
    await button(formOf(page, 'Connection'), 'Save').click();
    await toast(page, 'saved', 'Saved.');
    await appears('attention: wrong secret', banner(page, 'the shared secret is wrong'));
    check('the user is not logged out by it', await page.evaluate(() => !!ApiClient.getCurrentUserId()) && page.url().includes('Hopparr'));
    await openPanel(page);
    await page.reload();
    await openTab(page, 'Settings');
    await field(page, 'Shared secret').fill('stub-secret');
    await button(formOf(page, 'Connection'), 'Test connection').click();
    await appears('test with the typed secret', formOf(page, 'Connection').getByText('Connected.'));
    await button(formOf(page, 'Connection'), 'Save').click();
    await appears('the other settings appear', formOf(page, 'Discord'));
    await banner(page, 'shared secret').waitFor({ state: 'detached' }).then(() => check('attention is gone', true));
}

/** With File Transformation's folder moved away and Jellyfin restarted. */
async function transformationMissing() {
    const page = await login('admin', 'hu-HU', DESKTOP);
    await openPanel(page);
    await appears('the panel warns', page.getByText('szkriptje nem töltődött be'));
    await appears('and works', row(page, 'Papírlámpások'));
    await shot(page, 'panel-script-missing-hu');
}

const scenarios = { desktopEnglish, phoneHungarian, movies, moviesPhone, errors, forbidden, containerDown, connection, transformationMissing };
await scenarios[process.argv[2]]();
await finish();
