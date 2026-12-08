import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createUpdateChecker, fetchWatchRelease } from './app-updates.mjs';
import { stageWatchManifest } from './stage-watch-manifest.mjs';

const source = JSON.parse(readFileSync(new URL('../package.json', import.meta.url), 'utf8'));
const manifest = stageWatchManifest({ version: '0.3.4', type: 'module' }, source);
const repo = manifest.envguardcc.updateRepository;
const version = '0.3.4-watch.10';
const tag = 'v' + version;
const setup = 'EnvGuardCC-DesktopWatch-Setup-' + version + '-x64.exe';
const zip = 'EnvGuardCC-DesktopWatch-' + version + '-x64.zip';
const url = (name) => `https://github.com/${repo}/releases/download/${tag}/${name}`;
const asset = (name) => ({ name, state: 'uploaded', size: 128, browser_download_url: url(name) });
const release = { tag_name: tag, draft: false, prerelease: true, assets: [asset(setup), asset(zip)] };
const check = (data, options = {}) => createUpdateChecker({
  manifest, platform: 'win32', arch: 'x64', loadRelease: async () => data, ...options,
}).check();

test('watch Windows uses its own version, assets and repository without calling the upstream relay', async () => {
  const result = await check(release, {
    endpoint: 'https://example.org/upstream',
    loadRelayRelease: assert.fail,
    loadRelease: async repository => { assert.equal(repository, repo); return release; },
  });
  assert.equal(result.currentVersion, source.desktopWatchVersion);
  assert.equal(result.status, 'available');
  assert.equal(result.downloadUrl, url(setup));
  assert.equal(result.releasesUrl, 'https://github.com/' + repo + '/releases');
  assert.equal((await check({ ...release, prerelease: false, assets: [asset(zip)] })).assetName, zip);
  assert.equal((await check(release, { currentVersion: version })).status, 'current');
});

test('watch download cannot point to a different repository, version, asset or Mac package', async () => {
  const valid = asset(setup);
  for (const bad of [
    { ...valid, browser_download_url: 'https://example.com/' + setup },
    { ...valid, browser_download_url: url(setup).replace(repo, 'other/watch') },
    { ...valid, browser_download_url: url(setup).replace(tag, 'v0.3.4-watch.2') },
    asset('EnvGuardCC-Setup-' + version + '.exe'), { ...valid, state: 'new' },
  ]) {
    const result = await check({ ...release, assets: [bad] });
    assert.equal(result.status, 'pending');
    assert.equal(result.downloadUrl, undefined);
  }
  const mac = await check(release, { platform: 'darwin', arch: 'arm64' });
  assert.equal(mac.status, 'unsupported');
  assert.equal(mac.currentVersion, source.version);
  assert.equal(mac.downloadUrl, undefined);
});

test('only numbered watch tags are accepted for this channel', async () => {
  for (const row of [{ ...release, draft: true }, { ...release, tag_name: 'v0.4.0' },
    { ...release, tag_name: 'v0.3.4-beta.2' }, { ...release, tag_name: 'v0.3.4-watch.2.beta' }]) {
    assert.equal((await check(row)).status, 'no-release');
  }
});

test('GitHub pagination finds the highest public watch tag independently of /latest', async () => {
  const pages = [];
  const seen = await fetchWatchRelease(repo, async u => {
    assert.equal(u.origin, 'https://api.github.com');
    assert.equal(u.pathname, '/repos/' + repo + '/releases');
    pages.push(u.searchParams.get('page'));
    if (pages.length === 1) return [
      ...Array(8).fill({ ...release, tag_name: 'v0.3.4-watch.3' }),
      { ...release, tag_name: 'v0.3.4-watch.11', draft: true }, { ...release, tag_name: 'v1.0.0' },
    ];
    return [release];
  });
  assert.deepEqual(pages, ['1', '2']);
  assert.equal(seen.tag_name, tag);
});

test('packaging imports only the public update metadata and preserves the original backend fields', () => {
  const base = { version: '0.3.4', type: 'module', scripts: { start: 'node run' }, envguardcc: { anotherFlag: true } };
  const dev = { ...source, unusedLocalValue: 'private-fixture', envguardcc: { ...source.envguardcc,
    unusedLocalValue: 'private-fixture', updateEndpoint: 'https://example.org/private-fixture' } };
  const out = stageWatchManifest(base, dev);
  assert.deepEqual(out.scripts, base.scripts);
  assert.equal(out.envguardcc.anotherFlag, true);
  assert.equal(out.envguardcc.updateEndpoint, 'off');
  assert.equal(out.envguardcc.updateRepository, repo);
  assert.doesNotMatch(JSON.stringify(out), /private-fixture/);
  assert.throws(() => stageWatchManifest(base, { ...dev, envguardcc: { ...dev.envguardcc, updateRepository: 'token@example.org/slug' } }));
});
