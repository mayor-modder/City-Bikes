import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { catalog, locales, readCatalogs } from '../check-locales.mjs';
import { sync } from '../sync-translations.mjs';

const repo = path.resolve(import.meta.dirname, '..');
const base = path.join(repo, 'CityBikes/Locales');

function fixture(t) {
  const parent = fs.realpathSync(os.tmpdir());
  const root = fs.mkdtempSync(path.join(parent, 'city-bikes-translations-test-'));
  t.after(() => {
    assert(path.dirname(root) === parent && fs.realpathSync(root) === root);
    fs.rmSync(root, { recursive: true });
  });
  const dir = path.join(root, 'CityBikes/Locales');
  fs.cpSync(base, dir, { recursive: true });
  fs.copyFileSync(path.join(repo, 'crowdin.yml'), path.join(root, 'crowdin.yml'));
  const snapshot = () => Object.fromEntries(['en-US', ...Object.values(locales)]
    .map(id => [id, fs.readFileSync(catalog(dir, id), 'utf8')]));
  return { root, dir, snapshot };
}

const approved = files => temp => {
  assert(fs.existsSync(path.join(temp, 'crowdin.yml')));
  assert(fs.existsSync(catalog(path.join(temp, 'CityBikes/Locales'), 'en-US')));
  for (const [id, values] of Object.entries(files)) {
    fs.mkdirSync(path.join(temp, id));
    fs.writeFileSync(catalog(temp, id), typeof values === 'string' ? values : JSON.stringify(values));
  }
};

test('every supported language ships its complete catalog under the resource name the game reads', () => {
  const { translations } = readCatalogs(base, { requireComplete: true });
  const project = fs.readFileSync(path.join(repo, 'CityBikes/CityBikes.csproj'), 'utf8');
  assert.equal(Object.keys(translations).length, 11);
  for (const id of Object.keys(translations)) {
    assert(project.includes('Include="Locales/' + id + '/CityBikes.json" WithCulture="false" LogicalName="Bikeshareprototype.Locale.' + id + '.json"'));
  }
});

test('release checks flag a missing key and the next approval can supply it', t => {
  const { root, dir } = fixture(t);
  const file = catalog(dir, 'fr-FR');
  const values = JSON.parse(fs.readFileSync(file, 'utf8'));
  delete values['ui.free'];
  fs.writeFileSync(file, JSON.stringify(values));
  const check = () => readCatalogs(dir, { requireComplete: true });
  assert.throws(check, /fr-FR missing keys: ui.free/);
  sync(root, { fetchApproved: approved({ fr: { 'ui.free': 'Gratuit' } }) });
  assert.equal(check().translations['fr-FR']['ui.free'], 'Gratuit');
});

test('approved edits replace only their keys and repeated syncs make no changes', t => {
  const { root, dir, snapshot } = fixture(t);
  const before = snapshot();
  const fetchApproved = approved({ de: { 'ui.vehicles': 'Kapazität {capacity}, Bestand {count}' } });
  const result = [{ id: 'de-DE', keys: ['ui.vehicles'] }];
  assert.deepEqual(sync(root, { fetchApproved, preview: true }), result);
  assert.deepEqual(snapshot(), before);
  assert.deepEqual(sync(root, { fetchApproved }), result);
  const after = snapshot();
  assert.deepEqual(JSON.parse(after['de-DE']), {
    ...JSON.parse(before['de-DE']), 'ui.vehicles': 'Kapazität {capacity}, Bestand {count}'
  });
  assert.deepEqual(Object.keys(after).filter(id => before[id] !== after[id]), ['de-DE']);
  assert.deepEqual(sync(root, { fetchApproved }), []);
  assert.equal(readCatalogs(dir).translations['de-DE']['ui.vehicles'], 'Kapazität {capacity}, Bestand {count}');
});

test('Crowdin folders keep regional variants and both Chinese scripts distinct', t => {
  const { root, dir } = fixture(t);
  const files = Object.fromEntries(Object.keys(locales).map(id => [id, { 'ui.free': 'Test ' + id }]));
  assert.equal(sync(root, { fetchApproved: approved(files) }).length, 11);
  const { translations } = readCatalogs(dir);
  assert.equal(translations['zh-HANS']['ui.free'], 'Test zh-CN');
  assert.equal(translations['zh-HANT']['ui.free'], 'Test zh-TW');
  assert.equal(translations['pt-BR']['ui.free'], 'Test pt-BR');
  assert.equal(translations['es-ES']['ui.free'], 'Test es-ES');
});

test('an empty approval list or failed download leaves the entire baseline untouched', t => {
  const { root, snapshot } = fixture(t);
  const before = snapshot();
  assert.deepEqual(sync(root, { fetchApproved: approved({}) }), []);
  assert.deepEqual(sync(root, { fetchApproved: approved({ fr: {} }) }), []);
  assert.throws(() => sync(root, { fetchApproved(temp) {
    approved({ de: { 'ui.free': 'Test' } })(temp);
    throw new Error('transfer failed');
  } }), /transfer failed/);
  assert.deepEqual(snapshot(), before);
});

test('any invalid translation rejects the whole batch before writing', t => {
  const { root, snapshot } = fixture(t);
  const before = snapshot();
  for (const bad of [
    { 'ui.emptyCount': '{total}' }, { 'ui.hoursAgo': '{hours} {hours}' },
    { 'ui.free': '<b>Free</b>' }, { 'ui.free': '  ' }, { 'ui.unknown': 'x' },
    { 'ui.free': '{' }, { 'ui.free': null }, '{"ui.free":"A","ui.free":"B"}'
  ]) {
    assert.throws(() => sync(root, { fetchApproved: approved({ de: { 'ui.free': 'Test' }, fr: bad }) }));
  }
  assert.throws(() => sync(root, { fetchApproved: approved({ 'en-US': { 'ui.free': 'Test' } }) }));
  assert.deepEqual(snapshot(), before);
});
