import { element } from '../dom';
import { type AllowedQuality, get, type LanguageTier, QUALITIES, type Quality, type QualityProfile, saveSettings, type ServerSettings } from './api';
import { field, loadedSection, longForm, numberInput, select, textarea } from './forms';
import { languageName, LANGUAGES, ORIGINAL } from './languages';
import { texts } from './texts';
import { button, card, cardTitle, icon, iconButton, toast } from './ui';

/** One profile for movies and one for series, of which one is shown. Each keeps what was typed into it. */
export const profileSection = () => loadedSection(async () => {
    const { profile, seriesProfile } = await get<ServerSettings>('settings');
    const movies: ProfileForm = profileForm(profile, texts().qualitiesHelp, texts().sameAsSeries, () => series,
        changed => saveSettings({ profile: changed }));
    const series: ProfileForm = profileForm(seriesProfile, `${texts().qualitiesHelp} ${texts().episodeSizesHelp}`, texts().sameAsMovies, () => movies,
        changed => saveSettings({ seriesProfile: changed }));
    const kinds = [{ name: texts().movies, form: movies.root }, { name: texts().series, form: series.root }];
    const shown = element('div', '');
    const buttons = kinds.map(({ name, form }) => {
        const created = element('button', 'hp-tab', name);
        created.type = 'button';
        created.addEventListener('click', () => {
            for (const button of buttons) button.ariaPressed = `${button === created}`;
            shown.replaceChildren(form);
        });
        return created;
    });
    buttons[0]!.click();
    return [element('div', 'hp-tabs hopparrSwitch', ...buttons), shown];
});

/** With what the other form copies from it: as it is shown now, saved or not. */
interface ProfileForm {
    root: HTMLElement;
    languageTiers: LanguageTier[];
    rules: (HTMLInputElement | HTMLTextAreaElement)[];
}

function profileForm(profile: QualityProfile, qualitiesHelp: string, copyLabel: string, other: () => ProfileForm, save: (profile: QualityProfile) => Promise<unknown>): ProfileForm {
    const qualities = rankedList(profile.qualities, qualityRow);
    const addQuality = adder(texts().addQuality,
        () => (Object.keys(QUALITIES) as Quality[])
            .filter(quality => quality !== 'Unknown' && !profile.qualities.some(allowed => allowed.quality === quality))
            .map(quality => [quality, QUALITIES[quality]]),
        quality => qualities.add({ quality: quality as Quality, minGiB: null, maxGiB: null, lastResortGiB: null }));
    const tiers = rankedList(profile.languageTiers, tierRow);
    const minSeeders = numberInput(profile.minSeeders, 0);
    minSeeders.required = true;
    minSeeders.classList.add('hopparrShort');
    const preferredWords = textarea(profile.preferredWords.join('\n'));
    const blockedWords = textarea(profile.blockedWords.join('\n'));
    const rules = [minSeeders, preferredWords, blockedWords];
    const copyableCard = (iconName: string, title: string, copy: () => void, ...content: Node[]) => element('section', 'hp-card',
        element('div', 'hopparrTitleRow', cardTitle(iconName, title), button(copyLabel, copy, '', 'content_copy')),
        ...content);

    const root = longForm(
        async () => {
            await save({
                ...profile,
                minSeeders: minSeeders.valueAsNumber,
                preferredWords: lines(preferredWords),
                blockedWords: lines(blockedWords),
            });
            toast(texts().saved);
        },
        card('high_quality', texts().qualities,
            element('p', 'hopparrHelp', qualitiesHelp),
            qualities.root,
            addQuality),
        copyableCard('translate', texts().languages, () => tiers.replace(structuredClone(other().languageTiers)),
            element('p', 'hopparrHelp', texts().languagesHelp),
            tiers.root,
            button(texts().addTier, () => tiers.add({ audio: [], subtitles: [] }), 'hopparrAdder', 'add')),
        copyableCard('tune', texts().otherRules, () => other().rules.forEach(({ value }, i) => { rules[i]!.value = value; }),
            field(texts().minSeeders, minSeeders),
            element('div', 'hopparrColumns',
                field(texts().preferredWords, preferredWords, texts().preferredWordsHelp),
                field(texts().blockedWords, blockedWords, texts().blockedWordsHelp))));
    return { root, languageTiers: profile.languageTiers, rules };
}

const lines = (words: HTMLTextAreaElement) => words.value.split('\n').map(word => word.trim()).filter(word => word);

function qualityRow(allowed: AllowedQuality) {
    const size = (label: string, key: 'minGiB' | 'maxGiB' | 'lastResortGiB') => {
        const created = numberInput(allowed[key], 0, 'any');
        created.addEventListener('input', () => {
            allowed[key] = Number.isNaN(created.valueAsNumber) ? null : created.valueAsNumber;
        });
        return field(label, created);
    };
    return element('div', 'hopparrQuality',
        element('div', 'hopparrQualityName', QUALITIES[allowed.quality]),
        element('div', 'hopparrSizes',
            size(texts().minSize, 'minGiB'), size(texts().maxSize, 'maxGiB'), size(texts().lastResort, 'lastResortGiB')));
}

function tierRow(tier: LanguageTier) {
    return element('div', 'hopparrTier',
        languageSet('volume_up', texts().audio, tier.audio, [ORIGINAL, ...LANGUAGES]),
        languageSet('subtitles', texts().subtitles, tier.subtitles, LANGUAGES));
}

function languageSet(iconName: string, label: string, chosen: string[], choices: string[]) {
    const root = element('div', 'hopparrLanguages');
    const draw = () => {
        const chips = chosen.map(code => {
            const remove = iconButton('close', `${texts().remove}: ${languageName(code)}`, () => {
                chosen.splice(chosen.indexOf(code), 1);
                draw();
            });
            return element('span', 'hp-badge hp-primary hopparrChip', languageName(code), remove);
        });
        const add = adder(texts().addLanguage,
            () => choices.filter(code => !chosen.includes(code)).map(code => [code, languageName(code)]),
            code => {
                chosen.push(code);
                draw();
            });
        root.replaceChildren(
            element('span', 'hopparrLanguagesLabel', icon(iconName), label),
            ...chips.length > 0 ? chips : [element('span', 'hopparrMuted', texts().anyLanguage)],
            add);
    };
    draw();
    return root;
}

/** Offers what is left to add. */
function adder(label: string, options: () => [value: string, label: string][], add: (value: string) => void) {
    const created = select([]);
    created.classList.add('hopparrAdder');
    created.ariaLabel = label;
    const fill = () => created.replaceChildren(new Option(label, ''), ...options().map(([value, label]) => new Option(label, value)));
    fill();
    // The list may have changed since it was filled.
    created.addEventListener('focus', fill);
    created.addEventListener('change', () => {
        add(created.value);
        fill();
    });
    return created;
}

/** Edits the array itself: its items can be moved, removed and added. */
function rankedList<T extends object>(items: T[], drawItem: (item: T) => Node) {
    const root = element('div', 'hopparrRanks');
    const rows = new Map<T, Node>();
    const draw = () => root.replaceChildren(...items.map(item => rows.get(item)!));
    const addRow = (item: T) => {
        const move = (icon: string, label: string, offset: 1 | -1) => {
            const created = iconButton(icon, label, () => {
                const from = items.indexOf(item);
                items.splice(from, 1);
                items.splice(from + offset, 0, item);
                draw();
                // Moving the row took the focus away.
                created.focus();
            });
            created.classList.add(offset < 0 ? 'hopparrUp' : 'hopparrDown');
            return created;
        };
        rows.set(item, element('div', 'hopparrRank',
            drawItem(item),
            element('div', 'hopparrRankButtons',
                move('arrow_upward', texts().moveUp, -1),
                move('arrow_downward', texts().moveDown, 1),
                iconButton('delete', texts().remove, () => {
                    items.splice(items.indexOf(item), 1);
                    draw();
                }))));
    };
    items.forEach(addRow);
    draw();
    return {
        root,
        add: (item: T) => {
            items.push(item);
            addRow(item);
            draw();
        },
        replace: (others: T[]) => {
            items.splice(0, items.length, ...others);
            items.forEach(addRow);
            draw();
        },
    };
}
