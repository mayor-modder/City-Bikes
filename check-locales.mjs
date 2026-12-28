import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

// Crowdin's export folders differ from the game's locale IDs.
export const locales = {
  da: 'da-DK', 'sv-SE': 'sv-SE', de: 'de-DE', 'es-ES': 'es-ES', fr: 'fr-FR', it: 'it-IT', ja: 'ja-JP', ko: 'ko-KR',
  nl: 'nl-NL', pl: 'pl-PL', 'pt-BR': 'pt-BR', ru: 'ru-RU', 'zh-CN': 'zh-HANS', 'zh-TW': 'zh-HANT'
};
export const catalog = (root, id) => path.join(root, id, 'CityBikes.json');
const tokens = text => (text.match(/\{\w+\}/g) || []).sort();

export function readCatalog(file, source) {
  const raw = new TextDecoder('utf-8', { fatal: true }).decode(fs.readFileSync(file));
  const data = JSON.parse(raw);
  assert(data && typeof data === 'object' && !Array.isArray(data), file);
  const keys = [...raw.matchAll(/"(?:[^"\\]|\\.)*"(\s*:)?/g)].filter(match => match[1]);
  assert.equal(Object.keys(data).length, keys.length, file + ' duplicate or nested keys');
  for (const [key, value] of Object.entries(data)) {
    const context = file + ' ' + key;
    assert(/^[a-z]+\.[A-Za-z0-9]+$/.test(key), context);
    assert(typeof value === 'string' && value.trim() && !/[<>\u0000-\u001f\ufffd]/.test(value), context);
    assert(!/[{}]/.test(value.replace(/\{\w+\}/g, '')), context);
    if (source) {
      assert(Object.hasOwn(source, key), 'Unknown key ' + context);
      assert.deepEqual(tokens(value), tokens(source[key]), 'Placeholder mismatch ' + context);
    }
  }
  return data;
}

export function readCatalogs(root, { requireComplete = false } = {}) {
  const ids = ['en-US', ...Object.values(locales)];
  const folders = fs.readdirSync(root, { withFileTypes: true }).filter(d => d.isDirectory());
  assert.deepEqual(folders.map(d => d.name).sort(), ids.sort(), 'Expected a folder for each supported locale');
  const source = readCatalog(catalog(root, 'en-US'));
  assert(Object.keys(source).length > 0, 'Empty source catalog');
  const translations = {};
  for (const id of Object.values(locales)) {
    translations[id] = readCatalog(catalog(root, id), source);
    assert(Object.keys(translations[id]).length, 'Empty catalog ' + id);
    if (requireComplete) {
      const missing = Object.keys(source).filter(key => !Object.hasOwn(translations[id], key));
      assert(!missing.length, id + ' missing keys: ' + missing.join(', '));
    }
  }
  return { source, translations };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const { source, translations } = readCatalogs(path.join(import.meta.dirname, 'CityBikes/Locales'),
    { requireComplete: true });
  for (const [id, data] of Object.entries(translations)) {
    console.log(id, Object.keys(data).length, 'of', Object.keys(source).length);
  }
}
