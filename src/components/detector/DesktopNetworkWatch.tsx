"use client";

import { useEffect, useRef, useState } from 'react';
import { helperRequest } from '@/detection/local-helper';

type Status = {
  supported: boolean; enrolled: boolean; active: boolean; state: string; reason: string;
  login: boolean; localOnly: boolean; utc: string; lastExitUtc: string; lastDnsUtc: string; repair: string;
  demand: boolean; dailyDirect: boolean; dailySupported: boolean; leased: boolean; sessionPhase: string; sessionMessage: string; safeOpening: boolean;
  baseline?: { exit: string; region: string; adapter: string; node?: string };
};
type Preview = { digest: string; details: string };
async function request<T>(action: string, options: object = {}) {
  const { token } = await helperRequest('/session?tokenOnly=1');
  return helperRequest<T>('/desktop-network-watch', token, { action, ...options });
}
export function DesktopNetworkWatch({ zh }: { zh: boolean }) {
  const t = (cn: string, en: string) => zh ? cn : en;
  const [status, setStatus] = useState<Status>();
  const [preview, setPreview] = useState<Preview>();
  const [localOnly, setLocalOnly] = useState(true);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState('');
  const [readError, setReadError] = useState('');
  const loaded = useRef(false);
  const pending = useRef(false);
  useEffect(() => {
    let closed = false;
    let timer: ReturnType<typeof setTimeout>;
    async function read() {
      try {
        const current = await request<Status>('status');
        if (closed) return;
        setStatus(current); setReadError('');
        if (!loaded.current && current.supported) { loaded.current = true; setLocalOnly(current.localOnly); }
      } catch (error) {
        if (!closed) { setStatus(undefined); setReadError(error instanceof Error ? error.message : String(error)); }
      } finally { if (!closed) timer = setTimeout(read, 6000); }
    }
    void read();
    return () => { closed = true; clearTimeout(timer); };
  }, []);
  const run = async (action: string, confirmText?: string) => {
    if (pending.current || (confirmText && !window.confirm(confirmText))) return;
    pending.current = true; setBusy(true); setMessage('');
    try {
      if (action === 'preview') {
        setPreview(undefined); setPreview(await request<Preview>(action, { localOnly }));
      } else {
        const result = await request<{ message?: string }>(action, { localOnly, digest: preview?.digest });
        setPreview(undefined);
        setMessage(result.message || t('操作已提交，下方显示最近一次守护回报。', 'Request submitted. The latest monitor report is shown below.'));
      }
      setStatus(await request<Status>('status')); setReadError('');
    } catch (error) {
      setPreview(undefined); setMessage(error instanceof Error ? error.message : String(error));
    } finally { pending.current = false; setBusy(false); }
  };
  const time = (value?: string) => value ? new Date(value).toLocaleString() : '—';
  const heading = !status ? (readError || t('正在读取守护状态…', 'Reading monitor status…')) :
    !status.supported ? t('桌面守护需要 Windows 集成版。', 'Desktop monitoring requires the integrated Windows build.') :
    !status.enrolled ? t('首次设置，请检测本机网络基线。', 'First use: check the network baseline for this PC.') :
    status.demand && !status.leased && !status.active ? t('按需模式，尚未开始本次守护。', 'On-demand mode. Monitoring has not started.') :
    !status.active ? t('本次守护未运行，或尚未收到新心跳。', 'Monitor is stopped or waiting for a fresh heartbeat.') :
    status.state === 'ready' ? t('守护中，可以手动打开 Claude 桌面版。', 'Monitoring. Claude Desktop may be opened manually.') :
    t('保护中，Claude 桌面版暂时关闭。', 'Protection active. Claude Desktop is temporarily closed.');
  const disruptive = t('等待重新核验期间，守护会关闭手动打开的 Claude 桌面版。继续吗？', 'The monitor closes Claude Desktop while it rechecks the network. Continue?');
  return <section className="workspace-settings-group">
    <h3>{t('Claude 桌面网络守护', 'Claude Desktop network monitor')}</h3>
    <p>{t('守护在 Windows 后台检查 TUN、出口和 DNS。异常时关闭桌面版并弹窗。恢复后由你手动打开桌面版，Claude Code 可继续运行。', 'The Windows monitor checks TUN, egress and DNS. It closes Claude Desktop and alerts you on a fault. Reopen Desktop manually after recovery. Claude Code can continue running.')}</p>
    <p role="status"><strong>{heading}</strong>{status?.active && status.reason && <><br />{status.reason}</>}</p>
    {status?.supported && <>
      {status.baseline && <dl className="workspace-fields">
        <div><dt>{t('已确认出口', 'Confirmed exit')}</dt><dd>{status.baseline.exit} ({status.baseline.region})</dd></div>
        <div><dt>{t('网卡 / 节点', 'Adapter / node')}</dt><dd>{status.baseline.adapter} {status.baseline.node}</dd></div>
        <div><dt>{t('最近守护心跳', 'Last heartbeat')}</dt><dd>{time(status.utc)}</dd></div>
        <div><dt>{t('最近出口 / DNS 核验通过', 'Last verified egress / DNS')}</dt><dd>{time(status.lastExitUtc)} / {time(status.lastDnsUtc)}</dd></div>
      </dl>}
      <p><label><input type="checkbox" checked={localOnly} disabled={busy} onChange={e => { setLocalOnly(e.target.checked); setPreview(undefined); }} /> {t('代理仅供这台电脑使用', 'Keep the proxy accessible only on this PC')}</label></p>
      <p><label><input type="checkbox" checked={Boolean(status.demand)} disabled={busy || !status.enrolled} onChange={e => void run(e.target.checked ? 'demand-on' : 'demand-off')} /> {t('按需使用，登录 Windows 时监听桌面版启动', 'Use on demand and watch for Claude Desktop launches at Windows sign-in')}</label></p>
      {status.demand && status.dailySupported && <p><label><input type="checkbox" checked={status.dailyDirect} disabled={busy} onChange={e=>void run(e.target.checked ? 'daily-on' : 'daily-off')} /> {t('将云梯的启动偏好设为 TUN 关闭', 'Set CloudFly’s startup preference to TUN off')}</label></p>}
      {status.demand ? <p>{t('打开工作台可以查看当前网络。点「开始本次使用」或「安全打开 Claude」时，守护会按需开启 TUN，沿用你在云梯选的代理模式和服务器。', 'Open the dashboard to check the current network. When you select “Start session” or “Open Claude after checks”, the monitor enables TUN if needed and keeps your chosen CloudFly mode and server.')}</p> :
      <p><label><input type="checkbox" checked={status.login} disabled={busy || !status.enrolled} onChange={e => void run(e.target.checked ? 'login-on' : 'login-off')} /> {t('登录 Windows 时启动网络守护', 'Start the network monitor at Windows sign-in')}</label></p>}
      {preview && <><h4>{t('请核对这台电脑的实测结果', 'Review measurements for this PC')}</h4><pre style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{preview.details}</pre></>}
      <div className="workspace-watch-actions">
        <button className="repair-button" disabled={busy} onClick={() => void run('preview')}>{t('检测本机基线', 'Check baseline')}</button>
        {preview && <button className="repair-button" disabled={busy} onClick={() => void run('enroll', disruptive)}>{t('确认基线并启用', 'Confirm and enable')}</button>}
        {status.demand ? <>
          {!status.leased && <button className="repair-button" disabled={busy} onClick={() => void run('begin-session')}>{t('开始本次使用', 'Start session')}</button>}
          <button className="repair-button" disabled={busy || status.safeOpening} onClick={() => void run('safe-session')}>{status.safeOpening ? t('等待核验后启动…','Waiting for checks…') : t('安全打开 Claude','Open Claude after checks')}</button>
          {status.leased && <button className="repair-button" disabled={busy} onClick={() => void run('end-session',t('关闭桌面版并撤销本次守护对 TUN 的临时更改？','Close Desktop and undo this session’s temporary TUN changes?'))}>{t('结束使用并恢复网络','End and restore network')}</button>}
        </> : status.enrolled && <button className="repair-button" disabled={busy} onClick={() => void run(status.active ? 'stop' : 'start', status.active ? t('停止本次守护？', 'Stop monitoring this session?') : disruptive)}>{status.active ? t('停止本次守护', 'Stop monitoring') : t('启动本次守护', 'Start monitoring')}</button>}
        {status.active && <button className="repair-button" disabled={busy} onClick={() => void run('recheck', disruptive)}>{t('立即复检', 'Recheck now')}</button>}
        {!status.demand && <button className="repair-button" disabled={busy} onClick={() => void run('repair', t('将检修云梯的 TUN、DNS、当前节点和监听范围。已启用的守护会暂时关闭桌面版。继续吗？', 'Repair CloudFly TUN, DNS, node and listener settings? An enrolled monitor will temporarily close Desktop.'))}>{t('检修本机网络', 'Repair network')}</button>}
      </div>
      {busy && <p role="status">{t('正在操作，公网检测可能需要约一分钟。', 'Working. External probes may take about a minute.')}</p>}
      {status.repair && <p>{status.repair}</p>}
      {status.sessionMessage && <p role="alert">{status.sessionMessage}</p>}
    </>}
    {message && <p role="status">{message}</p>}
  </section>;
}
