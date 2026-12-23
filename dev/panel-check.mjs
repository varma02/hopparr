// Checks the admin panel against the test server from dev/test-server.sh, like browser-check.mjs. Run one scenario at a time:
//   podman run --rm --pod hopparr-plugin-test --security-opt label=disable -v "$PWD/dev/.run/node:/n" -v "$PWD/dev:/d" \
//     mcr.microsoft.com/playwright:v1.66.1-noble node /d/panel-check.mjs desktopEnglish
// desktopEnglish, phoneHungarian, requests, longRequests, movieHeader, manualImport, backAndForward, movies, longMovies and moviesPhone each need a
// freshly started stub; containerDown needs it stopped.
import { api, appears, BASE, check, DESKTOP, finish, login, PHONE, recordToasts, shot } from './browser.mjs';

const STUB = 'http://127.0.0.1:8080/stub';
const ID = '00000000-0000-0000-0000-000000000001';
const PASSWORD = 'n0t-a-real-password';
const visible = (page, selector) => page.locator(`#hopparrPanel:not(.hide) ${selector}:visible`);
const row = (page, title) => visible(page, '.hopparrRequest').filter({ hasText: title });
const found = (page, title) => visible(page, '.hopparrMovie').filter({ hasText: title });
const release = (page, name) => visible(page, '.hopparrRelease').filter({ hasText: name }).first();
const button = (scope, name) => scope.getByRole('button', { name, exact: true }).and(scope.locator(':visible'));
const field = (page, label) => page.locator('#hopparrPanel').getByLabel(label, { exact: true }).and(page.locator(':visible'));
const formOf = (page, heading) => page.locator('#hopparrPanel .hopparrForm').filter({ has: page.getByRole('heading', { name: heading, exact: true }) });
const banner = (page, text) => page.locator('#hopparrPanel .hopparrAttention').filter({ hasText: text });
const modal = page => page.locator('.hp-modal.opened');
const openTab = (page, name) => page.locator('.hopparrTabs').getByRole('button', { name, exact: true }).click();

/** From a movie in the manual search. */
const toMovieSearch = (page, label = 'Back to the movie search') => button(visible(page, '.hopparrMovieHeader'), label).click();

async function find(page, title, label = 'Movie title or IMDb ID', submit = 'Search') {
    await field(page, label).fill(title);
    await button(visible(page, '.hopparrSearchForm'), submit).click();
}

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
    check('those that need the admin come first', order.join() === 'Needs you,In progress,Denied movies,Finished', order.join());
    check('the tab counts them', await visible(page, '.hopparrCount').innerText() === '5');
    await appears('failure in plain words', row(page, 'Last Tram Home').getByText('not mounted at the same path'));
    await appears('when it can be watched', row(page, 'Nine Bridges').getByText(/^Can be watched in about .*(minutes?|hours?)$/));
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
    await appears('attention opens the settings', formOf(page, 'nCore'));
    const site = formOf(page, 'nCore');
    const [userName, password, code] = ['User name', 'Password', '2FA code (optional)'].map(label => field(page, label));
    const calls = [];
    page.on('request', request => { if (request.method() !== 'GET' && request.url().includes('/site/')) calls.push(`${request.url().match(/site\/\w+/)[0]} ${request.postData()}`); });
    const logIn = async (name, expected) => {
        calls.length = 0;
        await button(site, 'Log in').click();
        await toast(page, name, expected);
    };
    check('one card with one button', await visible(page, 'h2').getByText('nCore').count() === 1 && await site.getByRole('button').count() === 1);
    const usesSaved = site.getByText('log in with the saved password').and(page.locator(':visible'));
    check('the first time a password is needed', await password.evaluate(node => node.required) && await usesSaved.count() === 0);
    await userName.fill('tester');
    await button(site, 'Log in').click();
    await page.waitForTimeout(500);
    check('nothing is sent without it', calls.length === 0, calls.join());
    await password.fill(PASSWORD);
    await code.fill('111111');
    await logIn('wrong code', 'nCore refused the login');
    check('saved, then logged in', calls.join() === `site/credentials {"userName":"tester","password":"${PASSWORD}"},site/login {"twoFactorCode":"111111"}`, calls.join());
    check('what was typed stays, except for the code', await userName.inputValue() === 'tester' && await password.inputValue() === PASSWORD && await code.inputValue() === '');
    await appears('the status is up to date', site.getByText('nCore needs a new login'));
    await appears('attention: login needed', banner(page, 'nCore needs a new login'));
    check('password is never returned', !(await api(page, 'Hopparr/Admin/site')).body.includes(PASSWORD));
    await password.fill('');
    check('now the saved password will do', await usesSaved.count() === 1);
    await shot(page, 'panel-settings-ncore-en');
    await userName.fill('somebody');
    check('but not for another user', await password.evaluate(node => node.required) && await usesSaved.count() === 0);
    await userName.fill('tester');
    await logIn('without the code', 'nCore refused the login');
    check('no code is sent as none', calls.join() === 'site/login {"twoFactorCode":null}', calls.join());
    await code.fill('123456');
    await logIn('logged in with the saved password', 'Logged in to nCore');
    check('which is not sent again', calls.join() === 'site/login {"twoFactorCode":"123456"}', calls.join());
    await password.fill('without-2fa');
    await logIn('an account without 2FA', 'Logged in to nCore');
    check('password field is emptied', await password.inputValue() === '');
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
    const language = field(page, 'Language of the messages');
    const alertLanguage = async () => JSON.parse((await api(page, 'Hopparr/Admin/settings')).body).alertLanguage;
    check('messages are Hungarian at first', await language.inputValue() === 'hu');
    await language.selectOption('en');
    await page.waitForTimeout(1000);
    check('nothing is saved without the button', await alertLanguage() === 'hu' && await page.evaluate(() => window.toasts.length) === 0);
    await button(formOf(page, 'Discord'), 'Save').click();
    await toast(page, 'message language saved without a webhook', 'Saved.');
    check('and stored', await alertLanguage() === 'en');
    check('the webhook stays', JSON.parse((await api(page, 'Hopparr/Admin/discord')).body).isWebhookSet);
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
    const watchable = field(page, 'Can be watched from this percentage');
    check('watching starts at 30 percent', await watchable.inputValue() === '30');
    const watching = formOf(page, 'Watching while downloading');
    const readsAhead = watching.locator('.hp-alert:visible');
    await appears('warns about Jellyfin reading ahead', readsAhead.getByText('Throttle Transcodes'));
    await watching.scrollIntoViewIfNeeded();
    await shot(page, 'panel-settings-watching-en');
    for (const [typed, stored] of [['', null], ['45', 45]]) {
        await page.evaluate(() => { window.toasts.length = 0; });
        await watchable.fill(typed);
        await button(watching, 'Save').click();
        await toast(page, `watchable "${typed}" saved`, 'Saved.');
        check(`stored as ${stored}`, JSON.parse((await api(page, 'Hopparr/Admin/settings')).body).watchablePercent === stored);
        check(`the warning is ${stored ? 'back' : 'pointless'}`, await readsAhead.count() === (stored ? 1 : 0));
    }
    for (const typed of ['0', '100']) {
        await watchable.fill(typed);
        check(`${typed} percent is not possible`, !await watchable.evaluate(node => node.validity.valid));
    }
    await watchable.fill('45');
    const encoding = async () => JSON.parse((await api(page, 'System/Configuration/encoding')).body);
    const before = await encoding();
    check('Jellyfin is not changed by itself', !before.EnableThrottling && !before.EnableSegmentDeletion);
    await button(watching, 'Turn them on in Jellyfin').click();
    await toast(page, 'turned on in Jellyfin', 'Both options are on in Jellyfin.');
    check('the warning is gone', await readsAhead.count() === 0);
    check('only these two have changed', JSON.stringify(await encoding()) === JSON.stringify({ ...before, EnableThrottling: true, EnableSegmentDeletion: true }) && before.H264Crf > 0);
    await page.reload();
    await recordToasts(page);
    await openTab(page, 'Settings');
    await watchable.waitFor();
    check('also after a reload', await readsAhead.count() === 0 && await watchable.inputValue() === '45');
    await page.evaluate(async () => {
        const options = await ApiClient.getNamedConfiguration('encoding');
        await ApiClient.updateNamedConfiguration('encoding', { ...options, EnableThrottling: false, EnableSegmentDeletion: false });
    });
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
    await confirm.waitFor({ state: 'detached' });
    await page.waitForTimeout(500);
    check('cancel downloads nothing', await visible(page, '.hopparrRelease').count() === 39);
    await button(remux, 'Download').click();
    await button(confirm, 'Download').click();
    await toast(page, 'download started', 'Download started');
    await appears('back at the requests, with the torrent', row(page, 'The Silent Quay').getByText('REMUX'));

    await openTab(page, 'Manual search');
    await release(page, 'REMUX').waitFor();
    await appears('the downloading release says so', release(page, 'REMUX').getByText('Downloading', { exact: true }));
    check('and can\'t be downloaded again', await button(release(page, 'REMUX'), 'Download').isDisabled());
    await toMovieSearch(page);
    await find(page, 'nothing like it');
    await appears('no such movie', visible(page, 'p').getByText('No movie has this title'));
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

    // Other words for the same movie.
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

    // A slow answer for one movie must not replace what was looked for since.
    await openTab(page, 'Manual search');
    await toMovieSearch(page);
    await find(page, 'harbor');
    await found(page, 'Winter Harbor').click();
    await toMovieSearch(page);
    await find(page, 'queen');
    await found(page, 'Queen of Winter').waitFor();
    await page.waitForTimeout(2500);
    check('stale releases dropped', await found(page, 'Queen of Winter').count() === 1);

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
    await appears('upload date', visible(page, '.hopparrRelease').first().getByText('Feltöltve: 2024. márc. 5.', { exact: true }));
    await release(page, 'CAM').scrollIntoViewIfNeeded();
    await fits('releases-rejected');
    await toMovieSearch(page, 'Vissza a filmkereséshez');
    await find(page, 'nyár', 'Film címe vagy IMDb-azonosítója', 'Keresés');
    await found(page, 'Régi nyár').waitFor();
    await fits('cards');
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
    await formOf(page, 'Nézés letöltés közben').scrollIntoViewIfNeeded();
    await fits('settings-watching');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** Everything that can be done with a request, besides approving and denying. */
async function requests() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await page.request.post(`${STUB}/site/Ok`);
    const names = async title => (await row(page, title).getByRole('button').allInnerTexts()).map(name => name.split('\n').at(-1)).join();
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
    check('what a download offers', await names('Nine Bridges') === 'Search manually,Pause,Stop', await names('Nine Bridges'));
    await button(bridges, 'Pause').click();
    await appears('paused has its own badge', bridges.getByText('Paused', { exact: true }));
    check('in place of the other, without time left', await bridges.getByText(/Downloading|time left|Can be watched in/).count() === 0);
    check('and can be resumed', await names('Nine Bridges') === 'Search manually,Resume,Stop');
    await button(bridges, 'Resume').click();
    await appears('resumed', bridges.getByText('Downloading', { exact: true }));
    await button(bridges, 'Stop').click();
    await appears('stopping says what happens', modal(page).getByText('The torrent is removed from qBittorrent. The request then waits for you'));
    const deleteFiles = modal(page).getByLabel('Also delete torrent files');
    check('the files go too by default', await deleteFiles.isChecked());
    await appears('and what keeping them is good for', modal(page).getByText('If you keep them, the same release later continues'));
    await shot(page, 'panel-stop-en');
    await button(modal(page), 'Cancel').click();
    await modal(page).waitFor({ state: 'detached' });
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
    check('it needs the admin', await group('Nine Bridges') === 'Needs you' && await visible(page, '.hopparrCount').innerText() === '7');
    check('who can do three things', await names('Nine Bridges') === 'Search again,Search manually,Deny', await names('Nine Bridges'));
    await button(bridges, 'Search again').click();
    await appears('searching again', bridges.getByText(/^(Searching|Downloading)$/));
    check('failed can also be searched again', await names('Last Tram Home') === 'Search again,Search manually,Deny', await names('Last Tram Home'));

    check('denied movies are a group', await group('Closed Gate') === 'Denied movies');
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
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** A file from qBittorrent for a movie that no release is found for. */
async function manualImport() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await page.request.post(`${STUB}/site/Ok`);
    await openTab(page, 'Manual search');
    await find(page, 'winterland');
    await found(page, 'Winterland').click();
    const open = () => button(page.locator('#hopparrPanel'), 'Use a file from qBittorrent').click();
    const torrents = modal(page).locator('button.hopparrChoice');
    await open();
    await torrents.first().waitFor();
    check('every torrent', await torrents.count() === 43);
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
    await modal(page).waitFor({ state: 'detached' });
    check('cancel stays here', await visible(page, 'h2').getByText('Winterland (2024)').count() === 1);
    await open();
    await torrents.filter({ hasText: 'xyz-0042' }).click();
    await modal(page).getByText('video.mkv').click();
    await button(modal(page), 'Use this file').click();
    await toast(page, 'import started', 'goes into the library');
    await appears('it is the movie\'s request now', row(page, 'Winterland').getByText('xyz-0042-<b>unreadable</b>.name: video.mkv'));
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** The browser's back and forward buttons. */
async function backAndForward() {
    const page = await login('admin', 'en-US', DESKTOP);
    await page.evaluate(() => { location.hash = '#/dashboard'; });
    await page.request.post(`${STUB}/site/Ok`);
    await page.locator('a[href*="configurationpage?name=Hopparr"]').click();
    await row(page, 'Paper Lanterns').waitFor();
    let loads = 0;
    page.on('request', request => { if (request.url().includes('/releases')) loads++; });
    const isOpen = async (name, tab, content) => {
        await content.first().waitFor({ timeout: 5000 }).catch(() => {});
        const current = await page.locator('#hopparrPanel:not(.hide) .hopparrTabs [aria-current=true]').innerText();
        check(name, current.includes(tab) && await content.count() > 0 && await page.locator('#hopparrPanel').count() === 1, current);
    };
    const heading = title => visible(page, 'h2').getByText(title, { exact: true });

    await openTab(page, 'Movies');
    await movie(page, 'A Plain Link').waitFor();
    await openTab(page, 'Manual search');
    await find(page, 'harbor');
    await found(page, 'Winter Harbor').waitFor();
    await find(page, 'summer');
    await found(page, 'Old Summer').click();
    await release(page, 'REMUX').waitFor();
    await page.goBack();
    await isOpen('back to the search', 'Manual search', found(page, 'Old Summer'));
    await page.goBack();
    await isOpen('back to the search before', 'Manual search', found(page, 'Winter Harbor'));
    check('with what was typed', await field(page, 'Movie title or IMDb ID').inputValue() === 'harbor');
    await page.goBack();
    await page.goBack();
    await isOpen('back to the movies', 'Movies', movie(page, 'A Plain Link'));
    await page.goBack();
    await isOpen('back to the requests', 'Requests', row(page, 'Paper Lanterns'));
    await page.goBack();
    await page.waitForURL('**/#/dashboard').then(() => check('back from the first one leaves the panel', true), () => check('back from the first one leaves the panel', false, page.url()));
    await page.goForward();
    await isOpen('forward into the panel', 'Requests', row(page, 'Paper Lanterns'));
    for (let i = 0; i < 5; i++) {
        await page.goForward();
        await page.waitForTimeout(300);
    }
    await isOpen('forward to the releases', 'Manual search', release(page, 'REMUX'));

    // Dialogs have their own entries.
    loads = 0;
    const cam = await release(page, 'CAM').elementHandle();
    await button(release(page, 'CAM'), 'Download').click();
    await modal(page).waitFor();
    await page.goBack();
    await modal(page).waitFor({ state: 'detached' });
    await isOpen('back closes only the dialog', 'Manual search', heading('Old Summer (1999)'));
    await openTab(page, 'Requests');
    await row(page, 'Paper Lanterns').waitFor();
    await page.goBack();
    await isOpen('back at the releases', 'Manual search', heading('Old Summer (1999)'));
    await page.waitForTimeout(500);
    check('they were not loaded again', loads === 0 && await cam.evaluate(node => node.isConnected), loads);
    await page.reload();
    await isOpen('still there after a reload', 'Manual search', release(page, 'CAM'));
    await page.goBack();
    await isOpen('and back works', 'Manual search', found(page, 'Old Summer'));
    await page.goForward();
    await release(page, 'CAM').waitFor();
    await button(release(page, 'CAM'), 'Download').click();
    await button(modal(page), 'Download').click();
    await isOpen('a confirmed download leads to the requests', 'Requests', row(page, 'Old Summer'));
    await page.waitForTimeout(1000);
    await isOpen('and stays there', 'Requests', row(page, 'Old Summer'));
    await page.goBack();
    await isOpen('back to the releases', 'Manual search', release(page, 'CAM'));
    await appears('which know of the download', release(page, 'CAM').getByText('Downloading', { exact: true }));

    // Other pages in between.
    await page.evaluate(() => { location.hash = '#/dashboard/users'; });
    await page.waitForTimeout(1500);
    await page.evaluate(() => { location.hash = '#/configurationpage?name=Hopparr'; });
    await isOpen('a new visit starts at the requests', 'Requests', row(page, 'Paper Lanterns'));
    await openTab(page, 'Users');
    await page.goBack();
    await page.goBack();
    await page.waitForTimeout(1000);
    await page.goBack();
    await isOpen('back in the earlier visit', 'Manual search', release(page, 'CAM'));
    await page.locator('a[href*="configurationpage?name=Hopparr"]').click();
    await openTab(page, 'Movies');
    await page.goBack();
    await isOpen('also after Jellyfin\'s link to this same page', 'Manual search', heading('Old Summer (1999)'));
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

const movie = (page, title) => visible(page, '.hopparrLibraryMovie').filter({ hasText: title });

async function movies() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await page.request.post(`${STUB}/site/Ok`);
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
    check('without any ID: by its title', await field(page, 'Movie title or IMDb ID').inputValue() === 'No Identity');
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
    await modal(page).waitFor({ state: 'detached' });
    check('cancel keeps the list', await owned.count() === 2);
    await button(owned.last(), 'Remove').click();
    await button(modal(page), 'Delete').click();
    await button(modal(page), 'Close').click();
    await modal(page).waitFor({ state: 'detached' });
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
    const gone = () => modal(page).waitFor({ state: 'detached' });
    await startDeletion('Two Cuts');
    await page.keyboard.press('Escape');
    await gone().then(() => check('Escape closes the dialog', true));
    await startDeletion('Two Cuts');
    await appears('names the files', modal(page).getByText('Two Cuts (2011) - 1080p.hu.srt'));
    await appears('the download stays', modal(page).getByText('/downloads/Two Cuts (2011)/Two Cuts (2011) - 1080p.mkv'));
    await appears('has seeded enough', modal(page).getByText('has seeded long enough'));
    check('only the library by default', await modal(page).getByLabel('Only from the library').isChecked());
    await press('Cancel');
    await gone();
    check('cancel deletes nothing', await button(movie(page, 'Two Cuts'), 'Delete').count() === 1);
    await startDeletion('Two Cuts');
    await press('Delete');
    await appears('shows what was left behind', modal(page).getByText('poster.jpg'));
    await press('Close');
    await gone();
    await appears('the last version takes the movie with it', visible(page, 'p').getByText('No movie in the library'));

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
    await gone();
    await startDeletion('Locked Door');
    await press('Delete');
    await appears('missing permissions', modal(page).getByText('missing permissions'));
    await press('Cancel');
    await gone();

    await page.request.post(`${STUB}/empty/true`);
    await find(page, '');
    await appears('empty library', visible(page, 'p').getByText('Jellyfin has no movies yet'));
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** How far the first row that is on the screen is from its top, and which one it is. */
const place = (page, selector) => visible(page, selector).evaluateAll(rows => {
    const row = rows.find(row => row.getBoundingClientRect().top > 60);
    return `${row.querySelector('.hopparrRowTitle').innerText} ${Math.round(row.getBoundingClientRect().top)}`;
});
const scrollToEnd = page => page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
const spinner = page => visible(page, '.hopparrListEnd .hp-loading');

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
    await modal(page).waitFor({ state: 'detached' });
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
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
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
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** What stands above a movie's releases, on both screens. */
async function movieHeader() {
    for (const [device, locale, title, back, words, search, sortBy, file] of [
        [DESKTOP, 'en-US', 'The Silent Quay', 'Back to the movie search', 'Search nCore with other words for this movie', 'Search', 'Sort by', 'Use a file from qBittorrent'],
        [PHONE, 'hu-HU', 'A néma kikötő', 'Vissza a filmkereséshez', 'Keresés az nCore-on más szavakkal ehhez a filmhez', 'Keresés', 'Rendezés', 'Fájl a qBittorrentből'],
    ]) {
        const page = await login('admin', locale, device);
        const isPhone = device === PHONE;
        await page.request.post(`${STUB}/site/Ok`);
        await openPanel(page);
        await openTab(page, isPhone ? 'Kézi keresés' : 'Manual search');
        await find(page, isPhone ? 'kikötő' : 'quay', isPhone ? 'Film címe vagy IMDb-azonosítója' : undefined, search);
        await found(page, title).click();
        const header = visible(page, '.hopparrMovieHeader');
        await header.waitFor();
        const sort = field(page, sortBy);
        check('there from the start, without an order to choose', await sort.isDisabled() && await visible(page, '.hopparrRelease').count() === 0);
        await shot(page, `panel-header-loading-${isPhone ? 'phone-hu' : 'en'}`);
        await visible(page, '.hopparrRelease').first().waitFor();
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
        check('no script errors', page.errors.length === 0, page.errors.join('; '));
    }
}

/** The texts on the screen that can't be read well: their contrast, as WCAG computes it, is below 4.5. */
const faintTexts = (page, scope) => page.evaluate(scope => {
    const context = Object.assign(document.createElement('canvas'), { width: 1, height: 1 }).getContext('2d', { willReadFrequently: true });
    const paint = color => {
        context.fillStyle = color;
        context.fillRect(0, 0, 1, 1);
    };
    const luminance = () => {
        const [r, g, b] = [...context.getImageData(0, 0, 1, 1).data].map(value => value / 255).map(value => value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    };
    const contrast = element => {
        const layers = [];
        for (let node = element; node; node = node.parentElement) layers.unshift(getComputedStyle(node).backgroundColor);
        paint(getComputedStyle(document.documentElement).getPropertyValue('--jf-palette-background-default'));
        layers.forEach(paint);
        const background = luminance();
        paint(getComputedStyle(element).color);
        const [dark, light] = [background, luminance()].sort((a, b) => a - b);
        return (light + 0.05) / (dark + 0.05);
    };
    return [...document.querySelectorAll(`${scope} *`)]
        .filter(node => node.checkVisibility() && !node.closest(':disabled, .hopparrOwned, option, style') && [...node.childNodes].some(child => child.nodeType === Node.TEXT_NODE && child.textContent.trim()))
        .map(node => ({ text: node.textContent.trim().slice(0, 30), className: node.className, contrast: Math.round(contrast(node) * 100) / 100 }))
        .filter(({ contrast }) => contrast < 4.5);
}, scope);

/** The panel in each of Jellyfin's themes. */
async function themes() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openPanel(page);
    await page.request.post(`${STUB}/site/Ok`);
    for (const theme of ['dark', 'light', 'appletv', 'blueradiance', 'purplehaze', 'wmc']) {
        // As Jellyfin does it when the dashboard's theme is changed in the display settings.
        await page.evaluate(theme => new Promise(resolve => {
            const old = document.querySelector('link[href*="themes/"]');
            const link = old.cloneNode();
            link.href = old.href.replace(/themes\/\w+/, `themes/${theme}`);
            link.onload = resolve;
            old.replaceWith(link);
            document.documentElement.dataset.theme = theme;
        }), theme);
        const readable = async (part, scope = '#hopparrPanel') => {
            await page.waitForTimeout(400); // Colors change gradually.
            let faint = await faintTexts(page, scope);
            // Jellyfin's own white on blue.
            if (theme === 'appletv') faint = faint.filter(({ className }) => !/hp-btn-primary|playlist_add_check/.test(className));
            check(`${theme}: ${part}`, faint.length === 0, JSON.stringify(faint));
        };
        await openTab(page, 'Requests');
        await row(page, 'The Long Reel').waitFor();
        const surface = await row(page, 'The Long Reel').evaluate(node => [getComputedStyle(node.parentElement).backgroundColor, getComputedStyle(node.querySelector('.hp-progress > div')).backgroundColor].join());
        const own = await page.evaluate(() => {
            const probe = document.body.appendChild(document.createElement('i'));
            const colors = ['background-paper', 'primary-main'].map(name => {
                probe.style.backgroundColor = `var(--jf-palette-${name})`;
                return getComputedStyle(probe).backgroundColor;
            });
            probe.remove();
            return colors.join();
        });
        check(`${theme}: Jellyfin's colors`, surface === own, `${surface} ${own}`);
        await readable('requests');
        await shot(page, `panel-theme-${theme}-requests`);
        await button(row(page, 'The Long Reel'), 'Stop').click();
        await modal(page).waitFor();
        await readable('dialog', '.hp-modal');
        await shot(page, `panel-theme-${theme}-dialog`);
        await button(modal(page), 'Cancel').click();
        await modal(page).waitFor({ state: 'detached' });
        await button(row(page, 'The Silent Quay'), 'Search manually').click();
        await visible(page, '.hopparrRelease').first().waitFor();
        await readable('releases');
        await shot(page, `panel-theme-${theme}-releases`);
        for (const [tab, content] of [['Movies', '.hopparrLibraryMovie'], ['Quality', '.hopparrQuality'], ['Users', '.hopparrLimit'], ['Settings', '.hp-status']]) {
            await openTab(page, tab);
            await visible(page, content).first().waitFor();
            await readable(tab.toLowerCase());
            await shot(page, `panel-theme-${theme}-${tab.toLowerCase()}`);
        }
        await button(formOf(page, 'Automatic search'), 'Save').click();
        await visible(page, '.hp-toast .hp-alert').waitFor();
        await readable('toast', '.hp-toast');
        await shot(page, `panel-theme-${theme}-toast`);
        await visible(page, '.hp-toast .hp-alert').waitFor({ state: 'detached' });
    }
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
    await modal(page).waitFor({ state: 'detached' }).then(() => check('phone "back" closes the dialog', true));
    await button(movie(page, 'Double Feature One'), 'Keresés').tap();
    await appears('releases', visible(page, '.hopparrOwned').getByText('Már a könyvtárban van'));
    await visible(page, '.hopparrOwned').scrollIntoViewIfNeeded();
    await fits('versions');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

/** Every error the container can answer has its own text, in both languages. */
async function errors() {
    const codes = ['InvalidInput', 'MovieNotFound', 'RequestNotFound', 'WrongStatus', 'SiteLoginRequired', 'SiteCredentialsMissing', 'SiteLoginRejected',
        'SiteLayoutChanged', 'DiscordWebhookMissing', 'LibraryFileUntouchable', 'LibraryChanged', 'LibraryNotWritable', 'ServiceUnavailable'].map(code => ({ code }));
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
    for (const path of ['requests', 'reports', 'settings', 'site', 'discord', 'library', 'users/limits', 'movies/1/releases', 'movies?q=a', 'downloads', `downloads/${'a'.repeat(40)}/videos`, 'library/movies', `library/movies/${ID}/versions/${ID}/deletion`]) {
        check(`${path} refused`, (await api(page, `Hopparr/Admin/${path}`, forged)).status === 403);
    }
    const write = await page.evaluate(async id => {
        const headers = { 'Content-Type': 'application/json' };
        ApiClient.setRequestHeaders(headers);
        const call = async (method, path) => (await fetch(ApiClient.getUrl(`Hopparr/Admin/${path}`), { method, headers, body: '{}' })).status;
        return [await call('PUT', 'site/credentials'), await call('PUT', 'discord'), await call('POST', 'site/login'), await call('PUT', 'settings'),
            await call('POST', `library/movies/${id}/versions/${id}/deletion`), await call('POST', 'movies/1/import'),
            await call('POST', `requests/${id}/stop`), await call('POST', `requests/${id}/allow`), await call('POST', `reports/${id}/resolve`)].join();
    }, ID);
    check('writing refused', write === Array(9).fill(403).join(), write);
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

/** Needs a freshly started stub. */
async function reports() {
    const page = await login('admin', 'en-US', DESKTOP);
    const count = visible(page, '.hopparrTabs button').filter({ hasText: 'Problems' }).locator('.hopparrCount:not(.hide)');
    const report = title => visible(page, '.hp-list-row').filter({ hasText: title }).first();
    const send = (itemId, problem, message) => page.evaluate(async body => {
        const headers = { 'Content-Type': 'application/json' };
        ApiClient.setRequestHeaders(headers);
        return (await fetch(ApiClient.getUrl('Hopparr/Reports'), { method: 'POST', headers, body: JSON.stringify(body) })).status;
    }, { itemId, problem, message });
    const ids = await page.evaluate(async () => {
        const { Items } = await ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Movie,Episode' });
        return Object.fromEntries(Items.filter(item => item.Type === 'Movie' || item.SeriesName.startsWith('Long Night')).map(item => [item.Type === 'Movie' ? item.Name.split(' (')[0] : item.Type, item.Id]));
    });

    await openPanel(page);
    await page.waitForTimeout(1000);
    check('no number without reports', await count.count() === 0);
    await openTab(page, 'Problems');
    await appears('nothing yet', visible(page, '.hopparrEmpty').getByText('Nobody has reported a problem.'));
    const statuses = [await send(ids['Winter Sun'], 'Audio', 'No Hungarian sound.\nOnly <b>English</b>.'), await send(ids.Episode, 'Video', ''), await send(ids['Slow River'], 'Other', 'Wrong movie')];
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
    await send(ids['Winter Sun'], 'Subtitles', '');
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
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

async function reportsPhone() {
    const page = await login('admin', 'hu-HU', PHONE);
    const id = await page.evaluate(async () => (await ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Movie', SearchTerm: 'Winter Sun' })).Items[0].Id);
    await page.evaluate(async itemId => {
        const headers = { 'Content-Type': 'application/json' };
        ApiClient.setRequestHeaders(headers);
        await fetch(ApiClient.getUrl('Hopparr/Reports'), { method: 'POST', headers, body: JSON.stringify({ itemId, problem: 'Subtitles', message: 'Két másodperccel késik.' }) });
    }, id);
    await openPanel(page);
    await openTab(page, 'Hibák');
    await appears('hu: report', visible(page, '.hp-list-row').getByText('Két másodperccel késik.'));
    await appears('hu: ignore', visible(page, '.hp-list-row').getByRole('button', { name: 'Figyelmen kívül hagyás' }));
    check('fits the screen', await page.evaluate(() => document.documentElement.scrollWidth) <= 390);
    await page.waitForTimeout(800);
    await shot(page, 'panel-reports-phone-hu');
    check('no script errors', page.errors.length === 0, page.errors.join('; '));
}

const scenarios = { reports, reportsPhone, desktopEnglish, phoneHungarian, requests, longRequests, movieHeader, manualImport, backAndForward, movies, longMovies, moviesPhone, themes, errors, forbidden, containerDown, connection, transformationMissing };
await scenarios[process.argv[2]]();
await finish();
