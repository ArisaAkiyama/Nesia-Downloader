/* =========================================================================
 * NESIA DOWNLOADER V3 — DOWNLOAD QUEUE VIEW (YOMIC CARBON MONOCHROME)
 * ========================================================================= */

import type { NesiaApp } from '../app.js';
import { getPlatformIconSvg, icon } from '../icons.js';
import { DownloadItemDto, DownloadStatus } from '../types.js';
import { escapeHtml, platformDisplayName, sanitizeMediaUrl } from '../utils.js';

function progressBarClass(status: DownloadStatus): string {
  switch (status) {
    case 'Paused': return 'dl-progress-fill paused';
    case 'Failed': return 'dl-progress-fill failed';
    default: return 'dl-progress-fill';
  }
}

function cleanQueueFormat(item: DownloadItemDto): string {
  const raw = item.formatDescription || platformDisplayName(item.platform);
  if (/photo|foto|carousel/i.test(raw)) {
    return raw.replace(/\s*·\s*(1080p|720p|480p|360p|4k|best|original audio)/gi, '').trim();
  }
  return raw;
}

function humanizeQueueError(err: string | undefined): string {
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

function formatLeftStatsHtml(item: DownloadItemDto): string {
  const pct = Math.max(0, Math.min(100, Math.round(item.progressPercentage || 0)));
  if (item.status === 'Downloading') {
    const parts: string[] = [
      `<strong class="tabular-nums" style="color:var(--ink-primary); font-weight:600;">${pct}%</strong>`
    ];
    if (item.speedText && item.speedText !== '0 KB/s') {
      parts.push(`<span class="tabular-nums">${escapeHtml(item.speedText)}</span>`);
    } else {
      parts.push(`<span>Connecting...</span>`);
    }
    if (item.etaText && item.etaText !== '--') {
      parts.push(`<span class="tabular-nums" style="color:var(--ink-muted);">ETA ${escapeHtml(item.etaText)}</span>`);
    }
    return parts.join('<span class="meta-dot">·</span>');
  }
  if (item.status === 'Failed') {
    const msg = humanizeQueueError(item.errorMessage);
    return `<span class="queue-error-text" title="${escapeHtml(item.errorMessage || msg)}">${escapeHtml(msg)}</span>`;
  }
  if (item.status === 'Completed') {
    const size = item.verifiedSizeText || item.totalSizeText;
    return `
      <span class="queue-done-label">
        ${icon('check', 13)}
        <span>Completed</span>
        ${size && size !== '--' ? `<span class="meta-dot">·</span><span class="tabular-nums">${escapeHtml(size)}</span>` : ''}
      </span>
    `;
  }
  if (item.status === 'Paused') {
    return `<span class="tabular-nums" style="color:var(--ink-secondary);">Paused · ${pct}%</span>`;
  }
  return `<span style="color:var(--ink-muted);">Queued</span>`;
}

/**
 * Updates progress bars and metrics in-place without tearing down DOM rows (Yomic v2 pattern).
 * Returns false if structure/status changed and a full re-render is required.
 */
export function updateQueueInPlace(container: HTMLElement, items: DownloadItemDto[]): boolean {
  const list = container.querySelector<HTMLElement>('.queue-list');
  if (!list) return false;

  const rows = list.querySelectorAll<HTMLElement>('.queue-row');
  if (rows.length !== items.length) return false;

  for (let i = 0; i < items.length; i++) {
    const item = items[i];
    const row = rows[i];
    if (row.dataset.dlId !== item.id || row.dataset.dlStatus !== item.status) {
      return false;
    }

    const fill = row.querySelector<HTMLElement>('.dl-progress-fill');
    if (fill) {
      const pct = Math.max(0, Math.min(100, item.progressPercentage || 0));
      fill.style.width = `${pct}%`;
      fill.className = progressBarClass(item.status);
    }

    const leftStats = row.querySelector<HTMLElement>('[data-stats-left]');
    if (leftStats) {
      leftStats.innerHTML = formatLeftStatsHtml(item);
    }

    const sizeEl = row.querySelector<HTMLElement>('[data-stats-size]');
    if (sizeEl) {
      sizeEl.textContent = item.status === 'Completed' ? '' : (item.verifiedSizeText || item.totalSizeText || '');
    }
  }

  return true;
}

export function renderQueueView(app: NesiaApp, container: HTMLElement): void {
  const items = app.queue.items;
  const activeCount = app.queue.activeCount;

  const hasDownloading = items.some((i) => i.status === 'Downloading');
  const hasPaused = items.some((i) => i.status === 'Paused');
  const hasFailed = items.some((i) => i.status === 'Failed');
  const hasCompleted = items.some((i) => i.status === 'Completed');
  const hasCancelable = items.some((i) => i.status === 'Downloading' || i.status === 'Waiting' || i.status === 'Paused');

  const actionsHtml = items.length > 0
    ? `
      ${hasDownloading ? `<button id="btnQueuePauseAll" class="btn-ghost btn-sm" type="button">${icon('pause', 14)}<span>Pause All</span></button>` : ''}
      ${!hasDownloading && hasPaused ? `<button id="btnQueueResumeAll" class="btn-ghost btn-sm" type="button">${icon('play', 14)}<span>Resume All</span></button>` : ''}
      ${hasFailed ? `<button id="btnQueueRetryFailed" class="btn-ghost btn-sm" type="button">${icon('retry', 14)}<span>Retry Failed</span></button>` : ''}
      ${hasCompleted ? `<button id="btnQueueClearDone" class="btn-ghost btn-sm" type="button"><span>Clear Completed</span></button>` : ''}
      ${hasCancelable ? `<button id="btnQueueCancelAll" class="btn-ghost btn-sm danger-hover" type="button"><span>Cancel All</span></button>` : ''}
    `
    : '';

  app.setTopbar('Queue', '', '', false);

  const countText =
    activeCount > 0
      ? `${activeCount} active · ${items.length} total`
      : items.length > 0
        ? `${items.length} total`
        : '';

  const inner = document.createElement('div');
  inner.className = 'view-container-inner';

  const headerHtml = `
    <div class="page-inline-header">
      <div class="page-inline-title-group">
        <h1 class="page-inline-title">Queue</h1>
        <span id="queueHeaderCount" class="page-inline-count tabular-nums">${escapeHtml(countText)}</span>
      </div>
      ${actionsHtml ? `<div class="page-inline-actions">${actionsHtml}</div>` : ''}
    </div>
  `;

  if (items.length === 0) {
    inner.innerHTML = `
      ${headerHtml}
      <div class="empty-state-box">
        <div class="empty-state-icon">${icon('download', 42)}</div>
        <div class="empty-state-title">Queue is empty</div>
        <div class="empty-state-desc">Active and queued downloads appear here.</div>
      </div>
    `;
    container.appendChild(inner);
    return;
  }

  inner.innerHTML = `
    ${headerHtml}
    <div class="queue-list">
      ${items.map((item) => {
        const pct = Math.max(0, Math.min(100, item.progressPercentage || 0));
        const thumb = sanitizeMediaUrl(item.thumbnailUrl);
        const title = item.title || 'Untitled Media';
        const cleanAuthor = (item.author || '').replace(/^@/, '');
        const showAuthor = cleanAuthor && !title.toLowerCase().includes(cleanAuthor.toLowerCase());
        const showProgress = item.status !== 'Completed';
        const rightSize = item.status === 'Completed' ? '' : (item.verifiedSizeText || item.totalSizeText || '');

        return `
          <article class="queue-row" data-dl-id="${escapeHtml(item.id)}" data-dl-status="${escapeHtml(item.status)}">
            <div class="row-thumb">
              ${getPlatformIconSvg(item.platform, 20, '')}
              ${thumb ? `<img src="${escapeHtml(thumb)}" alt="" loading="lazy" referrerpolicy="no-referrer" />` : ''}
            </div>

            <div class="queue-row-main">
              <div class="queue-row-top">
                <h3 class="row-title" title="${escapeHtml(title)}">${escapeHtml(title)}</h3>
              </div>

              <div class="queue-row-meta">
                <span>${escapeHtml(cleanQueueFormat(item))}</span>
                ${showAuthor ? `<span class="meta-dot">·</span><span>@${escapeHtml(cleanAuthor)}</span>` : ''}
              </div>

              ${showProgress ? `
                <div class="dl-progress-track">
                  <div class="${progressBarClass(item.status)}" style="width: ${pct}%;"></div>
                </div>
              ` : ''}

              <div class="queue-stats-strip">
                <div class="queue-stats-left" data-stats-left>${formatLeftStatsHtml(item)}</div>
                <span class="tabular-nums" data-stats-size style="color:var(--ink-muted);">${escapeHtml(rightSize)}</span>
              </div>
            </div>

            <div class="queue-row-actions">
              ${item.status === 'Downloading' ? `
                <button class="icon-btn-ghost" type="button" data-dl-pause="${escapeHtml(item.id)}" title="Pause" aria-label="Pause">
                  ${icon('pause', 15)}
                </button>
              ` : item.status === 'Paused' || item.status === 'Failed' ? `
                <button class="icon-btn-ghost" type="button" data-dl-resume="${escapeHtml(item.id)}" title="${item.status === 'Failed' ? 'Retry' : 'Resume'}" aria-label="Resume">
                  ${icon(item.status === 'Failed' ? 'retry' : 'play', 15)}
                </button>
              ` : item.status === 'Completed' && item.outputFilePath ? `
                <button class="icon-btn-ghost" type="button" data-dl-folder="${escapeHtml(item.outputFilePath)}" title="Show in Folder" aria-label="Show in Folder">
                  ${icon('folder', 15)}
                </button>
              ` : ''}

              <button class="icon-btn-ghost danger" type="button" data-dl-cancel="${escapeHtml(item.id)}" title="${item.status === 'Completed' ? 'Remove from queue' : 'Cancel download'}" aria-label="Cancel">
                ${icon('close', 15)}
              </button>
            </div>
          </article>
        `;
      }).join('')}
    </div>
  `;

  container.appendChild(inner);

  inner.querySelector('#btnQueuePauseAll')?.addEventListener('click', () => void app.queueAction('queue:pause-all'));
  inner.querySelector('#btnQueueResumeAll')?.addEventListener('click', () => void app.queueAction('queue:resume-all'));
  inner.querySelector('#btnQueueRetryFailed')?.addEventListener('click', () => void app.queueAction('queue:retry-failed'));
  inner.querySelector('#btnQueueClearDone')?.addEventListener('click', () => void app.queueAction('queue:clear-completed'));
  inner.querySelector('#btnQueueCancelAll')?.addEventListener('click', async () => {
    const ok = await app.modal.confirm({
      title: 'Cancel All Downloads?',
      description: 'All active, waiting, and paused downloads in the queue will be stopped and removed.',
      confirmLabel: 'Cancel All',
      danger: true
    });
    if (ok) void app.queueAction('queue:cancel-all');
  });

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

  inner.querySelectorAll<HTMLButtonElement>('[data-dl-pause]').forEach((b) => {
    b.addEventListener('click', () => void app.queueAction('queue:pause', { id: b.dataset.dlPause }));
  });
  inner.querySelectorAll<HTMLButtonElement>('[data-dl-resume]').forEach((b) => {
    b.addEventListener('click', () => void app.queueAction('queue:resume', { id: b.dataset.dlResume }));
  });
  inner.querySelectorAll<HTMLButtonElement>('[data-dl-cancel]').forEach((b) => {
    b.addEventListener('click', () => void app.queueAction('queue:cancel', { id: b.dataset.dlCancel }));
  });
  inner.querySelectorAll<HTMLButtonElement>('[data-dl-folder]').forEach((b) => {
    b.addEventListener('click', () => {
      const path = b.dataset.dlFolder;
      if (path) void app.bridge.invoke('history:show-in-folder', { path });
    });
  });
}
