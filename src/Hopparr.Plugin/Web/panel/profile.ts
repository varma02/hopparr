import { button, element } from '../dom';
import { type AllowedQuality, get, type LanguageTier, QUALITIES, type Quality, saveSettings, type ServerSettings } from './api';
import { field, form, iconButton, loadedSection, numberInput, select, textareaField } from './forms';
import { languageName, LANGUAGES, ORIGINAL } from './languages';
import { texts } from './texts';

export const profileSection = () => loadedSection(async () => {
    const { profile } = await get<ServerSettings>('settings');

    const qualities = rankedList(profile.qualities, qualityRow);
    const addQuality = adder(texts().addQuality,
        () => (Object.keys(QUALITIES) as Quality[])
            .filter(quality => quality !== 'Unknown' && !profile.qualities.some(allowed => allowed.quality === quality))
            .map(quality => [quality, QUALITIES[quality]]),
        quality => qualities.add({ quality: quality as Quality, minGiB: null, maxGiB: null, lastResortGiB: null }));
    const tiers = rankedList(profile.languageTiers, tierRow);
    const minSeeders = numberInput(texts().minSeeders, profile.minSeeders, 0);
    minSeeders.required = true;
    const preferredWords = textareaField(texts().preferredWords, profile.preferredWords.join('\n'), texts().preferredWordsHelp);
    const blockedWords = textareaField(texts().blockedWords, profile.blockedWords.join('\n'), texts().blockedWordsHelp);

    return [form(texts().qualities, texts().save,
        async () => {
            await saveSettings({
                profile: {
                    ...profile,
                    minSeeders: minSeeders.valueAsNumber,
                    preferredWords: lines(preferredWords.area),
                    blockedWords: lines(blockedWords.area),
                },
            });
            Dashboard.alert(texts().saved);
        },
        element('p', 'fieldDescription', texts().qualitiesHelp),
        qualities.root,
        addQuality,
        element('h2', 'sectionTitle', texts().languages),
        element('p', 'fieldDescription', texts().languagesHelp),
        tiers.root,
        button('', texts().addTier, () => tiers.add({ audio: [], subtitles: [] })),
        element('h2', 'sectionTitle', texts().otherRules),
        field(minSeeders),
        preferredWords.root,
        blockedWords.root)];
});

const lines = (words: HTMLTextAreaElement) => words.value.split('\n').map(word => word.trim()).filter(word => word);

function qualityRow(allowed: AllowedQuality) {
    const size = (label: string, key: 'minGiB' | 'maxGiB' | 'lastResortGiB') => {
        const created = numberInput(label, allowed[key], 0, 'any');
        created.addEventListener('input', () => {
            allowed[key] = Number.isNaN(created.valueAsNumber) ? null : created.valueAsNumber;
        });
        return field(created);
    };
    return element('div', 'hopparrQuality',
        element('div', 'hopparrQualityName', QUALITIES[allowed.quality]),
        element('div', 'hopparrSizes',
            size(texts().minSize, 'minGiB'), size(texts().maxSize, 'maxGiB'), size(texts().lastResort, 'lastResortGiB')));
}

function tierRow(tier: LanguageTier) {
    return element('div', '',
        languageSet(texts().audio, tier.audio, [ORIGINAL, ...LANGUAGES]),
        languageSet(texts().subtitles, tier.subtitles, LANGUAGES));
}

function languageSet(label: string, chosen: string[], choices: string[]) {
    const root = element('div', 'hopparrLanguages');
    const draw = () => {
        const chips = chosen.map(code => {
            const remove = iconButton('close', `${texts().remove}: ${languageName(code)}`, () => {
                chosen.splice(chosen.indexOf(code), 1);
                draw();
            });
            return element('span', 'hopparrChip', languageName(code), remove);
        });
        const add = adder(texts().addLanguage,
            () => choices.filter(code => !chosen.includes(code)).map(code => [code, languageName(code)]),
            code => {
                chosen.push(code);
                draw();
            });
        root.replaceChildren(element('span', '', label), ...chips.length > 0 ? chips : [element('span', 'secondary', texts().anyLanguage)], add);
    };
    draw();
    return root;
}

/** Offers what is left to add. */
function adder(label: string, options: () => [value: string, label: string][], add: (value: string) => void) {
    const created = select('', []);
    created.setAttribute('aria-label', label);
    const fill = () => created.replaceChildren(new Option(label, ''), ...options().map(([value, label]) => new Option(label, value)));
    fill();
    // The list may have changed since it was filled.
    created.addEventListener('focus', fill);
    created.addEventListener('change', () => {
        add(created.value);
        fill();
    });
    return field(created);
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
        rows.set(item, element('div', 'listItem-border hopparrRank',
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
    };
}
