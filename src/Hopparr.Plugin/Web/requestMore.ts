import { searchSeries } from './api';
import { button, element } from './dom';
import { openSeries } from './seriesDialog';
import { text } from './texts';

let latest = 0;
let redraws: MutationObserver | undefined;

/**
 * On the page of a show that is in the library: a card after the last season. On phones, where the seasons scroll sideways
 * and the card could be far away, a button beside their title instead.
 */
export async function showRequestMore(page: HTMLElement, shown: Promise<JellyfinItem>) {
    const mine = ++latest;
    redraws?.disconnect();
    page.querySelector('.hopparrRequestMore')?.remove();
    const { Type, ProviderIds } = await shown;
    const tvdbId = Type === 'Series' ? await findTvdbId(ProviderIds) : undefined;
    // Jellyfin may show another item on the same page by now.
    if (mine !== latest || !tvdbId) return;
    const onOpen = () => void openSeries(tvdbId, true);
    if (document.documentElement.classList.contains('layout-mobile')) {
        // Jellyfin writes the title into the first element there, and shows both when it has the seasons.
        page.querySelector('#listChildrenCollapsible > .sectionTitle')!.append(button('hopparrRequestMore', text('requestMore'), onOpen));
        return;
    }
    const seasons = page.querySelector('#childrenContent > .itemsContainer')!;
    const card = requestMoreCard(onOpen);
    seasons.append(card);
    // Jellyfin replaces everything in there when it has the seasons, which can be later than this.
    redraws = new MutationObserver(() => { if (!seasons.contains(card)) seasons.append(card); });
    redraws.observe(seasons, { childList: true });
}

/** By the IMDb ID, only a show that has something left to request is found. */
const findTvdbId = async ({ Tvdb, Imdb }: JellyfinItem['ProviderIds']) =>
    Number(Tvdb) || (Imdb ? (await searchSeries(Imdb).catch(() => []))[0]?.tvdbId : undefined);

/** Like Jellyfin's card of a season without a picture: the picture and the name lead to the same. */
function requestMoreCard(onOpen: () => void) {
    const image = element('button', 'cardImageContainer coveredImage cardContent hopparrCardPoster', element('span', 'cardImageIcon material-icons add'));
    image.ariaLabel = text('requestMore');
    const name = element('button', 'textActionButton', text('requestMore'));
    for (const part of [image, name]) {
        part.type = 'button';
        part.addEventListener('click', onOpen);
    }
    return element('div', 'card overflowPortraitCard hopparrCard hopparrRequestMore',
        element('div', 'cardBox cardBox-bottompadded',
            element('div', 'cardScalable', element('div', 'cardPadder cardPadder-overflowPortrait'), image),
            element('div', 'cardText cardTextCentered cardText-first', element('bdi', '', name))));
}
