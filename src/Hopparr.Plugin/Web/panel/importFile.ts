import { element } from '../dom';
import { percent } from '../texts';
import { titleOf } from '../titles';
import { type DownloadedVideo, type DownloadView, explain, get, post } from './api';
import { actionButton, choice, field, input } from './forms';
import { size } from './size';
import { texts } from './texts';
import { badge, button, emptyState, harmlessButton, modal, problemAlert, toast, waiting } from './ui';

/** Every word has to be somewhere in the name: release names have dots instead of spaces, and the year in between. */
const matches = (name: string, typed: string) => typed.toLowerCase().split(/\s+/).every(word => name.toLowerCase().includes(word));

/** What is shown of a chosen torrent. */
export interface TorrentContent {
    files: Node[];
    /** Sends the choice. After it the dialog closes. */
    use: HTMLButtonElement;
}

/**
 * Lets the admin choose a torrent in qBittorrent, and then what of it to use, whatever its name is. With a hash it starts at that
 * torrent. Tells whether something was chosen.
 * @param showFiles Gets what to call when the choice was sent.
 * @param query Goes along when the files are asked for.
 */
export async function chooseFromTorrent<T>(title: string, kind: 'videos' | 'episodes', showFiles: (files: T[], torrentHash: string, onUsed: () => void) => TorrentContent, hash?: string, query?: Record<string, string>) {
    const dialog = modal();
    const heading = `${texts().importDownload}: ${title}`;
    const cancel = () => harmlessButton(texts().cancel, dialog.close);
    let isChosen = false;
    const onUsed = () => {
        toast(texts().importStarted);
        isChosen = true;
        dialog.close();
    };

    const load = async <L>(path: string, actions: Node[], show: (loaded: L) => void, query?: Record<string, string>) => {
        dialog.show(heading, [waiting()], [cancel(), ...actions]);
        try {
            show(await get<L>(path, query));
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
        const created = element('button', 'hopparrChoice', element('span', 'hopparrRowBody',
            element('span', '', torrent.name),
            element('span', 'hopparrBadges', badge(size(torrent.sizeBytes)), badge(percent(torrent.progress), torrent.progress === 1 ? 'success' : 'info'))));
        created.type = 'button';
        created.addEventListener('click', () => void showTorrent(torrent.hash));
        return created;
    };

    const showTorrent = (hash: string) => {
        const others = button(texts().otherTorrents, () => void showTorrents());
        return load<T[]>(`downloads/${hash}/${kind}`, [others], found => {
            const { files, use } = showFiles(found, hash, onUsed);
            dialog.show(heading, found.length > 0 ? files : [emptyState(texts().noVideos, 'videocam_off')], [cancel(), others, use]);
        }, query);
    };

    void (hash ? showTorrent(hash) : showTorrents());
    await dialog.open();
    return isChosen;
}

/** Lets the admin use a video of a torrent as this movie. */
export const chooseFile = (movie: { tmdbId: number; title: string; year: number | null }, hash?: string) => chooseFromTorrent<DownloadedVideo>(titleOf(movie), 'videos', (videos, hash, onUsed) => {
    const choices = videos.map(({ path, sizeBytes }) => ({ path, ...choice('hopparrVideo', path, badge(size(sizeBytes))) }));
    const use = actionButton(texts().useFile, async () => {
        const { path } = choices.find(({ input }) => input.checked)!;
        await post(`movies/${movie.tmdbId}/import`, { hash, path });
        onUsed();
    }, 'hp-btn-primary', 'check');
    use.disabled = true;
    for (const { input } of choices) input.addEventListener('change', () => { use.disabled = false; });
    return { files: [element('div', 'hopparrFiles', ...choices.map(({ root }) => root))], use };
}, hash);
