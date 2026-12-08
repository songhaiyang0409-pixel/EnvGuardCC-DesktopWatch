import { readFileSync } from 'node:fs';
import { transportRequest } from './gateway-diagnostics.mjs';

const defaultRepository = 'AACS111/EnvGuardCC';
const defaultUpdateEndpoint = 'https://updates.zhengfp.cn:8448/envguardcc/latest';

function runtimeManifest() {
  try { return JSON.parse(readFileSync(new URL('../package.json', import.meta.url), 'utf8')); }
  catch { return null; }
}

function normalizeEndpoint(value) {
  if (value === undefined || value === null) return null;
  if (typeof value !== 'string') return false;
  const trimmed = value.trim();
  if (!trimmed || ['off', 'none', 'disabled', 'false'].includes(trimmed.toLowerCase())) return null;
  try {
    const parsed = new URL(trimmed);
    if (!['https:', 'http:'].includes(parsed.protocol) || parsed.username || parsed.password || parsed.hash) return false;
    return parsed;
  } catch { return false; }
}

function versionParts(value) {
  if (typeof value !== 'string' || value.length > 128) return null;
  const match = /^v?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-([\da-zA-Z-]+(?:\.[\da-zA-Z-]+)*))?(?:\+[\da-zA-Z-]+(?:\.[\da-zA-Z-]+)*)?$/.exec(value);
  if (!match) return null;
  const pre = match[4]?.split('.') ?? [];
  if (pre.some(part => /^\d+$/.test(part) && part.length > 1 && part[0] === '0')) return null;
  return { core: match.slice(1, 4).map(BigInt), pre };
}

// SemVer precedence, including development builds; build metadata does not affect ordering.
export function compareVersions(left, right) {
  const a = versionParts(left), b = versionParts(right);
  if (!a || !b) return null;
  for (let i = 0; i < 3; i++) if (a.core[i] !== b.core[i]) return a.core[i] > b.core[i] ? 1 : -1;
  if (!a.pre.length || !b.pre.length) return a.pre.length === b.pre.length ? 0 : a.pre.length ? -1 : 1;
  for (let i = 0; i < Math.max(a.pre.length, b.pre.length); i++) {
    const x = a.pre[i], y = b.pre[i];
    if (x === undefined || y === undefined) return x === y ? 0 : x === undefined ? -1 : 1;
    if (x === y) continue;
    const xn = /^\d+$/.test(x), yn = /^\d+$/.test(y);
    if (xn && yn) return BigInt(x) > BigInt(y) ? 1 : -1;
    if (xn !== yn) return xn ? -1 : 1;
    return x > y ? 1 : -1;
  }
  return 0;
}

function fetchJson(url, headers, timeoutMs = 10000) {
  return new Promise((resolve, reject) => {
    const request = transportRequest(url, {
      method: 'GET', signal: AbortSignal.timeout(timeoutMs), headers,
    }, response => {
      if (response.statusCode === 404) { response.resume(); resolve(null); return; }
      if (response.statusCode !== 200) {
        response.resume();
        reject(new Error([403, 429].includes(response.statusCode) ? 'rate-limit' : 'network'));
        return;
      }
      const chunks = [];
      let size = 0;
      response.on('data', chunk => {
        size += chunk.length;
        if (size > 512 * 1024) { reject(new Error('invalid-release')); response.destroy(); return; }
        chunks.push(chunk);
      });
      response.on('end', () => {
        try { resolve(JSON.parse(Buffer.concat(chunks).toString('utf8'))); }
        catch { reject(new Error('invalid-release')); }
      });
      response.on('error', () => reject(new Error('network')));
      response.on('aborted', () => reject(new Error('network')));
    });
    request.on('error', () => reject(new Error('network')));
    request.end();
  });
}

function fetchLatestRelease(repository) {
  return fetchJson(new URL(`https://api.github.com/repos/${repository}/releases/latest`), {
    Accept: 'application/vnd.github+json',
    'User-Agent': 'EnvGuardCC-Update-Check',
    'X-GitHub-Api-Version': '2022-11-28',
  });
}

function isWatchTag(tag) {
  const version = versionParts(tag);
  return version?.pre.length === 2 && version.pre[0] === 'watch' && /^\d+$/.test(version.pre[1]) && !tag.includes('+');
}

// GitHub's /latest omits releases marked as prereleases. Select the highest
// numbered community build regardless of its publication order.
export async function fetchWatchRelease(repository, requestJson = fetchJson) {
  let latest = null;
  for (let page = 1; ; page++) {
    const url = new URL(`https://api.github.com/repos/${repository}/releases`);
    url.searchParams.set('per_page', '10');
    url.searchParams.set('page', String(page));
    const releases = await requestJson(url, {
      Accept: 'application/vnd.github+json',
      'User-Agent': 'EnvGuardCC-DesktopWatch-Update-Check',
      'X-GitHub-Api-Version': '2022-11-28',
    });
    if (releases === null) return latest;
    if (!Array.isArray(releases)) throw new Error('invalid-release');
    for (const release of releases) {
      if (release?.draft !== false || !isWatchTag(release.tag_name)) continue;
      if (!latest || compareVersions(release.tag_name, latest.tag_name) > 0) latest = release;
    }
    if (releases.length < 10) return latest;
  }
}

function fetchRelayRelease(endpointUrl, { installedVersion, platform, arch }) {
  const url = new URL(endpointUrl.toString());
  if (installedVersion) url.searchParams.set('v', installedVersion);
  if (platform) url.searchParams.set('platform', platform);
  if (arch) url.searchParams.set('arch', arch);
  const uaVersion = installedVersion || 'unknown';
  return fetchJson(url, {
    Accept: 'application/json',
    'User-Agent': `EnvGuardCC-Update-Check/${uaVersion} (${platform}; ${arch})`,
  }, 6000);
}

export function createUpdateChecker({
  manifest = runtimeManifest(),
  currentVersion,
  repository = process.env.CHECKCC_UPDATE_REPOSITORY || manifest?.envguardcc?.updateRepository || defaultRepository,
  endpoint = process.env.CHECKCC_UPDATE_ENDPOINT !== undefined
    ? process.env.CHECKCC_UPDATE_ENDPOINT
    : (manifest?.envguardcc?.updateEndpoint ?? defaultUpdateEndpoint),
  platform = process.platform, arch = process.arch,
  loadRelease,
  loadRelayRelease = fetchRelayRelease,
  now = Date.now,
  cacheMs = 30 * 60 * 1000, retryMs = 60 * 1000,
} = {}) {
  let cached = null, inFlight = null;
  const watchChannel = manifest?.envguardcc?.updateChannel === 'desktop-watch';
  const watchWindows = watchChannel && platform === 'win32' && arch === 'x64';
  const loadFromGithub = loadRelease ?? (watchChannel ? fetchWatchRelease : fetchLatestRelease);
  const validRepository = typeof repository === 'string' && /^[\w.-]+\/[\w.-]+$/.test(repository) && !repository.split('/').some(part => /^\.+$/.test(part));
  const normalizedEndpoint = watchChannel ? null : normalizeEndpoint(endpoint);
  const releasesUrl = validRepository ? `https://github.com/${repository}/releases` : null;
  const inspect = (release, installedVersion) => {
    if (release === null) return { status: 'no-release' };
    const tag = release?.tag_name;
    const parsed = versionParts(tag);
    if (!parsed || !Array.isArray(release.assets) || typeof release.draft !== 'boolean' || typeof release.prerelease !== 'boolean') throw new Error('invalid-release');
    if (release.draft || (watchChannel ? !isWatchTag(tag) : release.prerelease || parsed.pre.length)) return { status: 'no-release' };
    const latestVersion = tag.replace(/^v/, '');
    const info = {
      latestVersion, releaseUrl: `${releasesUrl}/tag/${encodeURIComponent(tag)}`,
      notes: typeof release.body === 'string' ? release.body.slice(0, 20000) : '',
    };
    if (watchChannel && !watchWindows) return { ...info, status: 'unsupported' };
    if (compareVersions(latestVersion, installedVersion) <= 0) return { ...info, status: 'current' };
    const names = watchWindows
      ? [`EnvGuardCC-DesktopWatch-Setup-${latestVersion}-x64.exe`, `EnvGuardCC-DesktopWatch-${latestVersion}-x64.zip`]
      : platform === 'win32' && arch === 'x64'
      ? [`EnvGuardCC-Setup-${latestVersion}.exe`, 'EnvGuardCC-Windows-x64.zip']
      : platform === 'darwin' && arch === 'arm64'
        ? [`EnvGuardCC-${latestVersion}-arm64.dmg`, 'EnvGuardCC-macOS-arm64.zip'] : [];
    if (!names.length) return { ...info, status: 'unsupported' };
    for (const name of names) {
      const downloadUrl = `https://github.com/${repository}/releases/download/${encodeURIComponent(tag)}/${encodeURIComponent(name)}`;
      const asset = release.assets.find(asset => asset?.name === name && asset.state === 'uploaded' && Number.isFinite(asset.size) && asset.size > 0 && asset.browser_download_url === downloadUrl);
      if (asset) return { ...info, status: 'available', downloadUrl, assetName: name };
    }
    return { ...info, status: 'pending' };
  };
  return {
    check({ force = false } = {}) {
      if (inFlight) return inFlight;
      const age = cached ? now() - cached.at : Infinity;
      if (cached && age >= 0 && age < (force || cached.value.status === 'error' ? retryMs : cacheMs)) return Promise.resolve(cached.value);
      inFlight = (async () => {
        // Metadata is read only when checking updates; a missing file must not
        // prevent the gateway or its configuration-restoration path from starting.
        const installedVersion = currentVersion ?? (watchWindows ? manifest?.desktopWatchVersion : manifest?.version) ?? null;
        let result;
        try {
          if (!validRepository || !versionParts(installedVersion)) throw new Error('configuration');
          if (normalizedEndpoint) {
            try {
              result = inspect(await loadRelayRelease(normalizedEndpoint, { repository, installedVersion, platform, arch }), installedVersion);
            } catch {
              // Relay errors or invalid payloads transparently fall back to GitHub Releases.
              result = inspect(await loadFromGithub(repository), installedVersion);
            }
          } else {
            result = inspect(await loadFromGithub(repository), installedVersion);
          }
        } catch (error) {
          result = { status: 'error', error: ['rate-limit', 'invalid-release', 'configuration'].includes(error.message) ? error.message : 'network' };
        }
        const at = now();
        const value = { currentVersion: installedVersion, platform, arch, releasesUrl, ...result, checkedAt: new Date(at).toISOString() };
        cached = { at, value };
        return value;
      })().finally(() => { inFlight = null; });
      return inFlight;
    },
  };
}
