import { execFileSync } from 'node:child_process';
import { mkdirSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const source = fileURLToPath(new URL('../desktop/network-watch/', import.meta.url));
export function buildNetworkWatch(output = source) {
  if (process.platform !== 'win32') throw new Error('The desktop network monitor requires Windows.');
  const compiler = path.join(process.env.SystemRoot, 'Microsoft.NET/Framework64/v4.0.30319/csc.exe');
  mkdirSync(output, { recursive: true });
  const args = ['/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
    '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll', '/r:System.Management.dll', '/r:Microsoft.CSharp.dll',
    '/out:' + path.join(output, 'EnvGuardNetworkMonitor.exe')];
  for (const name of ['Core', 'Network', 'Repair', 'Watch', 'Enrollment', 'Session', 'Program', 'SelfTest']) args.push(path.join(source, name + '.cs'));
  execFileSync(compiler, args, { stdio: 'inherit', windowsHide: true });
}
if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) buildNetworkWatch(process.argv[2]);
