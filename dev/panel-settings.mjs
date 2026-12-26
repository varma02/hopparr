// The scenarios of panel-check.mjs about the tabs Quality, Users and Settings, and the parts of desktopEnglish there.
import { api, appears, check, DESKTOP, login, noErrors, recordToasts, shot } from './browser.mjs';
import { adminApi, banner, button, closed, closeSearch, field, formOf, modal, openPanel, openTab, PASSWORD, row, search, STUB, toast, visible } from './panel.mjs';

/** From the manual search, which needs it, to the settings, with the errors on the way. */
export async function siteLogin(page) {
    await button(row(page, 'The Silent Quay'), 'Search manually').click();
    await appears('manual search without a login says so', search(page).locator('p').getByText('nCore needs a new login first'));
    await closeSearch(page);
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
}

export async function discordMessages(page) {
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
    const alertLanguage = async () => (await adminApi(page, 'settings')).alertLanguage;
    check('messages are Hungarian at first', await language.inputValue() === 'hu');
    await language.selectOption('en');
    await page.waitForTimeout(1000);
    check('nothing is saved without the button', await alertLanguage() === 'hu' && await page.evaluate(() => window.toasts.length) === 0);
    await button(formOf(page, 'Discord'), 'Save').click();
    await toast(page, 'message language saved without a webhook', 'Saved.');
    check('and stored', await alertLanguage() === 'en');
    check('the webhook stays', (await adminApi(page, 'discord')).isWebhookSet);
}

/** When Hopparr searches again, and for how long a denied movie stays denied. */
export async function searchAndDenial(page) {
    await field(page, 'Search again after this many hours').fill('12');
    await button(formOf(page, 'Automatic search'), 'Save').click();
    await toast(page, 'retry interval saved', 'Saved.');
    const denial = field(page, 'Can\'t be requested for this many days');
    check('denied movies: three months at first', await denial.inputValue() === '90');
    const denialDays = async () => (await adminApi(page, 'settings')).denialDays;
    for (const [typed, stored] of [['', null], ['30', 30]]) {
        await page.evaluate(() => { window.toasts.length = 0; });
        await denial.fill(typed);
        await button(formOf(page, 'Denied requests'), 'Save').click();
        await toast(page, `denied movies "${typed}" saved`, 'Saved.');
        check(`stored as ${stored}`, await denialDays() === stored);
    }
    await shot(page, 'panel-settings-denied-en');
}

/** From when, and the warning about how Jellyfin reads ahead. */
export async function watchingWhileDownloading(page) {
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
        check(`stored as ${stored}`, (await adminApi(page, 'settings')).watchablePercent === stored);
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
}

export async function webhookRemoval(page) {
    await button(formOf(page, 'Discord'), 'Remove the webhook').click();
    await button(modal(page), 'Cancel').click();
    await closed(page);
    check('webhook kept when cancelled', (await adminApi(page, 'discord')).isWebhookSet);
    await button(formOf(page, 'Discord'), 'Remove the webhook').click();
    await button(modal(page), 'Remove the webhook').click();
    await appears('webhook removed', banner(page, 'No Discord webhook'));
}

/** Their problems in the settings and above the requests. */
export async function libraryAndSiteProblems(page) {
    await page.request.post(`${STUB}/library/CannotLink`);
    await button(formOf(page, 'Library'), 'Check again').click();
    await appears('library problem with its detail', formOf(page, 'Library').getByText('Permission denied'));
    await page.request.post(`${STUB}/site/LayoutChanged`);
    await openTab(page, 'Requests');
    await appears('attention: library, and which', banner(page, 'can\'t create links in the library folder. (/media/series)'));
    await appears('attention: site changed', banner(page, 'unexpected page'));
    await shot(page, 'panel-attention-en');
    await page.request.post(`${STUB}/library/Ok`);
    await page.request.post(`${STUB}/site/Ok`);
}

export async function qualityProfile(page) {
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
    const { profile, retryHours } = await adminApi(page, 'settings');
    check('order', profile.qualities.map(q => q.quality).join() === 'WebDl1080,BluRay720,WebRip1080,WebDl720,WebRip720,BluRay1080,Remux1080,Hdtv1080,Remux2160', JSON.stringify(profile.qualities));
    check('sizes', profile.qualities[8].maxGiB === 40.5 && profile.qualities[8].minGiB === null && profile.qualities[4].lastResortGiB === null);
    check('language tiers', JSON.stringify(profile.languageTiers) === JSON.stringify([
        { audio: ['hu', 'original'], subtitles: [] }, { audio: [], subtitles: ['hu'] }, { audio: ['hu'], subtitles: [] }, { audio: ['en'], subtitles: ['hu'] },
    ]), JSON.stringify(profile.languageTiers));
    check('words and seeders', profile.blockedWords.join('|') === 'cam|hun sub' && profile.minSeeders === 3);
    check('other settings untouched', retryHours === 12);
}

export async function userLimits(page) {
    await openTab(page, 'Users');
    await appears('administrators are exempt', visible(page, '.hopparrLimit').filter({ hasText: 'admin' }).getByText('Administrator, no limit applies'));
    await field(page, 'Movies').selectOption('Custom');
    await field(page, 'How many movies').fill('3');
    await field(page, 'anna: Movies').selectOption('Custom');
    await field(page, 'How many movies').last().fill('10');
    await field(page, 'In how many days').last().fill('30');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await toast(page, 'limits saved', 'Saved.');
    await shot(page, 'panel-users-en');
    const annaId = await page.evaluate(async () => (await ApiClient.getUsers()).find(user => user.Name === 'anna').Id);
    const limits = async () => (await adminApi(page, 'users/limits')).movies.users;
    check('own limit stored', (await limits()).some(l => l.userId.replaceAll('-', '') === annaId && l.mode === 'Custom' && l.limit.count === 10 && l.limit.days === 30));
    check('global limit stored', JSON.stringify((await adminApi(page, 'settings')).globalLimit) === '{"count":3,"days":7}');
    await page.reload();
    await openTab(page, 'Users');
    await field(page, 'anna: Movies').waitFor();
    check('shown again after a reload', await field(page, 'anna: Movies').inputValue() === 'Custom' && await field(page, 'How many movies').last().inputValue() === '10');
    await field(page, 'anna: Movies').selectOption('Blocked');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await page.waitForTimeout(1000);
    check('blocked', (await limits())[0].mode === 'Blocked');
    await field(page, 'anna: Movies').selectOption('Global');
    await button(visible(page, '.hopparrForm'), 'Save').click();
    await page.waitForTimeout(1000);
    check('back to the global limit', (await limits()).length === 0);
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
    noErrors(page);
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

export const settingsScenarios = { containerDown, connection };
