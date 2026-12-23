import { createReport, findInLibrary, getReports, type ReportedItem, type ReportProblem, type ReportView } from './api';
import { button, closeButton, element, poster } from './dom';
import { showItem } from './movieDialog';
import { text } from './texts';

const REPORTABLE = ['Movie', 'Series', 'Season', 'Episode'];
const PROBLEMS: ReportProblem[] = ['Video', 'Audio', 'Subtitles', 'Other'];
let latest = 0;

/** Among the buttons on the page of a movie, series, season or episode that is in the library. */
export async function showReportButton(page: HTMLElement) {
    const mine = ++latest;
    page.querySelector('.hopparrReport')?.remove();
    const itemId = new URLSearchParams(location.hash.split('?')[1]).get('id')!;
    const { Type, LocationType } = await ApiClient.getItem(ApiClient.getCurrentUserId()!, itemId);
    // Jellyfin may show another item on the same page by now. It also lists episodes that nobody has downloaded.
    if (mine !== latest || !REPORTABLE.includes(Type) || LocationType === 'Virtual') return;

    const created = element('button', 'button-flat detailButton emby-button hopparrReport',
        element('div', 'detailButton-content', element('span', 'material-icons detailButton-icon flag')));
    created.type = 'button';
    created.title = created.ariaLabel = text('reportProblem');
    created.addEventListener('click', () => openReportDialog(itemId));
    page.querySelector('.mainDetailButtons > .btnMoreCommands')!.before(created);
}

function openReportDialog(itemId: string) {
    const { createDialog, open, close } = Dashboard.dialogHelper;
    const dialog = createDialog({ removeOnClose: true, scrollY: true });
    dialog.classList.add('hopparrDialog');

    const problem = element('select', 'emby-select-withcolor emby-select', ...PROBLEMS.map(name => new Option(text(`problem${name}`), name)));
    const message = element('textarea', 'emby-input emby-textarea');
    message.rows = 4;
    message.maxLength = 1000;
    problem.addEventListener('change', () => { message.required = problem.value === 'Other'; });
    const send = element('button', 'raised emby-button button-submit', text('sendReport'));
    send.type = 'submit';
    const form = element('form', 'hopparrReportForm',
        element('h2', '', text('reportProblem')),
        element('label', '', text('whatIsWrong'), element('div', 'hopparrSelect', problem, element('span', 'material-icons keyboard_arrow_down'))),
        element('label', '', text('reportMessage'), message),
        element('div', 'hopparrAction', send, button('', text('cancel'), () => close(dialog))));
    form.addEventListener('submit', async event => {
        event.preventDefault();
        send.disabled = true;
        try {
            await createReport(itemId, problem.value as ReportProblem, message.value);
            close(dialog);
            Dashboard.alert(text('reportSent'));
        } catch {
            Dashboard.alert(text('unavailable'));
        }
        send.disabled = false;
    });
    dialog.append(closeButton(() => close(dialog)), form);
    void open(dialog);
}

/** What the user reported, for the page with their requests; empty when that is nothing. */
export async function reportsSection() {
    const reports = await getReports();
    return reports.length === 0 ? [] : [
        element('h2', 'hopparrReportsTitle', text('myReports')),
        element('div', 'itemsContainer vertical-list', ...reports.map(reportRow)),
    ];
}

function reportRow({ item, problem, message, status }: ReportView) {
    const row = element('button', 'listItem listItem-border listItem-button hopparrRow',
        element('div', 'listItemImage', poster(posterOf(item))),
        element('div', 'listItemBody',
            element('div', 'hopparrRowTitle', reportedTitle(item)),
            element('div', '', text(`report${status}`)),
            element('div', 'secondary hopparrReason', [text(`problem${problem}`), message].filter(Boolean).join(' · '))));
    row.type = 'button';
    row.addEventListener('click', () => void openReported(item));
    return row;
}

/** A movie's item changes when its file is replaced, which is how many problems are solved. */
async function openReported(item: ReportedItem) {
    Dashboard.showLoadingMsg();
    const isThere = await ApiClient.getItem(ApiClient.getCurrentUserId()!, item.itemId).then(() => true, () => false);
    const [itemId] = isThere ? [item.itemId]
        : item.tmdbId === null ? []
        : await findInLibrary({ tmdbId: item.tmdbId, imdbId: item.imdbId }).catch(() => []);
    Dashboard.hideLoadingMsg();
    if (itemId) showItem(itemId);
    else Dashboard.alert(text('reportedItemGone'));
}

export const posterOf = (item: ReportedItem) => ApiClient.getUrl(`Items/${item.posterItemId}/Images/Primary`, { maxHeight: '300' });

/** For example "Title (2020)" or "Series · S01E02 · Episode". */
export function reportedTitle({ title, year, season, episode, episodeTitle }: ReportedItem) {
    const twoDigits = (letter: string, number: number | null) => number === null ? '' : `${letter}${`${number}`.padStart(2, '0')}`;
    const name = year === null ? title : `${title} (${year})`;
    return [name, twoDigits('S', season) + twoDigits('E', episode), episodeTitle].filter(Boolean).join(' · ');
}
