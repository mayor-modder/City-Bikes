import assert from 'node:assert/strict';
import { execSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { catalog, locales, readCatalog, readCatalogs } from './check-locales.mjs';

// Download to a fresh directory. Crowdin must omit unapproved keys entirely.
// Otherwise its English fallback would overwrite translations we already ship.
function download(temp) {
  execSync('crowdin download --export-only-approved --skip-untranslated-strings --no-progress',
    { cwd: temp, stdio: 'inherit' });
}

export function sync(root, { preview = false, fetchApproved = download } = {}) {
  const base = path.join(root, 'CityBikes/Locales');
  const { source, translations } = readCatalogs(base);
  const tempRoot = fs.realpathSync(os.tmpdir());
  const temp = fs.mkdtempSync(path.join(tempRoot, 'city-bikes-crowdin-'));
  const changes = [];
  try {
    fs.copyFileSync(path.join(root, 'crowdin.yml'), path.join(temp, 'crowdin.yml'));
    const english = catalog(path.join(temp, 'CityBikes/Locales'), 'en-US');
    fs.mkdirSync(path.dirname(english), { recursive: true });
    fs.copyFileSync(catalog(base, 'en-US'), english);
    fetchApproved(temp);
    for (const entry of fs.readdirSync(temp, { withFileTypes: true })) {
      if (entry.name === 'CityBikes' || !entry.isDirectory()) continue;
      assert(Object.hasOwn(locales, entry.name), 'Unexpected Crowdin folder ' + entry.name);
      const id = locales[entry.name];
      const approved = readCatalog(catalog(temp, entry.name), source);
      const updated = { ...translations[id], ...approved };
      const keys = Object.keys(approved).filter(key => approved[key] !== translations[id][key]);
      if (!keys.length) continue;
      const ordered = Object.keys(source).filter(k => Object.hasOwn(updated, k));
      const file = catalog(base, id);
      const eol = fs.readFileSync(file, 'utf8').includes('\r\n') ? '\r\n' : '\n';
      const text = (JSON.stringify(updated, ordered, 2) + '\n').replaceAll('\n', eol);
      changes.push({ file, id, keys, text });
    }
  } finally {
    assert(path.dirname(temp) === tempRoot && fs.realpathSync(temp) === temp);
    fs.rmSync(temp, { recursive: true });
  }
  // Finish validating every language before modifying any checked-in file.
  if (!preview) for (const { file, text } of changes) fs.writeFileSync(file, text);
  return changes.map(({ id, keys }) => ({ id, keys }));
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const args = process.argv.slice(2);
  if (args.length > 1 || (args.length && args[0] !== '--preview')) {
    throw new Error('Usage: node sync-translations.mjs [--preview]');
  }
  const preview = args.includes('--preview');
  const changes = sync(import.meta.dirname, { preview });
  for (const { id, keys } of changes) console.log(id, keys.join(', '));
  console.log(changes.reduce((n, change) => n + change.keys.length, 0),
    preview ? 'approved changes available' : 'approved changes applied');
}
