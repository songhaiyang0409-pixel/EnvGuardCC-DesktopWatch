import { readFile, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

// Preserve the official backend's scripts and fields. Only these public
// release identifiers may be imported from the development package.
export function stageWatchManifest(backend, source) {
  const repository = source.envguardcc?.updateRepository;
  if (source.envguardcc?.updateChannel !== 'desktop-watch' ||
      typeof repository !== 'string' || !/^[A-Za-z0-9-]+\/[\w.-]+$/.test(repository) ||
      /^\.+$/.test(repository.split('/')[1]) ||
      !/^\d+\.\d+\.\d+-watch\.(?:0|[1-9]\d*)$/.test(source.desktopWatchVersion) ||
      source.desktopWatchVersion.split('-')[0] !== backend.version) {
    throw new Error('Invalid DesktopWatch release metadata');
  }
  return {
    ...backend,
    desktopWatchVersion: source.desktopWatchVersion,
    envguardcc: {
      ...backend.envguardcc,
      updateChannel: 'desktop-watch',
      updateRepository: repository,
      updateEndpoint: 'off',
    },
  };
}

if (process.argv[1] && pathToFileURL(resolve(process.argv[1])).href === import.meta.url) {
  const [sourcePath, backendPath] = process.argv.slice(2);
  const source = JSON.parse(await readFile(sourcePath, 'utf8'));
  const backend = JSON.parse(await readFile(backendPath, 'utf8'));
  await writeFile(backendPath, JSON.stringify(stageWatchManifest(backend, source), null, 2) + '\n');
}
