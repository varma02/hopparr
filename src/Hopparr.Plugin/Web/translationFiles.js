import { readdirSync, readFileSync } from 'node:fs';

/** Runs while bun bundles the scripts, which then contain what it returns: one part of every file in translations/, by language. */
export function readTranslations(part) {
    const folder = new URL('../../../translations/', import.meta.url);
    return Object.fromEntries(readdirSync(folder)
        .filter(file => file.endsWith('.json'))
        .map(file => [file.slice(0, -'.json'.length).toLowerCase(), JSON.parse(readFileSync(new URL(file, folder), 'utf8'))[part] ?? {}]));
}
