/* =========================================================================
 * NESIA DOWNLOADER V3 — DOWNLOAD HISTORY VIEW (YOMIC 1:1 MINIMALIST)
 * ========================================================================= */

import type { NesiaApp } from '../app.js';
import { getPlatformIconSvg, icon } from '../icons.js';
import { HistoryRecordDto, PlatformType } from '../types.js';
import { escapeHtml, platformDisplayName, sanitizeMediaUrl } from '../utils.js';

export interface HistoryUiState {
  searchQuery: string;
  platformFilter: PlatformType | 'All';
  statusFilter: 'All' | 'Success' | 'Failed';
}

function humanizeHistoryError(err: string | undefined): string {
  const raw = (err || '').trim();
  if (!raw) return 'Download failed';
  if (/yt-dlp/i.test(raw) && /does not exist|cannot find|not found|failed to start/i.test(raw)) {
    return 'yt-dlp executable not found';
  }
  if (/ffmpeg/i.test(raw) && /does not exist|cannot find|not found/i.test(raw)) {
    return 'FFmpeg not found';
  }
  return raw.length > 110 ? `${raw.slice(0, 107)}...` : raw;
}

export function renderHistoryView(
  app: NesiaApp,
  container: HTMLElement,
  ui: HistoryUiState
): void {
  const all = app.history;
  const completedCount = all.filter((h) => h.isSuccess).length;
  const failedCount = all.filter((h) => !h.isSuccess).length;

  const moreIconSvg = `<svg width="16" height="16" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><circle cx="5" cy="12" r="1.75"/><circle cx="12" cy="12" r="1.75"/><circle cx="19" cy="12" r="1.75"/></svg>`;
  const actionsHtml = `
    <button id="btnHistOpenDir" class="icon-btn-ghost" type="button" title="Open download folder" aria-label="Open download folder">
      ${icon('folder', 16)}
    </button>
    ${all.length > 0 ? `
      <div class="history-more-wrap">
        <button id="btnHistMore" class="icon-btn-ghost" type="button" title="More actions" aria-label="More actions" aria-haspopup="menu" aria-expanded="false">
          ${moreIconSvg}
        </button>
        <div id="histMoreMenu" class="history-more-menu" role="menu" hidden>
          ${failedCount > 0 ? `
            <button id="btnHistClearFailed" class="history-more-item" type="button" role="menuitem">
              <span>Clear failed (${failedCount})</span>
            </button>
          ` : ''}
          <button id="btnHistClearAll" class="history-more-item danger" type="button" role="menuitem">
            <span>Clear all history</span>
          </button>
        </div>
      </div>
    ` : ''}
  `;

  app.setTopbar('History', '', '', false);

  const countText = all.length > 0 ? `${all.length} ${all.length === 1 ? 'record' : 'records'}` : '';
  const headerHtml = `
    <div class="page-inline-header">
      <div class="page-inline-title-group">
        <h1 class="page-inline-title">History</h1>
        ${countText ? `<span class="page-inline-count tabular-nums">${escapeHtml(countText)}</span>` : ''}
      </div>
      <div class="page-inline-actions">${actionsHtml}</div>
    </div>
  `;

  const bindHeaderActions = (root: HTMLElement): void => {
    root.querySelector('#btnHistOpenDir')?.addEventListener('click', () => {
      void app.bridge.invoke('system:open-folder', { path: app.settings.downloadFolderPath });
    });

    const moreBtn = root.querySelector<HTMLButtonElement>('#btnHistMore');
    const moreMenu = root.querySelector<HTMLElement>('#histMoreMenu');
    const closeMenu = (): void => {
      if (!moreMenu || moreMenu.hidden) return;
      moreMenu.hidden = true;
      moreBtn?.setAttribute('aria-expanded', 'false');
    };

    moreBtn?.addEventListener('click', (e) => {
      e.stopPropagation();
      if (!moreMenu) return;
      const willOpen = moreMenu.hidden;
      moreMenu.hidden = !willOpen;
      moreBtn.setAttribute('aria-expanded', willOpen ? 'true' : 'false');
      if (willOpen) {
        const onDocClick = (ev: MouseEvent): void => {
          if (!moreMenu.contains(ev.target as Node) && ev.target !== moreBtn) {
            closeMenu();
            document.removeEventListener('click', onDocClick);
          }
        };
        const onKey = (ev: KeyboardEvent): void => {
          if (ev.key === 'Escape') {
            closeMenu();
            document.removeEventListener('keydown', onKey);
          }
        };
        document.addEventListener('click', onDocClick);
        document.addEventListener('keydown', onKey);
      }
    });

    root.querySelector('#btnHistClearFailed')?.addEventListener('click', async () => {
      closeMenu();
      await app.clearFailedHistory();
    });
    root.querySelector('#btnHistClearAll')?.addEventListener('click', async () => {
      closeMenu();
      const ok = await app.modal.confirm({
        title: 'Clear Download History?',
        description: 'This removes all download records from History. Your saved media files on disk will not be deleted.',
        confirmLabel: 'Clear History',
        danger: true
      });
      if (ok) await app.clearAllHistory();
    });
  };

  const filtered = all.filter((h) => {
    if (ui.platformFilter !== 'All' && h.platform !== ui.platformFilter) return false;
    if (ui.statusFilter === 'Success' && !h.isSuccess) return false;
    if (ui.statusFilter === 'Failed' && h.isSuccess) return false;
    if (ui.searchQuery.trim()) {
      const q = ui.searchQuery.trim().toLowerCase();
      const hay = `${h.title} ${h.author || ''} ${h.sourceUrl || ''} ${h.format}`.toLowerCase();
      if (!hay.includes(q)) return false;
    }
    return true;
  });

  const inner = document.createElement('div');
  inner.className = 'view-container-inner';

  if (all.length === 0) {
    inner.innerHTML = `
      ${headerHtml}
      <div class="empty-state-box">
        <div class="empty-state-icon">${icon('clock', 42)}</div>
        <div class="empty-state-title">No history yet</div>
        <div class="empty-state-desc">Completed and failed downloads appear here.</div>
      </div>
    `;
    container.appendChild(inner);
    bindHeaderActions(inner);
    return;
  }

  const platforms: PlatformType[] = ['Instagram', 'TikTok', 'X', 'YouTubeMusic', 'YouTube'];

  const groups = new Map<string, HistoryRecordDto[]>();
  for (const item of filtered) {
    const g = item.dateGroup || 'Earlier';
    const list = groups.get(g) ?? [];
    list.push(item);
    groups.set(g, list);
  }

  inner.innerHTML = `
    ${headerHtml}
    <!-- Yomic Underline Sub-Nav + Search & Platform Filter -->
    <section class="subnav-bar history-subnav">
      <div class="subnav-tabs">
        <button type="button" class="subnav-tab ${ui.statusFilter === 'All' ? 'active' : ''}" data-h-status="All">
          <span>All</span><span class="subnav-count tabular-nums">${all.length}</span>
        </button>
        <button type="button" class="subnav-tab ${ui.statusFilter === 'Success' ? 'active' : ''}" data-h-status="Success">
          <span>Completed</span><span class="subnav-count tabular-nums">${completedCount}</span>
        </button>
        <button type="button" class="subnav-tab ${ui.statusFilter === 'Failed' ? 'active' : ''}" data-h-status="Failed">
          <span>Failed</span><span class="subnav-count tabular-nums">${failedCount}</span>
        </button>
      </div>

      <div class="history-toolbar-right">
        <div class="search-input-wrap">
          <span class="search-input-icon">${icon('search', 14)}</span>
          <input id="histSearchInput"
                 type="text"
                 class="search-input"
                 value="${escapeHtml(ui.searchQuery)}"
                 placeholder="Search..." />
          ${ui.searchQuery ? `<button id="btnHistSearchClear" type="button" class="search-clear-btn" aria-label="Clear search">${icon('close', 13)}</button>` : ''}
        </div>

        <button id="btnHistPlatformFilter"
                type="button"
                class="btn-ghost btn-sm history-filter-btn ${ui.platformFilter !== 'All' ? 'active' : ''}"
                title="Filter by platform">
          ${ui.platformFilter !== 'All'
            ? `${getPlatformIconSvg(ui.platformFilter, 14, '')}<span>${escapeHtml(platformDisplayName(ui.platformFilter))}</span>`
            : `${icon('sliders', 14)}<span>Filter</span>`}
        </button>
      </div>
    </section>

    ${filtered.length === 0 ? `
      <div class="empty-state-box">
        <div class="empty-state-icon">${icon('search', 38)}</div>
        <div class="empty-state-title">No matching records</div>
        <div class="empty-state-desc">Try a different search or clear filters.</div>
        <div class="empty-state-actions">
          <button id="btnHistResetFilters" class="btn-ghost btn-sm" type="button">Reset Filters</button>
        </div>
      </div>
    ` : `
      <div class="history-group-list">
        ${Array.from(groups.entries()).map(([groupName, records]) => `
          <section class="history-date-group">
            <h2 class="history-date-heading">${escapeHtml(groupName)}</h2>
            ${records.map((rec) => renderHistoryRowHtml(rec)).join('')}
          </section>
        `).join('')}
      </div>
    `}
  `;

  container.appendChild(inner);
  bindHeaderActions(inner);

  inner.querySelectorAll<HTMLImageElement>('img').forEach((img) => {
    const origSrc = img.getAttribute('src') || '';
    img.addEventListener('error', () => {
      if (img.dataset.proxyTried === '1' || !origSrc || origSrc.startsWith('data:')) {
        img.style.display = 'none';
        return;
      }
      img.dataset.proxyTried = '1';
      void app.bridge
        .invoke<{ dataUrl?: string }>('media:proxy-image', { url: origSrc })
        .then((res) => {
          if (res && res.dataUrl && res.dataUrl.startsWith('data:')) {
            img.src = res.dataUrl;
            img.style.display = '';
          } else {
            img.style.display = 'none';
          }
        })
        .catch(() => {
          img.style.display = 'none';
        });
    });
  });

  // Search input (preserve focus + caret on re-render)
  const searchInput = inner.querySelector<HTMLInputElement>('#histSearchInput');
  searchInput?.addEventListener('input', () => {
    const pos = searchInput.selectionStart ?? searchInput.value.length;
    ui.searchQuery = searchInput.value;
    app.renderCurrentView();
    const next = document.getElementById('histSearchInput') as HTMLInputElement | null;
    if (next) {
      next.focus();
      next.setSelectionRange(pos, pos);
    }
  });

  inner.querySelector('#btnHistSearchClear')?.addEventListener('click', () => {
    ui.searchQuery = '';
    app.renderCurrentView();
  });

  inner.querySelector('#btnHistResetFilters')?.addEventListener('click', () => {
    ui.searchQuery = '';
    ui.platformFilter = 'All';
    ui.statusFilter = 'All';
    app.renderCurrentView();
  });

  inner.querySelectorAll<HTMLButtonElement>('[data-h-status]').forEach((btn) => {
    btn.addEventListener('click', () => {
      ui.statusFilter = (btn.dataset.hStatus as 'All' | 'Success' | 'Failed') || 'All';
      app.renderCurrentView();
    });
  });

  inner.querySelector('#btnHistPlatformFilter')?.addEventListener('click', async () => {
    const picked = await app.selectModal.pick({
      title: 'Filter by platform',
      selectedValue: ui.platformFilter,
      options: [
        { value: 'All', label: 'All platforms' },
        ...platforms.map((p) => ({ value: p, label: platformDisplayName(p) }))
      ]
    });
    if (picked !== null) {
      ui.platformFilter = picked as PlatformType | 'All';
      app.renderCurrentView();
    }
  });

  // Click completed row to open file directly
  inner.querySelectorAll<HTMLElement>('.history-row[data-row-open]').forEach((row) => {
    row.addEventListener('click', (e) => {
      if ((e.target as HTMLElement).closest('button')) return;
      const path = row.dataset.rowOpen;
      if (path) void app.bridge.invoke('history:open-file', { path });
    });
  });

  // Row actions
  inner.querySelectorAll<HTMLButtonElement>('[data-h-open]').forEach((b) => {
    b.addEventListener('click', (e) => {
      e.stopPropagation();
      const path = b.dataset.hOpen;
      if (path) void app.bridge.invoke('history:open-file', { path });
    });
  });
  inner.querySelectorAll<HTMLButtonElement>('[data-h-folder]').forEach((b) => {
    b.addEventListener('click', (e) => {
      e.stopPropagation();
      const path = b.dataset.hFolder;
      if (path) void app.bridge.invoke('history:show-in-folder', { path });
    });
  });
  inner.querySelectorAll<HTMLButtonElement>('[data-h-redl]').forEach((b) => {
    b.addEventListener('click', (e) => {
      e.stopPropagation();
      const id = b.dataset.hRedl;
      if (id) void app.redownloadHistory(id);
    });
  });
  inner.querySelectorAll<HTMLButtonElement>('[data-h-del]').forEach((b) => {
    b.addEventListener('click', (e) => {
      e.stopPropagation();
      const id = b.dataset.hDel;
      if (id) void app.deleteHistory(id);
    });
  });
}

function renderHistoryRowHtml(rec: HistoryRecordDto): string {
  const thumb = sanitizeMediaUrl(rec.thumbnailUrl);
  const canOpen = Boolean(rec.isSuccess && rec.fileExists && rec.resolvedFilePath);
  const cleanAuthor = (rec.author || '').replace(/^@/, '');
  const metaParts: string[] = [];

  if (cleanAuthor) {
    metaParts.push(`<span class="history-meta-author">@${escapeHtml(cleanAuthor)}</span>`);
  }
  metaParts.push(`<span>${escapeHtml(platformDisplayName(rec.platform))}</span>`);
  if (rec.format) {
    metaParts.push(`<span>${escapeHtml(rec.format.toUpperCase())}</span>`);
  }
  if (rec.fileSize && rec.fileSize !== '--') {
    metaParts.push(`<span class="tabular-nums">${escapeHtml(rec.fileSize)}</span>`);
  }
  if (rec.isSuccess && !rec.fileExists) {
    metaParts.push(`<span style="color:var(--status-amber);">File moved</span>`);
  }
  metaParts.push(`<span title="${escapeHtml(rec.formattedDate)}">${escapeHtml(rec.relativeTime)}</span>`);

  const humanizedErr = !rec.isSuccess ? humanizeHistoryError(rec.errorMessage) : '';

  return `
    <article class="history-row ${canOpen ? 'is-clickable' : ''}" ${canOpen ? `data-row-open="${escapeHtml(rec.resolvedFilePath)}"` : ''}>
      <div class="row-thumb compact">
        ${getPlatformIconSvg(rec.platform, 19, '')}
        ${thumb ? `<img src="${escapeHtml(thumb)}" alt="" loading="lazy" referrerpolicy="no-referrer" />` : ''}
      </div>

      <div class="history-row-main">
        <div class="history-row-head">
          <h3 class="row-title" title="${escapeHtml(rec.title)}">${escapeHtml(rec.title || 'Untitled Media')}</h3>
          ${!rec.isSuccess ? `<span class="history-failed-tag">Failed</span>` : ''}
        </div>

        ${humanizedErr
          ? `<div class="queue-error-text" title="${escapeHtml(rec.errorMessage || humanizedErr)}">${escapeHtml(humanizedErr)}</div>`
          : ''}

        <div class="history-row-meta">
          ${metaParts.join('<span class="meta-dot">·</span>')}
        </div>
      </div>

      <div class="history-row-actions">
        ${canOpen ? `
          <button class="icon-btn-ghost" type="button" data-h-open="${escapeHtml(rec.resolvedFilePath)}" title="Open file" aria-label="Open file">
            ${icon('play', 15)}
          </button>
          <button class="icon-btn-ghost" type="button" data-h-folder="${escapeHtml(rec.resolvedFilePath)}" title="Show in Folder" aria-label="Show in Folder">
            ${icon('folder', 15)}
          </button>
        ` : ''}

        ${rec.sourceUrl ? `
          <button class="icon-btn-ghost" type="button" data-h-redl="${escapeHtml(rec.id)}" title="Download again" aria-label="Download again">
            ${icon('refresh', 15)}
          </button>
        ` : ''}

        <button class="icon-btn-ghost danger" type="button" data-h-del="${escapeHtml(rec.id)}" title="Delete record" aria-label="Delete record">
          ${icon('trash', 15)}
        </button>
      </div>
    </article>
  `;
}
