// Checks Hopparr in the browser of an old LG TV, with nothing but a remote's keys. Run by dev/tv-check.sh.
import { connect, sleep } from './old-chrome.mjs';

const [, , port, name, ...chosen] = process.argv;
/** Lets dev/tv-check.sh try again with a new Chrome. */
const NO_ANSWER = 3;
const BASE = 'http://127.0.0.1:8096';
const tv = await connect(port);
if (!tv) process.exit(NO_ANSWER);
let failures = 0;

function check(what, isRight, found = '') {
    console.log(`${isRight ? 'PASS' : 'FAIL'}  ${what}${isRight ? '' : `  ${found}`}`);
    if (!isRight) failures++;
}
const appears = async (what, work, ...values) => check(what, await tv.until(work, ...values));
const isShown = selector => [].some.call(document.querySelectorAll(selector), node => node.offsetParent !== null);
const focused = () => tv.evaluate(() => { const e = document.activeElement; return `${e.tagName}.${e.className} ${(e.title || e.textContent).trim().slice(0, 60)}`; });
const shot = what => tv.shot(new URL(`screenshots/tv-${name}-${what}.png`, import.meta.url).pathname);

/** Presses a key until the focus is on something that matches; says how often. */
async function moveTo(what, key, selector, most = 12) {
    for (let i = 0; i <= most; i++) {
        if (await tv.evaluate(selector => document.activeElement.matches(selector), selector)) {
            check(what, true);
            return true;
        }
        await tv.press(key);
    }
    check(what, false, await focused());
    return false;
}

const inView = () => tv.evaluate(() => {
    const { top, bottom } = document.activeElement.getBoundingClientRect();
    return top >= 0 && bottom <= innerHeight + 1;
});
const noDialog = () => !document.querySelector('.hopparrDialog');

async function search(query) {
    await tv.evaluate(() => { location.hash = '#/search'; });
    await tv.until(() => document.querySelector('#searchTextInput'));
    await sleep(1000);
    await tv.evaluate(() => { const input = document.querySelector('#searchTextInput'); input.focus(); input.select(); });
    await tv.type(query);
    if (!await tv.until(isShown, '.hopparrSearch .card')) {
        check(`finds "${query}"`, false, await tv.evaluate(() => `${location.hash} ${document.querySelector('#searchPage').textContent.trim().slice(0, 200)}`));
        await shot('nothing-found');
    }
    await sleep(700);
}

/** Requesting a movie. */
async function movie() {
    await search('winter');
    await appears('results that are not in the library', isShown, '.hopparrSearch .card');
    await shot('search');
    await moveTo('down to our results', 'ArrowDown', '.hopparrSearch .card');
    check('in view', await inView());
    const first = await focused();
    await tv.press('ArrowRight');
    check('right to the next one', first !== await focused() && await tv.evaluate(() => document.activeElement.matches('.hopparrSearch .card')), await focused());
    await shot('focus');
    const card = await focused();
    await tv.press('Enter');
    await appears('OK opens the dialog', isShown, '.hopparrDialog');
    await sleep(500);
    check('with its poster', await tv.evaluate(() => { const poster = document.querySelector('.hopparrDialogPoster > img'); return !poster || poster.naturalWidth > 0; }));
    await shot('movie');
    check('without links that lead out of the app', await tv.evaluate(() => !document.querySelector('.hopparrDialog .hopparrLinks a')));
    await tv.press('Back');
    await appears('Back closes it', noDialog);
    check('and the focus is where it was', card === await focused(), await focused());
    await tv.evaluate(() => {
        const free = [].find.call(document.querySelectorAll('.hopparrSearch .card'), card => !card.querySelector('.hopparrStatus').textContent);
        free.focus();
        free.click();
    });
    await appears('one that nobody has requested', isShown, '.hopparrDialog');
    await sleep(500);
    check('has the focus on "Request"', await tv.evaluate(() => document.activeElement.matches('.hopparrDialog .hopparrChoice button')), await focused());
    tv.requests.length = 0;
    await tv.press('Enter');
    await appears('OK requests it', () => !document.querySelector('.hopparrDialog .hopparrChoice button') && document.querySelector('.hopparrDialog .hopparrStatus').textContent);
    check('once', tv.requests.filter(r => /^POST .*Hopparr\/Requests/.test(r)).length === 1, tv.requests.join());
    await tv.press('Back');
    await appears('Back to the search', noDialog);
}

/** Requesting a season. */
async function season() {
    await search('riverside');
    await moveTo('down to the show', 'ArrowDown', '.hopparrSearch .card');
    await tv.press('Enter');
    await appears('its seasons', isShown, '.hopparrDialog .hopparrSeason');
    await sleep(500);
    check('have the focus', await tv.evaluate(() => document.activeElement.matches('.hopparrSeason > input')), await focused());
    await tv.press('ArrowDown');
    await tv.press('Enter');
    check('OK ticks one', await tv.evaluate(() => document.activeElement.checked === true), await focused());
    await shot('seasons');
    await tv.press('Enter');
    check('and again unticks it', await tv.evaluate(() => document.activeElement.checked === false));
    await tv.press('Enter');
    await moveTo('down to "Request season"', 'ArrowDown', '.hopparrSeasonsAction .button-submit');
    check('in view', await inView());
    tv.requests.length = 0;
    await tv.press('Enter');
    await sleep(1500);
    check('OK requests it', tv.requests.filter(r => /^POST .*Hopparr\/Series\/\d+\/Requests/.test(r)).length === 1, tv.requests.join());
    await tv.press('Back');
    await appears('Back to the search', noDialog);
}

/** My requests. */
async function requests() {
    await search('winter');
    await moveTo('up to the buttons at the top', 'ArrowUp', '.headerTop button');
    if (!await tv.evaluate(() => document.activeElement.matches('.hopparrTvEntry'))) {
        const isLeft = await tv.evaluate(() => document.activeElement.getBoundingClientRect().left < document.querySelector('.hopparrTvEntry').getBoundingClientRect().left);
        await moveTo('along them to "My requests"', isLeft ? 'ArrowRight' : 'ArrowLeft', '.hopparrTvEntry');
    }
    await tv.press('Enter');
    await appears('OK opens "My requests"', isShown, '.hopparrRow');
    await sleep(500);
    check('beside the number of requests left', await tv.evaluate(() => {
        const list = document.querySelector('.hopparrLists').getBoundingClientRect(), quota = document.querySelector('.hopparrQuotaPlace').getBoundingClientRect();
        return list.width > 1000 && quota.left >= list.right && Math.abs(quota.top - list.top) < 20;
    }));
    check('without reports', await tv.evaluate(() => !document.querySelector('.hopparrReportsTitle')));
    await moveTo('down to the requests', 'ArrowDown', '.hopparrRow');
    await shot('requests');
    await tv.press('Enter');
    await appears('OK opens one', () => document.querySelector('.hopparrDialog') || location.hash.indexOf('#/details') === 0);
    await sleep(700);
    await tv.press('Back');
    await appears('Back to the list', () => !document.querySelector('.hopparrDialog') && location.hash.indexOf('#/hopparr') === 0);
}

/** The page of a show. */
async function show() {
    const show = await tv.resolve(() => ApiClient.getItems(ApiClient.getCurrentUserId(), { Recursive: true, IncludeItemTypes: 'Series' })
        .then(({ Items }) => Items.filter(item => item.Name.indexOf('The Night Ferry') === 0)[0].Id));
    await tv.evaluate(show => { location.hash = `#/details?id=${show}&serverId=${ApiClient.serverId()}`; }, show);
    await appears('the page of a show has "Request more"', isShown, '.hopparrRequestMore');
    await sleep(1000);
    check('but no button for reports', await tv.evaluate(() => !document.querySelector('.hopparrReport')));
    await moveTo('down to the seasons', 'ArrowDown', '#childrenContent .card, #childrenContent .card *', 15);
    await moveTo('right to "Request more"', 'ArrowRight', '.hopparrRequestMore, .hopparrRequestMore *');
    await shot('request-more');
    await tv.press('Enter');
    await appears('OK opens its seasons', isShown, '.hopparrDialog .hopparrSeason');
    await tv.press('Back');
    await appears('Back to the page', noDialog);
}

// The app keeps the login of its last user.
await tv.open(`${BASE}/web/index.html`);
await tv.until(() => window.ApiClient && localStorage.getItem('jellyfin_credentials') && document.querySelector('#loginPage, #indexPage'));
await sleep(1500); // It may still go from one to the other, and would lose what comes next.
const { AccessToken, User } = await fetch(`${BASE}/Users/AuthenticateByName`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Authorization: `MediaBrowser Client="tv", Device="tv", DeviceId="tv-${name}", Version="1"` },
    body: JSON.stringify({ Username: 'anna', Pw: 'anna-test' }),
}).then(r => r.json());
await tv.evaluate((token, user) => {
    const credentials = JSON.parse(localStorage.getItem('jellyfin_credentials'));
    credentials.Servers[0].AccessToken = token;
    credentials.Servers[0].UserId = user;
    localStorage.setItem('jellyfin_credentials', JSON.stringify(credentials));
    localStorage.setItem('enableAutoLogin', 'true');
}, AccessToken, User.Id);
await tv.open('about:blank');
await sleep(300);
tv.errors.length = 0;
await tv.open(`${BASE}/web/index.html`);
await appears('the home screen', isShown, '#indexPage .card');
check('in the layout for TVs', await tv.evaluate(() => document.documentElement.classList.contains('layout-tv')));

const parts = { movie, season, requests, show };
for (const part of chosen.length ? chosen : Object.keys(parts)) await parts[part]();
check('no script errors', tv.errors.length === 0, [...new Set(tv.errors)].join('\n'));
tv.close();
process.exit(failures ? 1 : 0);
