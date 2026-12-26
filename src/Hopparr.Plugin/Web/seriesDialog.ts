import { findSeriesInLibrary, getSeries, type RefusalReason, type SeasonView, type SeriesView } from './api';
import { button, element } from './dom';
import { link, mediaDialog } from './mediaDialog';
import { quotaReminder } from './quota';
import { keepUpdated, redraw, sendSeasonRequests } from './requests';
import { spinner } from './requestStatus';
import { seasonState } from './seasonStatus';
import { fill, text } from './texts';
import { seasonName, subtitle } from './titles';

let latest = 0;

/**
 * Opens the dialog once its seasons are known.
 * @param isOnItsPage Then the dialog needs no way there.
 */
export async function openSeries(tvdbId: number, isOnItsPage = false) {
    const [mine, address] = [++latest, location.href];
    Dashboard.showLoadingMsg();
    try {
        const series = await getSeries(tvdbId);
        // After a second click, or once the user has moved on, it would be one dialog too many.
        if (mine === latest && address === location.href) openSeriesDialog(series, isOnItsPage);
    } catch {
        Dashboard.alert(text('unavailable'));
    } finally {
        Dashboard.hideLoadingMsg();
    }
}

/** Requested by nobody, or only by others, whose request the user can join. */
const isChoosable = ({ state, request }: SeasonView) => state === 'Requestable' || state === 'Requested' && !request!.isMine;

function openSeriesDialog(series: SeriesView, isOnItsPage: boolean) {
    const { tvdbId, imdbId } = series.series;
    const { dialog, besidePoster, open, goTo } = mediaDialog({
        ...series.series,
        subtitle: subtitle(series.series),
        icon: 'tv',
        links: {
            ...imdbId ? { IMDb: `https://www.imdb.com/title/${imdbId}/` } : {},
            TVDB: `https://thetvdb.com/dereferrer/series/${tvdbId}`,
        },
    });
    const goToSeries = button('', text('goToSeries'), () => void goTo(findSeriesInLibrary(series.series), text('seriesNotInYourLibrary')));
    besidePoster.append(element('div', 'hopparrAction', goToSeries));

    const all = seasonRow(text('allSeasons'));
    const rows = series.seasons.map(({ number }) => ({ number, ...seasonRow(seasonName(number)) }));
    const chosen = () => rows.filter(row => row.box.checked);
    const status = element('div', '');
    let isSending = false;
    /** Takes the button's place until another season is chosen. */
    let refusal: RefusalReason | undefined;
    const send = button('button-submit', '', async () => {
        isSending = true;
        status.replaceChildren(spinner('sending'));
        redraw();
        refusal = await sendSeasonRequests(series, chosen().map(row => row.number));
        isSending = false;
        status.replaceChildren(refusal ? text(refusal === 'UserBlocked' ? 'seriesBlocked' : refusal) : '');
        for (const row of rows) row.box.checked = false;
        redraw();
    });

    // The rows stay, so that no click is swallowed and the choice and the focus are kept.
    const draw = () => {
        for (const row of rows) {
            const season = series.seasons.find(season => season.number === row.number)!;
            row.state.replaceChildren(...seasonState(season));
            row.setChoosable(isChoosable(season), isSending);
        }
        const choosable = rows.filter(row => !row.box.hidden);
        all.element.classList.toggle('hide', choosable.length < 2);
        all.setChoosable(true, isSending);
        all.box.checked = chosen().length === choosable.length;
        all.box.indeterminate = !all.box.checked && chosen().length > 0;
        const count = chosen().length;
        send.textContent = count === 0 ? text('request') : count === 1 ? text('requestSeason') : fill(text('requestSeasons'), { count: `${count}` });
        send.disabled = count === 0;
        send.classList.toggle('hide', isSending || refusal !== undefined || choosable.length === 0);
        goToSeries.classList.toggle('hide', isOnItsPage || series.seasons.every(season => season.inLibrary === 0));
    };
    const choose = () => {
        refusal = undefined;
        status.replaceChildren();
        draw();
    };
    all.box.addEventListener('change', () => {
        for (const row of rows) row.box.checked = all.box.checked && !row.box.hidden;
        choose();
    });
    for (const row of rows) row.box.addEventListener('change', choose);

    const list = element('div', 'hopparrSeasons', all.element, ...rows.map(row => row.element));
    // TheTVDB's terms ask for the credit.
    dialog.append(list, element('div', 'hopparrAction hopparrSeasonsAction',
        status, send, quotaReminder('series', () => !send.classList.contains('hide')), link('hopparrCredit', text('tvdbCredit'), 'https://thetvdb.com')));
    keepUpdated(list, draw, { series });
    open();
}

function seasonRow(name: string) {
    const box = element('input', '');
    box.type = 'checkbox';
    // Browsers only know the space bar, which a remote doesn't have. Jellyfin's own checkboxes do the same.
    box.addEventListener('keydown', event => {
        if (event.key !== 'Enter') return;
        event.preventDefault();
        box.click();
    });
    const state = element('div', 'hopparrSeasonState');
    const row = element('label', 'hopparrSeason', element('div', '', element('div', '', name), state), box);
    return {
        element: row,
        box,
        state,
        setChoosable: (isChoosable: boolean, isDisabled: boolean) => {
            box.hidden = !isChoosable;
            box.disabled = isDisabled || !isChoosable;
            if (!isChoosable) box.checked = false;
        },
    };
}
