"use client";

import { useState } from 'react';

const settingsAddresses = {
  Edge: 'edge://settings/privacy',
  Chrome: 'chrome://settings/content',
  Firefox: 'about:preferences#privacy',
};
type BrowserName = keyof typeof settingsAddresses;

export function BrowserPrivacySettings({ zh }: { zh: boolean }) {
  const text = (cn: string, en: string) => zh ? cn : en;
  const [browser, setBrowser] = useState<BrowserName>('Edge');
  const [message, setMessage] = useState('');
  const instructions: Record<BrowserName, string> = {
    Edge: text('进入「站点权限」，在相机、麦克风、位置和通知的权限列表中查看 claude.ai。把该网站已获准但不再需要的权限改为「阻止」。', 'Open Site permissions and check the lists for camera, microphone, location, and notifications. Set any unneeded permissions previously granted to claude.ai to Block.'),
    Chrome: text('在「网站设置」中查看各网站保存的权限，搜索并选择 claude.ai。将不再使用的相机、麦克风、位置或通知权限设为「禁止」。', 'In Site settings, view the permissions stored for sites, then find and select claude.ai. Block camera, microphone, location, or notifications you no longer use.'),
    Firefox: text('找到「权限」，打开相机、麦克风、位置或通知旁的「设置」。如果列表中有 claude.ai，将其改为「阻止」并保存更改。', 'Under Permissions, open Settings next to camera, microphone, location, or notifications. If claude.ai is listed, set it to Block and save your changes.'),
  };
  async function copyAddress() {
    try {
      await navigator.clipboard.writeText(settingsAddresses[browser]);
      setMessage(text('已复制设置地址。', 'Settings address copied.'));
    } catch {
      setMessage(text('请选中设置地址，手动复制。', 'Select the settings address and copy it manually.'));
    }
  }
  return <>
    <section className="workspace-settings-group">
      <h3>{text('管理 claude.ai 的网站权限', 'Manage permissions for claude.ai')}</h3>
      <p>{text('在你平时使用的浏览器和个人资料中，将下方地址粘贴到地址栏。', 'Paste the settings address into the address bar of the browser profile you normally use.')}</p>
      <dl className="workspace-fields">
        <div><dt><label htmlFor="privacy-browser">{text('浏览器', 'Browser')}</label></dt><dd>
          <select id="privacy-browser" className="workspace-interval" value={browser} onChange={event => { setBrowser(event.target.value as BrowserName); setMessage(''); }}>
            {Object.keys(settingsAddresses).map(name => <option key={name}>{name}</option>)}
          </select>
        </dd></div>
        <div><dt>{text('设置地址', 'Settings address')}</dt><dd><code>{settingsAddresses[browser]}</code></dd></div>
      </dl>
      <p>{instructions[browser]}</p>
      <div className="workspace-proxy-actions">
        <button type="button" className="repair-button" onClick={copyAddress}>{text('复制设置地址', 'Copy settings address')}</button>
      </div>
      <p role="status">{message}</p>
    </section>
    <section className="workspace-settings-group">
      <h3>{text('核对登录和访问记录', 'Check your sign-in and browsing history')}</h3>
      <p>{text('若已打开 Claude 网页，可以在网页的账号菜单核对当前账号，需要时选择「退出登录」。', 'If Claude is already open in a tab, check the current account in its account menu and choose Sign out if needed.')}</p>
      <p>{text('按 Ctrl+H 打开当前浏览器的历史记录，搜索 claude.ai。访问记录只说明打开过该页面，当前登录状态以网站为准。', 'Press Ctrl+H and search your browser history for claude.ai. A history entry shows a visit. Check the website to confirm the current session.')}</p>
    </section>
  </>;
}
