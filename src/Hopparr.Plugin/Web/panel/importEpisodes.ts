import type { SeriesResult } from '../api';
import { element } from '../dom';
import { fill } from '../texts';
import { type DownloadedEpisode, post } from './api';
import { seasonOf } from './deletion';
import { effectOn, episodeNames, episodesOf, replacementWarnings } from './episodes';
import { actionButton, numberInput } from './forms';
import { chooseFromTorrent } from './importFile';
import { size } from './releases';
import { texts } from './texts';
import { alert } from './ui';

/** Lets the admin say which videos of a torrent are which episodes of a season. What their names say is filled in. */
export async function chooseEpisodes(series: Pick<SeriesResult, 'tvdbId' | 'imdbId' | 'title' | 'year'>, season: number, hash?: string) {
    const present = (await episodesOf(series))(season);
    return chooseFromTorrent<DownloadedEpisode>(seasonOf(series, season), 'episodes', (videos, hash, onUsed) => {
        const rows = videos
            .toSorted((a, b) => a.path.localeCompare(b.path, undefined, { numeric: true }))
            .map(({ path, sizeBytes, ...named }) => {
                const isOfSeason = named.season === null || named.season === season;
                const episode = numberInput(isOfSeason ? named.episode : null, 1);
                episode.ariaLabel = `${texts().episode}: ${path}`;
                episode.placeholder = '–';
                return { path, episode, root: element('label', 'hopparrEpisodeFile',
                    element('span', 'hopparrRowBody', element('span', '', path), element('span', 'hopparrMuted', size(sizeBytes))), episode) };
            });
        /** Without an episode a file is skipped. */
        const chosen = () => rows.filter(({ episode }) => episode.value !== '');

        const use = actionButton('', async () => {
            const files = chosen().map(({ path, episode }) => ({ path, episode: episode.valueAsNumber }));
            await post(`series/${series.tvdbId}/import`, { hash, season, files });
            onUsed();
        }, 'hp-btn-primary', 'check');
        const useLabel = use.appendChild(element('span', ''));
        const notes = element('div', 'hopparrAlerts');
        const check = () => {
            const numbers = chosen().map(({ episode }) => episode.valueAsNumber);
            const twice = numbers.filter((number, i) => numbers.indexOf(number) !== i);
            for (const { episode } of rows) episode.ariaInvalid = `${!episode.validity.valid || twice.includes(episode.valueAsNumber)}`;
            notes.replaceChildren(...twice.length > 0
                ? [alert(fill(texts().chosenTwice, { episodes: episodeNames(twice) }), 'error', 'error_outline')]
                : replacementWarnings(effectOn(present, episode => numbers.includes(episode))).map(warning => alert(warning, 'warning', 'warning')));
            useLabel.textContent = numbers.length > 1 ? fill(texts().useFiles, { count: `${numbers.length}` }) : texts().useFile;
            use.disabled = numbers.length === 0 || twice.length > 0 || rows.some(({ episode }) => !episode.validity.valid);
        };
        for (const { episode } of rows) episode.addEventListener('input', check);
        check();
        return {
            files: [element('p', 'hopparrHelp', texts().episodesHelp), element('div', 'hopparrFiles', ...rows.map(({ root }) => root)), notes],
            use,
        };
    }, hash);
}
