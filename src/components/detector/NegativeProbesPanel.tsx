'use client';

import { useEffect, useState } from 'react';
import {
  runNegativeProbesRequest,
  type NegativeProbeItem,
  type NegativeProbesReport,
} from '@/detection/anti-ban';
import type { LocaleCode } from '@/i18n/messages';

type Props = {
  locale: LocaleCode;
  connected: boolean;
  protectedExit: string;
};

export function NegativeProbesPanel({ locale, connected, protectedExit }: Props) {
  const zh = locale.startsWith('zh');
  const text = (cn: string, en: string) => (zh ? cn : en);
  const [report, setReport] = useState<NegativeProbesReport | null>(null);
  const [running, setRunning] = useState(Boolean(connected && protectedExit));
  const [error, setError] = useState('');
  useEffect(() => {
    let current = true;
    if (connected && protectedExit) {
      void runNegativeProbesRequest(true).then(next => { if (current) setReport(next); })
        .catch(failure => { if (current) setError(String(failure)); })
        .finally(() => { if (current) setRunning(false); });
    }
    return () => { current = false; };
  }, [connected, protectedExit]);

  async function runProbes() {
    if (running || !connected) return;
    setRunning(true);
    setError('');
    try {
      const next = await runNegativeProbesRequest();
      setReport(next);
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : String(failure));
    } finally {
      setRunning(false);
    }
  }

  const items: Array<{ id: string; title: string; subtitle: string; result: NegativeProbeItem | null }> = [
    {
      id: 'ipv6DirectLeak',
      title: text('IPv6 直连泄露探测', 'Direct IPv6 Leak Probe'),
      subtitle: text('绕过代理探测公网 IPv6 直连能力', 'Probes direct public IPv6 connectivity outside proxy'),
      result: report?.probes.ipv6DirectLeak ?? null,
    },
    {
      id: 'directDnsStunUdp',
      title: text('直连 DNS (UDP/53) 与 STUN 探测', 'Direct DNS (UDP/53) & STUN Probe'),
      subtitle: text('探测非代理 UDP/53 与 STUN 出站泄露风险', 'Probes raw non-proxied UDP/53 DNS and STUN reachability'),
      result: report?.probes.directDnsStunUdp ?? null,
    },
    {
      id: 'localProxyPortExposure',
      title: text('本机常见代理端口暴露检测', 'Local Proxy Port Exposure'),
      subtitle: text('检查 127.0.0.1 常见代理端口是否对本地监听暴露', 'Scans common loopback proxy ports on 127.0.0.1'),
      result: report?.probes.localProxyPortExposure ?? null,
    },
  ];

  const statusMeta = (id: string, status: NegativeProbeItem['status'] | null) => {
    if (status === 'blocked') return { label: text('此次未连通', 'No connection observed'), tone: 'pass' };
    if (status === 'exposed') {
      if (id === 'localProxyPortExposure') {
        return { label: text('使用默认端口', 'Default port'), tone: 'warn' };
      }
      return { label: text('存在暴露风险', 'Exposed Risk'), tone: 'fail' };
    }
    return { label: status ? text('已测 · 无法判定', 'Measured · inconclusive') : running ? text('正在探测', 'Measuring') : text('尚未检测', 'Not tested'), tone: 'neutral' };
  };

  return (
    <section className="workspace-panel" aria-label={text('主动负向探测', 'Active Negative Probing')} style={{ marginBottom: 12 }}>
      <div className="workspace-settings-group__heading" style={{ marginBottom: 8 }}>
        <div>
          <h3>{text('主动负向探测（Active Negative Probing）', 'Active Negative Probing')}</h3>
          <p className="workspace-meta">
            {text(
              '真实发起绕过代理的 IPv6、UDP/53 DNS、STUN 及 127.0.0.1 常见代理端口探测，如实区分已阻断、存在暴露风险与未检测。',
              'Actively probes direct IPv6, raw UDP/53 DNS, STUN, and common loopback proxy ports. Reports measured results without faking pass.'
            )}
          </p>
        </div>
        <button type="button" className="repair-button repair-button--primary" disabled={!connected || running} onClick={() => void runProbes()}>
          {running ? text('探测中…', 'Probing…') : text('运行主动负向探测', 'Run Negative Probes')}
        </button>
      </div>

      {report && <p className="workspace-meta">{text('最近实测', 'Last measured')} {new Date(report.checkedAt).toLocaleString(locale)}</p>}
      {error && <p className="workspace-alert" data-tone="error" role="alert">{error}</p>}

      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(240px, 1fr))', gap: 8 }}>
        {items.map((item) => {
          const meta = statusMeta(item.id, item.result?.status ?? null);
          return (
            <div
              key={item.id}
              className="protected-sites__lock-card"
              style={{
                borderColor:
                  meta.tone === 'fail'
                    ? 'var(--repair-danger-border)'
                    : meta.tone === 'warn'
                      ? 'var(--workspace-warn-border)'
                      : meta.tone === 'pass'
                        ? 'var(--score-measured)'
                        : undefined,
                background:
                  meta.tone === 'fail'
                    ? 'var(--repair-danger-surface)'
                    : meta.tone === 'warn'
                      ? 'var(--workspace-warn-surface)'
                      : meta.tone === 'pass'
                        ? 'var(--score-measured-surface)'
                        : undefined,
              }}
            >
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8, marginBottom: 4 }}>
                <strong>{item.title}</strong>
                <span className="negative-probe-pill" data-tone={meta.tone}>{meta.label}</span>
              </div>
              <p className="workspace-meta" style={{ margin: 0 }}>
                {item.result ? item.result.detail : item.subtitle}
              </p>
            </div>
          );
        })}
      </div>
    </section>
  );
}
