import { execFile, spawn } from 'node:child_process';
import { access } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const execute = promisify(execFile);
const worker = fileURLToPath(new URL('../desktop/network-watch/EnvGuardNetworkMonitor.exe', import.meta.url));
const actions = new Set(['status', 'preview', 'enroll', 'start', 'stop', 'repair', 'recheck', 'login-on', 'login-off']);
const internal = new Set(['demand-on','demand-off','daily-on','daily-off','route-prepare','route-restore','safe-execute','hold-desktop','presence','host-origin']);
let changing = false;
export async function desktopNetworkWatch(body) {
  const action = body?.action;
  if (!actions.has(action) && !internal.has(action)) throw new Error('未知桌面守护操作。');
  if (process.platform !== 'win32' || !await access(worker).then(() => true, () => false)) {
    if (action === 'status') return { supported: false };
    throw new Error('此功能需要安装包含守护组件的 Windows 版本。');
  }
  const args = ['--ui-' + action];
  if (action === 'host-origin') args.push(String(process.ppid));
  if (['preview', 'enroll', 'repair'].includes(action)) {
    if (typeof body.localOnly !== 'boolean') throw new Error('请确认代理监听范围。');
    args.push(body.localOnly ? 'local' : 'shared');
  }
  if (action === 'enroll') {
    if (typeof body.digest !== 'string' || !/^[a-f0-9]{64}$/.test(body.digest)) throw new Error('请先检测本机基线。');
    args.push(body.digest);
  }
  if (action !== 'status' && changing) throw new Error('上一项操作正在执行。');
  if (action !== 'status') changing = true;
  try {
    const options = { timeout: action === 'status' ? 4500 : 95000, windowsHide: true, maxBuffer: 65536, encoding: 'utf8' };
    const { stdout } = await execute(worker, args, options).catch(error => {
      if (error.stdout?.trim()) return { stdout: error.stdout };
      throw new Error(error.killed ? '本机操作超时，请重新检测。' : '未能启动本机守护组件。');
    });
    const result = JSON.parse(stdout);
    if (result.error) throw new Error(result.error);
    if (result.startMonitor === true || result.startIdle === true) {
      // A long-lived supervisor must never inherit the short-lived request's stdout pipe.
      await new Promise((resolve, reject) => {
        const child = spawn(worker, [result.startIdle ? '--idle' : '--supervise'], { detached: true, stdio: 'ignore', windowsHide: true });
        child.once('error', reject);
        child.once('spawn', () => { child.unref(); resolve(); });
      });
    }
    return result;
  } finally { if (action !== 'status') changing = false; }
}
