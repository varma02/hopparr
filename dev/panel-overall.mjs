// The scenarios of panel-check.mjs that are about more than one tab, or about who gets in.
import { api, appears, BASE, check, DESKTOP, login, noErrors, PHONE, shot } from './browser.mjs';
import {
    button, closed, closeSearch, field, find, fitsPhone, formOf, found, header, ID, modal, openPanel, openSite, openTab, readableIn, ready, release, row, search, setTheme, STUB, THEMES, visible,
} from './panel.mjs';
import { approveAndDeny, requestsAtFirst } from './panel-requests.mjs';
import { movieSearch, otherWords, requestReleases, slowReleases } from './panel-search.mjs';
import {
    discordMessages, libraryAndSiteProblems, qualityProfile, searchAndDenial, siteLogin, userLimits, watchingWhileDownloading, webhookRemoval,
} from './panel-settings.mjs';

/** One visit to every tab but Movies, Series and Problems. Each part goes on where the one before it has stopped. */
async function desktopEnglish() {
    const page = await login('admin', 'en-US', DESKTOP);
    await page.evaluate(() => { location.hash = '#/dashboard'; });
    await page.locator('a[href*="configurationpage?name=Hopparr"]').click();
    await appears('opens from the dashboard menu', visible(page, '.hopparrTabs'));

    await requestsAtFirst(page);
    await siteLogin(page);
    await discordMessages(page);
    await searchAndDenial(page);
    await watchingWhileDownloading(page);
    await webhookRemoval(page);
    await libraryAndSiteProblems(page);
    await approveAndDeny(page);
    await requestReleases(page);
    await movieSearch(page);
    await otherWords(page);
    await slowReleases(page);
    await qualityProfile(page);
    await userLimits(page);
    noErrors(page);
}

async function phoneHungarian() {
    const page = await login('admin', 'hu-HU', PHONE);
    await openSite(page);
    await row(page, 'Papírlámpások').waitFor();
    const fits = name => fitsPhone(page, name, `panel-phone-${name}-hu`);
    await fits('requests');
    await button(row(page, 'A néma kikötő'), 'Kézi keresés').click();
    await ready(page);
    await fits('releases');
    await appears('upload date', search(page).locator('.hopparrRelease').first().getByText('Feltöltve: 2024. márc. 5.', { exact: true }));
    await release(page, 'CAM').scrollIntoViewIfNeeded();
    await fits('releases-rejected');
    await closeSearch(page, 'Bezárás');
    await openTab(page, 'Filmek');
    await page.locator('#hopparrPanel').getByLabel('Keresés a TMDB-n is').check();
    await find(page, 'nyár', 'Cím vagy IMDb-azonosító', 'Keresés');
    await found(page, 'Régi nyár').waitFor();
    await visible(page, 'h2').getByText('Nincs a könyvtárban').scrollIntoViewIfNeeded();
    await fits('cards');
    await openTab(page, 'Minőség');
    await visible(page, '.hopparrQuality').first().waitFor();
    await button(visible(page, '.hopparrRank').nth(1), 'Feljebb').tap();
    check('moved by tapping', (await visible(page, '.hopparrQualityName').first().innerText()) === 'WEB-DL 1080p');
    await fits('quality');
    await visible(page, '.hopparrLanguages').first().scrollIntoViewIfNeeded();
    await fits('languages');
    await openTab(page, 'Felhasználók');
    await field(page, 'anna: Filmek').selectOption('Custom');
    await fits('users');
    await openTab(page, 'Beállítások');
    await formOf(page, 'nCore').waitFor();
    await fits('settings');
    await formOf(page, 'Discord').scrollIntoViewIfNeeded();
    await fits('settings2');
    await formOf(page, 'Nézés letöltés közben').scrollIntoViewIfNeeded();
    await fits('settings-watching');
    noErrors(page);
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
    const searchIsOpen = async (name, isWanted) => {
        await search(page).waitFor({ state: isWanted ? 'visible' : 'detached', timeout: 5000 }).catch(() => {});
        check(name, await search(page).count() === (isWanted ? 1 : 0));
    };
    const title = name => header(page).getByText(name, { exact: true });

    await openTab(page, 'Users');
    await openTab(page, 'Movies');
    await find(page, 'summer');
    await found(page, 'Old Summer').click();
    await title('Old Summer (1999)').waitFor();
    await button(header(page), 'Manual search').click();
    await release(page, 'REMUX').waitFor();
    await page.goBack();
    await searchIsOpen('back closes the search', false);
    await isOpen('on the page of the movie', 'Movies', title('Old Summer (1999)'));
    await page.goBack();
    await isOpen('back to the movies', 'Movies', found(page, 'Old Summer'));
    check('with what was typed', await field(page, 'Title or IMDb ID').inputValue() === 'summer');
    await page.goBack();
    await isOpen('back to the tab before', 'Users', visible(page, '.hopparrLimit'));
    await page.goBack();
    await isOpen('back to the requests', 'Requests', row(page, 'Paper Lanterns'));
    await page.goBack();
    await page.waitForURL('**/#/dashboard').then(() => check('back from the first one leaves the panel', true), () => check('back from the first one leaves the panel', false, page.url()));
    await page.goForward();
    await isOpen('forward into the panel', 'Requests', row(page, 'Paper Lanterns'));
    for (let i = 0; i < 3; i++) {
        await page.goForward();
        await page.waitForTimeout(300);
    }
    await isOpen('forward to the movie', 'Movies', title('Old Summer (1999)'));

    // Dialogs over the search have their own entries.
    await button(header(page), 'Manual search').click();
    await release(page, 'CAM').waitFor();
    loads = 0;
    const cam = await release(page, 'CAM').elementHandle();
    await button(release(page, 'CAM'), 'Download').click();
    await modal(page).waitFor();
    await page.goBack();
    await closed(page);
    await searchIsOpen('back closes only the upper dialog', true);
    check('the releases were not loaded again', loads === 0 && await cam.evaluate(node => node.isConnected), loads);
    await closeSearch(page);
    await isOpen('closing it by its button stays on the page', 'Movies', title('Old Summer (1999)'));
    await page.reload();
    await isOpen('still there after a reload', 'Movies', title('Old Summer (1999)'));
    await page.goBack();
    await isOpen('and back works', 'Movies', found(page, 'A Plain Link'));
    await page.goForward();
    await title('Old Summer (1999)').waitFor();
    await button(header(page), 'Manual search').click();
    await button(release(page, 'CAM'), 'Download').click();
    await button(modal(page), 'Download').click();
    await isOpen('a confirmed download leads to the requests', 'Requests', row(page, 'Old Summer'));
    await page.waitForTimeout(1000);
    await isOpen('and stays there', 'Requests', row(page, 'Old Summer'));
    await searchIsOpen('without the search', false);
    await page.goBack();
    await isOpen('back to the movie', 'Movies', title('Old Summer (1999)'));

    // From a request to the search of its movie.
    await openTab(page, 'Requests');
    await button(row(page, 'The Silent Quay'), 'Search manually').click();
    await searchIsOpen('the search is open at once', true);
    await closeSearch(page);
    await page.goBack();
    await isOpen('back to the requests', 'Requests', row(page, 'The Silent Quay'));
    await page.goForward();
    await isOpen('forward to the page', 'Movies', title('The Silent Quay (2012)'));
    await page.waitForTimeout(1000);
    await searchIsOpen('which does not open the search again', false);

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
    await isOpen('back in the earlier visit', 'Movies', title('The Silent Quay (2012)'));
    await page.locator('a[href*="configurationpage?name=Hopparr"]').click();
    await openTab(page, 'Movies');
    await page.goBack();
    await isOpen('also after Jellyfin\'s link to this same page', 'Movies', title('The Silent Quay (2012)'));
    noErrors(page);
}

/** The panel in each of Jellyfin's themes. */
async function themes() {
    const page = await login('admin', 'en-US', DESKTOP);
    await openSite(page);
    for (const theme of THEMES) {
        await setTheme(page, theme);
        const readable = (part, scope) => readableIn(page, theme, part, `panel-theme-${theme}-${part}`, scope);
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
        await button(row(page, 'The Long Reel'), 'Stop').click();
        await modal(page).waitFor();
        await readable('dialog', '.hp-modal');
        await button(modal(page), 'Cancel').click();
        await closed(page);
        await button(row(page, 'The Silent Quay'), 'Search manually').click();
        await ready(page);
        await readable('releases', '.hp-modal');
        await closeSearch(page);
        await openTab(page, 'Movies');
        await find(page, 'a plain link');
        await page.waitForFunction(() => document.querySelectorAll('.hopparrMovie').length === 1);
        await readable('movies');
        await found(page, 'A Plain Link').click();
        await visible(page, '.hopparrFile').first().waitFor();
        await readable('movie');
        for (const [tab, content] of [ ['Quality', '.hopparrQuality'], ['Users', '.hopparrLimit'], ['Settings', '.hp-status']]) {
            await openTab(page, tab);
            await visible(page, content).first().waitFor();
            await readable(tab.toLowerCase());
        }
        await button(formOf(page, 'Automatic search'), 'Save').click();
        await visible(page, '.hp-toast .hp-alert').waitFor();
        await readable('toast', '.hp-toast');
        await visible(page, '.hp-toast .hp-alert').waitFor({ state: 'detached' });
    }
    noErrors(page);
}

/** Every error the container can answer has its own text, in both languages. */
async function errors() {
    const codes = ['InvalidInput', 'MovieNotFound', 'SeriesNotFound', 'RequestNotFound', 'WrongStatus', 'SiteLoginRequired', 'SiteCredentialsMissing', 'SiteLoginRejected',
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
    for (const path of ['requests', 'reports', 'settings', 'site', 'discord', 'library', 'users/limits', 'movies/1/releases', 'series/requests', 'series/1/releases', 'library/series', `library/series/${ID}`, `downloads/${'a'.repeat(40)}/episodes`, 'movies?q=a', 'downloads', `downloads/${'a'.repeat(40)}/videos`, 'library/movies', `library/movies/${ID}/versions/${ID}/deletion`, 'media/movies?id=1', 'media/series?id=1']) {
        check(`${path} refused`, (await api(page, `Hopparr/Admin/${path}`, forged)).status === 403);
    }
    const write = await page.evaluate(async id => {
        const headers = { 'Content-Type': 'application/json' };
        ApiClient.setRequestHeaders(headers);
        const call = async (method, path) => (await fetch(ApiClient.getUrl(`Hopparr/Admin/${path}`), { method, headers, body: '{}' })).status;
        return [await call('PUT', 'site/credentials'), await call('PUT', 'discord'), await call('POST', 'site/login'), await call('PATCH', 'settings'),
            await call('POST', `library/movies/${id}/versions/${id}/deletion`), await call('POST', 'movies/1/import'), await call('POST', 'media/movies/deletion'), await call('POST', 'media/series/deletion'),
            await call('POST', `library/series/${id}/deletion`), await call('POST', 'series/1/import'), await call('POST', 'series/1/download'), await call('POST', `series/requests/${id}/stop`),
            await call('PUT', 'users/limits'), await call('POST', `requests/${id}/stop`), await call('POST', `requests/${id}/allow`), await call('POST', `reports/${id}/resolve`)].join();
    }, ID);
    check('writing refused', write === Array(16).fill(403).join(), write);
    check('without a login', await page.evaluate(async () => (await fetch(ApiClient.getUrl('Hopparr/Admin/settings'))).status) === 401);
    await page.goto(`${BASE}/web/#/configurationpage?name=Hopparr`);
    await page.waitForTimeout(3000);
    check('the panel does not open', await page.locator('.hopparrTabs:visible').count() === 0);
}

/** With File Transformation's folder moved away and Jellyfin restarted. */
async function transformationMissing() {
    const page = await login('admin', 'hu-HU', DESKTOP);
    await openPanel(page);
    await appears('the panel warns', page.getByText('szkriptje nem töltődött be'));
    await appears('and works', row(page, 'Papírlámpások'));
    await shot(page, 'panel-script-missing-hu');
}

export const overallScenarios = { desktopEnglish, phoneHungarian, backAndForward, themes, errors, forbidden, transformationMissing };
