/* =========================================================================
 * NESIA DOWNLOADER V3 — SETTINGS VIEW (1:1 YOMIC V2 HUB & FLAT SUB-PAGES)
 * ========================================================================= */

import type { NesiaApp } from '../app.js';
import { getPlatformIconSvg, icon } from '../icons.js';
import { SettingsTab } from '../types.js';
import { escapeHtml, normalizeDefaultQuality } from '../utils.js';

export interface SettingsUiState {
  activeTab: SettingsTab;
  igBusy: boolean;
  ttBusy: boolean;
  xBusy: boolean;
  checkingUpdates: boolean;
  updateMessage: string | null;
  copiedSysInfo: boolean;
  showChangelog: boolean;
}

const SUB_TITLE_MAP: Record<Exclude<SettingsTab, 'hub'>, string> = {
  appearance: 'Appearance',
  general: 'General',
  downloads: 'Downloads',
  accounts: 'Accounts',
  about: 'About'
};

const CONCURRENCY_OPTIONS = [
  { value: '1', label: '1 Download' },
  { value: '2', label: '2 Downloads' },
  { value: '3', label: '3 Downloads (Default)' },
  { value: '4', label: '4 Downloads' },
  { value: '5', label: '5 Downloads' },
  { value: '6', label: '6 Downloads' },
  { value: '8', label: '8 Downloads (Turbo)' }
];

const QUALITY_OPTIONS = [
  { value: 'Best', label: 'Best (1080p / Original)' },
  { value: 'Medium', label: 'Medium (720p)' },
  { value: 'Data Saver', label: 'Data Saver (480p)' }
];

function optionLabel(options: Array<{ value: string; label: string }>, value: string): string {
  return options.find((o) => o.value === value)?.label ?? value;
}

export function renderSettingsView(
  app: NesiaApp,
  container: HTMLElement,
  ui: SettingsUiState
): void {
  app.setTopbar('Settings', '', '', false);

  const activeSub: SettingsTab = ui.activeTab || 'hub';
  const inner = document.createElement('div');
  inner.className = 'settings-page';

  inner.innerHTML = `
    <div class="settings-header">
      ${activeSub === 'hub'
        ? `<span class="settings-header-icon">${icon('settings', 23)}</span>
           <h1 class="settings-header-title">Settings</h1>`
        : `<button id="btnSettingsBack" type="button" class="settings-back-btn" title="Back to Settings (Esc)" aria-label="Back to Settings">
             ${icon('arrow-left', 20)}
           </button>
           <h1 class="settings-header-title">${escapeHtml(SUB_TITLE_MAP[activeSub])}</h1>`}
    </div>

    ${activeSub === 'hub'
      ? renderHubHtml()
      : activeSub === 'appearance'
        ? renderAppearanceSubPage(app)
        : activeSub === 'general'
          ? renderGeneralSubPage(app)
          : activeSub === 'downloads'
            ? renderDownloadsSubPage(app)
            : activeSub === 'accounts'
              ? renderAccountsSubPage(app, ui)
              : renderAboutSubPage(app, ui)}
  `;

  container.appendChild(inner);

  // Hub navigation & Back
  inner.querySelector('#btnSettingsBack')?.addEventListener('click', () => {
    ui.activeTab = 'hub';
    app.renderCurrentView();
  });

  inner.querySelectorAll<HTMLButtonElement>('[data-open-settings-sub]').forEach((btn) => {
    btn.addEventListener('click', () => {
      ui.activeTab = (btn.dataset.openSettingsSub as SettingsTab) || 'hub';
      app.renderCurrentView();
    });
  });

  // Appearance sub-page
  inner.querySelector('#toggleDarkMode')?.addEventListener('click', () => {
    const isDark = document.documentElement.dataset.theme === 'dark';
    void app.setThemeMode(isDark ? 'light' : 'dark');
  });

  // General sub-page
  inner.querySelector('#toggleClipboard')?.addEventListener('click', () => {
    void app.updateSettings({ autoDetectClipboard: !app.settings.autoDetectClipboard });
  });

  inner.querySelector('#toggleNotifications')?.addEventListener('click', () => {
    void app.updateSettings({ showNotifications: !app.settings.showNotifications });
  });

  // Downloads sub-page
  inner.querySelector('#rowPickDownloadDir')?.addEventListener('click', async () => {
    const res = await app.bridge.invoke<{ path: string; changed: boolean }>('settings:pick-folder');
    if (res.changed) {
      app.settings.downloadFolderPath = res.path;
      app.toast.show({ title: 'Download Folder Updated', subtitle: res.path, tone: 'success' });
      app.renderCurrentView();
    }
  });

  inner.querySelector('#btnOpenDownloadDir')?.addEventListener('click', (e) => {
    e.stopPropagation();
    void app.bridge.invoke('system:open-folder', { path: app.settings.downloadFolderPath });
  });

  inner.querySelector('#rowConcurrency')?.addEventListener('click', async () => {
    const picked = await app.selectModal.pick({
      title: 'Concurrent downloads',
      options: CONCURRENCY_OPTIONS,
      selectedValue: String(app.settings.maxConcurrentDownloads || 3)
    });
    if (picked) {
      const n = Number(picked);
      if (n >= 1 && n <= 8) {
        await app.updateSettings({ maxConcurrentDownloads: n });
      }
    }
  });

  inner.querySelector('#rowDefaultQuality')?.addEventListener('click', async () => {
    const picked = await app.selectModal.pick({
      title: 'Default quality',
      options: QUALITY_OPTIONS,
      selectedValue: normalizeDefaultQuality(app.settings.defaultQuality)
    });
    if (picked) {
      await app.updateSettings({ defaultQuality: picked });
    }
  });

  // Accounts sub-page (Yomic-style single clickable rows)
  inner.querySelector('#rowAccountInstagram')?.addEventListener('click', async () => {
    if (ui.igBusy) return;
    if (app.auth.instagramLoggedIn) {
      const ok = await app.modal.confirm({
        title: 'Disconnect Instagram?',
        description: 'Your saved local Instagram session will be removed. Public posts will continue working without sign-in.',
        confirmLabel: 'Disconnect',
        danger: true
      });
      if (ok) await app.logoutInstagram();
    } else {
      ui.igBusy = true;
      app.renderCurrentView();
      try {
        await app.loginInstagram();
      } finally {
        ui.igBusy = false;
        app.renderCurrentView();
      }
    }
  });

  inner.querySelector('#rowAccountTikTok')?.addEventListener('click', async () => {
    if (ui.ttBusy) return;
    if (app.auth.tikTokLoggedIn) {
      const ok = await app.modal.confirm({
        title: 'Disconnect TikTok?',
        description: 'Your saved local TikTok session cookies will be removed.',
        confirmLabel: 'Disconnect',
        danger: true
      });
      if (ok) await app.logoutTikTok();
    } else {
      ui.ttBusy = true;
      app.renderCurrentView();
      try {
        await app.loginTikTok();
      } finally {
        ui.ttBusy = false;
        app.renderCurrentView();
      }
    }
  });

  inner.querySelector('#rowAccountX')?.addEventListener('click', async () => {
    if (ui.xBusy) return;
    if (app.auth.xLoggedIn) {
      const ok = await app.modal.confirm({
        title: 'Disconnect X (Twitter)?',
        description: 'Your saved local X session cookies will be removed.',
        confirmLabel: 'Disconnect',
        danger: true
      });
      if (ok) await app.logoutX();
    } else {
      ui.xBusy = true;
      app.renderCurrentView();
      try {
        await app.loginX();
      } finally {
        ui.xBusy = false;
        app.renderCurrentView();
      }
    }
  });

  inner.querySelector('#rowResetShield')?.addEventListener('click', async () => {
    if (!app.auth.metaShieldCooldown) return;
    const ok = await app.modal.confirm({
      title: 'Reset Meta Account Shield?',
      description: 'Resetting cooldown early resumes Instagram queue requests immediately. Continue?',
      confirmLabel: 'Reset Cooldown'
    });
    if (ok) await app.resetInstagramShield();
  });

  inner.querySelector('#rowResetTikTokShield')?.addEventListener('click', async () => {
    if (!app.auth.tikTokShieldCooldown) return;
    const ok = await app.modal.confirm({
      title: 'Reset TikTok Account Shield?',
      description: 'Resetting cooldown early resumes TikTok requests immediately. Continue?',
      confirmLabel: 'Reset Cooldown'
    });
    if (ok) await app.resetTikTokShield();
  });

  // About sub-page (Exact Yomic flat action rows)
  inner.querySelector('#btnAboutCheckUpdate')?.addEventListener('click', async () => {
    if (ui.checkingUpdates) return;
    ui.checkingUpdates = true;
    app.renderCurrentView();
    try {
      const res = await app.bridge.invoke<{ message: string }>('system:check-updates');
      ui.updateMessage = res.message;
    } finally {
      ui.checkingUpdates = false;
      app.renderCurrentView();
    }
  });

  inner.querySelector('#btnAboutReleaseNotes')?.addEventListener('click', () => {
    ui.showChangelog = !ui.showChangelog;
    app.renderCurrentView();
  });

  inner.querySelector('#btnAboutDataDir')?.addEventListener('click', () => {
    void app.bridge.invoke('system:open-appdata');
  });

  inner.querySelector('#btnAboutCopySysInfo')?.addEventListener('click', async () => {
    const sys = app.systemInfo;
    const text = [
      `Nesia Downloader v${sys.appVersion}`,
      `Runtime: ${sys.runtimeFramework}`,
      `OS: ${sys.osDescription} (${sys.architecture})`,
      `Data Directory: ${sys.dataDirectory}`,
      `Timestamp: ${new Date().toISOString()}`
    ].join('\n');
    await app.bridge.invoke('system:copy-text', { text });
    ui.copiedSysInfo = true;
    app.renderCurrentView();
    window.setTimeout(() => {
      ui.copiedSysInfo = false;
      if (app.route === 'settings' && ui.activeTab === 'about') {
        app.renderCurrentView();
      }
    }, 2200);
  });
}

function renderHubHtml(): string {
  return `
    <div class="settings-hub">
      <div class="settings-hub-list">
        <button type="button" class="settings-hub-row" data-open-settings-sub="appearance">
          <span class="settings-hub-icon">${icon('palette', 21)}</span>
          <span class="settings-hub-title">Appearance</span>
        </button>

        <button type="button" class="settings-hub-row" data-open-settings-sub="general">
          <span class="settings-hub-icon">${icon('sliders', 21)}</span>
          <span class="settings-hub-title">General</span>
        </button>

        <button type="button" class="settings-hub-row" data-open-settings-sub="downloads">
          <span class="settings-hub-icon">${icon('download', 21)}</span>
          <span class="settings-hub-title">Downloads</span>
        </button>

        <button type="button" class="settings-hub-row" data-open-settings-sub="accounts">
          <span class="settings-hub-icon">${icon('key', 21)}</span>
          <span class="settings-hub-title">Accounts</span>
        </button>

        <button type="button" class="settings-hub-row" data-open-settings-sub="about">
          <span class="settings-hub-icon">${icon('info', 21)}</span>
          <span class="settings-hub-title">About</span>
        </button>
      </div>
    </div>
  `;
}

function renderAppearanceSubPage(_app: NesiaApp): string {
  const isDarkActive = document.documentElement.dataset.theme === 'dark';

  return `
    <section class="settings-section">
      <div class="settings-sec-head">
        <h2 class="settings-sec-title">Theme</h2>
      </div>
      <div class="settings-group">
        <div class="setting-row">
          <div class="setting-info">
            <span class="setting-label">Dark mode</span>
            <span class="setting-desc">Switch between Dark and Light theme</span>
          </div>
          <button id="toggleDarkMode" type="button" role="switch" aria-checked="${isDarkActive ? 'true' : 'false'}" class="toggle-switch">
            <span class="toggle-switch-knob"></span>
          </button>
        </div>
      </div>
    </section>
  `;
}

function renderGeneralSubPage(app: NesiaApp): string {
  const s = app.settings;

  return `
    <section class="settings-section">
      <div class="settings-sec-head">
        <h2 class="settings-sec-title">Behavior</h2>
      </div>
      <div class="settings-group">
        <div class="setting-row">
          <div class="setting-info">
            <span class="setting-label">Auto-detect clipboard links</span>
            <span class="setting-desc">Prompt to inspect supported media links copied to your clipboard</span>
          </div>
          <button id="toggleClipboard" type="button" role="switch" aria-checked="${s.autoDetectClipboard ? 'true' : 'false'}" class="toggle-switch">
            <span class="toggle-switch-knob"></span>
          </button>
        </div>

        <div class="setting-row">
          <div class="setting-info">
            <span class="setting-label">Completion notifications</span>
            <span class="setting-desc">Show an in-app toast with folder shortcut when downloads finish</span>
          </div>
          <button id="toggleNotifications" type="button" role="switch" aria-checked="${s.showNotifications ? 'true' : 'false'}" class="toggle-switch">
            <span class="toggle-switch-knob"></span>
          </button>
        </div>
      </div>
    </section>
  `;
}

function renderDownloadsSubPage(app: NesiaApp): string {
  const s = app.settings;
  const concValue = String(s.maxConcurrentDownloads || 3);
  const qualValue = normalizeDefaultQuality(s.defaultQuality);

  return `
    <section class="settings-section">
      <div class="settings-sec-head">
        <h2 class="settings-sec-title">Download behavior</h2>
      </div>
      <div class="settings-group">
        <div id="rowPickDownloadDir" class="setting-row is-action-row" role="button" tabindex="0">
          <div class="setting-info">
            <span class="setting-label">Download directory</span>
            <span class="setting-desc mono" title="${escapeHtml(s.downloadFolderPath)}">${escapeHtml(s.downloadFolderPath)}</span>
          </div>
          <button id="btnOpenDownloadDir" type="button" class="setting-row-trailing-btn" title="Open in Explorer" aria-label="Open in Explorer">
            ${icon('folder', 16)}
          </button>
        </div>

        <button id="rowConcurrency" type="button" class="setting-row is-select-row">
          <span class="setting-label">Concurrent downloads</span>
          <span class="setting-desc">${escapeHtml(optionLabel(CONCURRENCY_OPTIONS, concValue))}</span>
        </button>

        <button id="rowDefaultQuality" type="button" class="setting-row is-select-row">
          <span class="setting-label">Default quality</span>
          <span class="setting-desc">${escapeHtml(optionLabel(QUALITY_OPTIONS, qualValue))}</span>
        </button>
      </div>
    </section>
  `;
}

function renderAccountsSubPage(app: NesiaApp, ui: SettingsUiState): string {
  const a = app.auth;

  const igStatus = ui.igBusy
    ? 'Signing in...'
    : a.instagramLoggedIn
      ? 'Connected'
      : 'Not connected';

  const ttStatus = ui.ttBusy
    ? 'Signing in...'
    : a.tikTokLoggedIn
      ? 'Connected'
      : 'Not connected';

  const xStatus = ui.xBusy
    ? 'Signing in...'
    : a.xLoggedIn
      ? (a.xUsername ? `Connected as @${a.xUsername}` : 'Connected')
      : 'Not connected';

  return `
    <section class="settings-section">
      <div class="settings-sec-head">
        <h2 class="settings-sec-title">Platform sessions</h2>
      </div>
      <div class="settings-group">
        <button id="rowAccountInstagram" type="button" class="setting-row is-action-row" ${ui.igBusy ? 'disabled' : ''}>
          <div class="setting-row-left">
            <span class="setting-row-icon">${getPlatformIconSvg('Instagram', 19, '')}</span>
            <div class="setting-info">
              <span class="setting-label">Instagram</span>
              <span class="setting-desc ${a.instagramLoggedIn ? 'is-connected' : ''}">${escapeHtml(igStatus)}</span>
            </div>
          </div>
        </button>

        <button id="rowAccountTikTok" type="button" class="setting-row is-action-row" ${ui.ttBusy ? 'disabled' : ''}>
          <div class="setting-row-left">
            <span class="setting-row-icon">${getPlatformIconSvg('TikTok', 19, '')}</span>
            <div class="setting-info">
              <span class="setting-label">TikTok</span>
              <span class="setting-desc ${a.tikTokLoggedIn ? 'is-connected' : ''}">${escapeHtml(ttStatus)}</span>
            </div>
          </div>
        </button>

        <button id="rowAccountX" type="button" class="setting-row is-action-row" ${ui.xBusy ? 'disabled' : ''}>
          <div class="setting-row-left">
            <span class="setting-row-icon">${getPlatformIconSvg('X', 17, '')}</span>
            <div class="setting-info">
              <span class="setting-label">X (Twitter)</span>
              <span class="setting-desc ${a.xLoggedIn ? 'is-connected' : ''}">${escapeHtml(xStatus)}</span>
            </div>
          </div>
        </button>
      </div>
    </section>

    <section class="settings-section has-top-divider">
      <div class="settings-sec-head">
        <h2 class="settings-sec-title">Protection</h2>
      </div>
      <div class="settings-group">
        <button id="rowResetShield" type="button" class="setting-row ${a.metaShieldCooldown ? 'is-action-row' : ''}">
          <div class="setting-info">
            <span class="setting-label">Meta anti-detection shield</span>
            <span class="setting-desc ${a.metaShieldCooldown ? 'is-warning' : ''}">
              ${a.metaShieldCooldown
                ? `Cooldown active (${a.metaShieldRemainingMinutes}m remaining) — ${escapeHtml(a.metaShieldReason || 'Rate limit detected')}. Click to reset.`
                : 'Active — Circuit breaker and human pacing enabled for Instagram'}
            </span>
          </div>
        </button>
        <button id="rowResetTikTokShield" type="button" class="setting-row ${a.tikTokShieldCooldown ? 'is-action-row' : ''}">
          <div class="setting-info">
            <span class="setting-label">TikTok anti-detection shield</span>
            <span class="setting-desc ${a.tikTokShieldCooldown ? 'is-warning' : ''}">
              ${a.tikTokShieldCooldown
                ? `Cooldown active (${a.tikTokShieldRemainingMinutes}m remaining) — ${escapeHtml(a.tikTokShieldReason || 'Rate limit detected')}. Click to reset.`
                : 'Active — Circuit breaker and human pacing enabled for TikTok'}
            </span>
          </div>
        </button>
      </div>
    </section>
  `;
}

function renderAboutSubPage(app: NesiaApp, ui: SettingsUiState): string {
  const sys = app.systemInfo;

  return `
    <section class="settings-section">
      <div class="about-mobile-hero">
        <img src="./app-logo.png" class="about-mobile-logo" alt="Nesia Downloader" />
        <span class="about-mobile-title">Nesia Downloader</span>
      </div>

      <div class="settings-hub-divider"></div>

      <div class="settings-group">
        <div class="setting-row">
          <div class="setting-info">
            <span class="setting-label">Version</span>
            <span class="setting-desc">Stable ${escapeHtml(sys.appVersion)} (Windows Desktop ${escapeHtml(sys.architecture)})</span>
          </div>
        </div>

        <button id="btnAboutCheckUpdate" type="button" class="setting-row is-action-row" ${ui.checkingUpdates ? 'disabled' : ''}>
          <div class="setting-info">
            <span class="setting-label">${ui.checkingUpdates ? 'Checking for updates...' : 'Check for updates'}</span>
            <span class="setting-desc">${escapeHtml(ui.updateMessage || 'Check latest release version')}</span>
          </div>
        </button>

        <button id="btnAboutReleaseNotes" type="button" class="setting-row is-action-row" aria-expanded="${ui.showChangelog ? 'true' : 'false'}">
          <div class="setting-info">
            <span class="setting-label">Release notes</span>
            <span class="setting-desc">v${escapeHtml(sys.appVersion)}</span>
          </div>
          <span class="about-release-chevron ${ui.showChangelog ? 'is-open' : ''}">
            ${icon('chevron-down', 18)}
          </span>
        </button>

        ${ui.showChangelog ? `
          <div class="about-release-notes">
            <div class="about-release-head">[${escapeHtml(sys.appVersion)}] - Update</div>
            <div class="about-release-subhead">Update Details:</div>
            <ul class="about-release-list">
              <li>Migrated desktop UI from Blazor Hybrid + external CDNs to WebView2 + strict TypeScript ES2022 + Modular CSS for instant offline startup.</li>
              <li>Added Carbon Monochrome Light and Antigravity Carbon Dark themes with native 32px Windows title bar synchronization.</li>
              <li>Redesigned sidebar rail (Ctrl+B), gallery-first profile views, in-place download queue progress, and Yomic-style Settings Hub.</li>
              <li>Packaged as self-contained win-x64 with bundled .NET 8 Desktop runtime.</li>
            </ul>
          </div>
        ` : ''}

        <button id="btnAboutDataDir" type="button" class="setting-row is-action-row">
          <div class="setting-info">
            <span class="setting-label">Data directory</span>
            <span class="setting-desc mono">${escapeHtml(sys.dataDirectory)}</span>
          </div>
        </button>

        <button id="btnAboutCopySysInfo" type="button" class="setting-row is-action-row">
          <div class="setting-info">
            <span class="setting-label">${ui.copiedSysInfo ? 'System info copied' : 'Copy system info'}</span>
            <span class="setting-desc">${escapeHtml(sys.runtimeFramework)} · ${escapeHtml(sys.osDescription)}</span>
          </div>
        </button>
      </div>

      <div class="settings-hub-divider"></div>
      <div class="about-copyright-row">Copyright © 2026 Nesia</div>
    </section>
  `;
}
