import { element } from '../dom';
import { language } from '../texts';
import { type DownloadedVideo, type DownloadView, explain, get, post } from './api';
import { titleOf } from './deletion';
import { actionButton, choice, field, input } from './forms';
import type { MovieToFind } from './navigation';
import { size } from './releases';
import { texts } from './texts';
import { badge, button, emptyState, harmlessButton, modal, problemAlert, toast, waiting } from './ui';

/** Every word has to be somewhere in the name: release names have dots instead of spaces, and the year in between. */
const matches = (name: string, typed: string) => typed.toLowerCase().split(/\s+/).every(word => name.toLowerCase().includes(word));

/**
 * Lets the admin use a file of a torrent in qBittorrent as this movie, whatever its name is. With a hash it starts at that
 * torrent's files. Tells whether one was chosen.
 */
export async function chooseFile(movie: MovieToFind, hash?: string) {
    const dialog = modal();
    const heading = `${texts().fileFromQBittorrent}: ${titleOf(movie)}`;
    const cancel = () => harmlessButton(texts().cancel, dialog.close);
    let isChosen = false;

    const load = async <T>(path: string, actions: Node[], show: (loaded: T) => void) => {
        dialog.show(heading, [waiting()], [cancel(), ...actions]);
        try {
            show(await get<T>(path));
        } catch (error) {
            dialog.show(heading, [problemAlert(await explain(error))], [cancel(), ...actions]);
        }
    };

    const showTorrents = () => load<DownloadView[]>('downloads', [], torrents => {
        const filter = input('search');
        filter.autofocus = true;
        const rows = element('div', 'hopparrFiles');
        const draw = () => {
            const found = torrents.filter(torrent => matches(torrent.name, filter.value));
            rows.replaceChildren(...found.length > 0 ? found.map(torrentRow) : [emptyState(texts().noTorrents, 'search_off')]);
        };
        filter.addEventListener('input', draw);
        draw();
        dialog.show(heading, [field(texts().filterByName, filter), rows], [button(texts().cancel, dialog.close)]);
    });

    const torrentRow = (torrent: DownloadView) => {
        const progress = new Intl.NumberFormat(language(), { style: 'percent' }).format(torrent.progress);
        const created = element('button', 'hopparrChoice', element('span', 'hopparrRowBody',
            element('span', '', torrent.name),
            element('span', 'hopparrBadges', badge(size(torrent.sizeBytes)), badge(progress, torrent.progress === 1 ? 'success' : 'info'))));
        created.type = 'button';
        created.addEventListener('click', () => void showVideos(torrent.hash));
        return created;
    };

    const showVideos = (hash: string) => {
        const others = button(texts().otherTorrents, () => void showTorrents());
        return load<DownloadedVideo[]>(`downloads/${hash}/videos`, [others], videos => {
            const choices = videos.map(({ path, sizeBytes }) => ({ path, ...choice('hopparrVideo', path, badge(size(sizeBytes))) }));
            const use = actionButton(texts().useFile, async () => {
                const { path } = choices.find(({ input }) => input.checked)!;
                await post(`movies/${movie.tmdbId}/import`, { hash, path });
                toast(texts().importStarted);
                isChosen = true;
                dialog.close();
            }, 'hp-btn-primary', 'check');
            use.disabled = true;
            for (const { input } of choices) input.addEventListener('change', () => { use.disabled = false; });
            dialog.show(heading,
                videos.length > 0 ? [element('div', 'hopparrFiles', ...choices.map(({ root }) => root))] : [emptyState(texts().noVideos, 'videocam_off')],
                [cancel(), others, use]);
        });
    };

    void (hash ? showVideos(hash) : showTorrents());
    await dialog.open();
    return isChosen;
}
