/* =========================================================================
 * NESIA DOWNLOADER V3 — YOUTUBE & YOUTUBE MUSIC PLAYLIST WORKSPACE
 * ========================================================================= */

import type { NesiaApp } from '../app.js';
import { getPlatformIconSvg, icon } from '../icons.js';
import { DownloadEnqueuePayload, YouTubePlaylistMetadata } from '../types.js';
import { escapeHtml, platformDisplayName, sanitizeMediaUrl } from '../utils.js';

export interface PlaylistUiState {
  playlistId: string;
  musicFormat: 'MP3' | 'M4A' | 'OPUS';
  videoKind: 'Video' | 'Audio Only';
  container: 'MP4' | 'WEBM';
  audioFormat: 'MP3' | 'M4A' | 'OPUS';
  quality: string;
  includeAlbumArt: boolean;
  includeSubtitles: boolean;
}

export function createInitialPlaylistState(playlist: YouTubePlaylistMetadata): PlaylistUiState {
  const isMusic = playlist.platform === 'YouTubeMusic';
  return {
    playlistId: playlist.id || playlist.url,
    musicFormat: 'MP3',
    videoKind: 'Video',
    container: 'MP4',
    audioFormat: 'MP3',
    quality: isMusic ? '320 kbps' : '1080p HD',
    includeAlbumArt: true,
    includeSubtitles: false
  };
}

function getBitrateOptions(codec: 'MP3' | 'M4A' | 'OPUS'): string[] {
  if (codec === 'OPUS') return ['Original Audio'];
  if (codec === 'M4A') return ['256 kbps', '192 kbps', '128 kbps'];
  return ['320 kbps', '256 kbps', '192 kbps', '128 kbps'];
}

export function renderYouTubePlaylistView(
  app: NesiaApp,
  host: HTMLElement,
  playlist: YouTubePlaylistMetadata,
  ui: PlaylistUiState
): void {
  const isMusic = playlist.platform === 'YouTubeMusic';
  const selected = playlist.items.filter((i) => i.isSelected);
  const coverUrl = sanitizeMediaUrl(playlist.thumbnailUrl || playlist.items[0]?.thumbnailUrl || '');
  const activeCodec = isMusic ? ui.musicFormat : ui.audioFormat;
  const qualityList =
    isMusic || ui.videoKind === 'Audio Only'
      ? getBitrateOptions(activeCodec)
      : ['2160p 4K', '1440p 2K', '1080p HD', '720p', '480p', '360p'];

  if (!qualityList.includes(ui.quality)) {
    ui.quality = qualityList[0];
  }

  const wrapper = document.createElement('div');
  wrapper.style.display = 'flex';
  wrapper.style.flexDirection = 'column';
  wrapper.style.gap = '14px';

  wrapper.innerHTML = `
    <!-- Playlist Header -->
    <section class="playlist-header-card">
      <div class="playlist-cover ${isMusic ? 'square' : 'wide'}">
        ${icon(isMusic ? 'audio' : 'playlist', 28)}
        ${coverUrl ? `<img src="${escapeHtml(coverUrl)}" alt="" referrerpolicy="no-referrer" />` : ''}
        <span class="studio-thumb-badge tabular-nums">${playlist.items.length} ${isMusic ? 'Tracks' : 'Videos'}</span>
      </div>

      <div style="flex:1; min-width:0; display:flex; flex-direction:column; gap:5px;">
        <div class="studio-meta-strip">
          <span class="studio-platform-tag">
            ${getPlatformIconSvg(playlist.platform, 14, '')}
            <span>${escapeHtml(platformDisplayName(playlist.platform))}</span>
          </span>
          <span>·</span>
          <span>${isMusic ? 'Album / Audio Playlist' : 'Video Playlist'}</span>
        </div>
        <h2 class="studio-title">${escapeHtml(playlist.title || 'Untitled Playlist')}</h2>
        ${playlist.author ? `<div class="studio-author">${escapeHtml(playlist.author)}</div>` : ''}
      </div>
    </section>

    <!-- Batch Format Configuration -->
    <section class="section-card">
      <div class="section-card-head">
        <div class="section-card-title">Batch Download Options</div>
      </div>

      <div style="display:flex; flex-direction:column; gap:10px;">
        ${isMusic ? `
          <div class="option-row">
            <span class="option-label">Format</span>
            <div class="option-chips">
              ${(['MP3', 'M4A', 'OPUS'] as const).map((f) => `
                <button type="button" class="filter-pill ${ui.musicFormat === f ? 'active' : ''}" data-pl-mfmt="${f}">${f}</button>
              `).join('')}
            </div>
          </div>
        ` : `
          <div class="option-row">
            <span class="option-label">Type</span>
            <div class="option-chips">
              ${(['Video', 'Audio Only'] as const).map((k) => `
                <button type="button" class="filter-pill ${ui.videoKind === k ? 'active' : ''}" data-pl-vkind="${k}">${k}</button>
              `).join('')}
            </div>
          </div>
          ${ui.videoKind === 'Video' ? `
            <div class="option-row">
              <span class="option-label">Container</span>
              <div class="option-chips">
                ${(['MP4', 'WEBM'] as const).map((c) => `
                  <button type="button" class="filter-pill ${ui.container === c ? 'active' : ''}" data-pl-cont="${c}">${c}</button>
                `).join('')}
              </div>
            </div>
          ` : `
            <div class="option-row">
              <span class="option-label">Codec</span>
              <div class="option-chips">
                ${(['MP3', 'M4A', 'OPUS'] as const).map((a) => `
                  <button type="button" class="filter-pill ${ui.audioFormat === a ? 'active' : ''}" data-pl-afmt="${a}">${a}</button>
                `).join('')}
              </div>
            </div>
          `}
        `}

        <div class="option-row">
          <span class="option-label">${isMusic || ui.videoKind === 'Audio Only' ? 'Bitrate' : 'Quality'}</span>
          <div class="option-chips">
            ${qualityList.map((q) => `
              <button type="button" class="filter-pill ${ui.quality === q ? 'active' : ''}" data-pl-qual="${escapeHtml(q)}">${escapeHtml(q)}</button>
            `).join('')}
          </div>
        </div>

        <div class="option-toggles">
          ${isMusic || ui.videoKind === 'Audio Only' ? `
            <label class="checkbox-label">
              <input type="checkbox" id="chkPlAlbumArt" ${ui.includeAlbumArt ? 'checked' : ''} />
              <span>Embed Album Art &amp; ID3 Tags</span>
            </label>
          ` : `
            <label class="checkbox-label">
              <input type="checkbox" id="chkPlSubtitles" ${ui.includeSubtitles ? 'checked' : ''} />
              <span>Download Subtitles (if available)</span>
            </label>
          `}
        </div>
      </div>
    </section>

    <!-- Track Selection List -->
    <section class="section-card" style="padding-bottom: 12px;">
      <div class="section-card-head">
        <div class="section-card-title">
          <span>${isMusic ? 'Tracks' : 'Videos'}</span>
          <span class="topbar-meta tabular-nums">${selected.length} of ${playlist.items.length} selected</span>
        </div>
        <div class="profile-selection-actions">
          <button id="btnPlSelectAll" class="btn-secondary btn-sm" type="button">Select All</button>
          ${selected.length > 0 ? `<button id="btnPlDeselectAll" class="btn-ghost btn-sm" type="button">Clear</button>` : ''}
        </div>
      </div>

      <div class="playlist-track-list">
        ${playlist.items.map((item, idx) => `
          <div class="playlist-track-row" data-pl-item="${idx}">
            <input type="checkbox" ${item.isSelected ? 'checked' : ''} aria-label="Select ${escapeHtml(item.title)}" style="accent-color:var(--accent-primary); width:15px; height:15px;" />
            <span class="playlist-track-index tabular-nums">${item.index || idx + 1}</span>
            <div class="playlist-track-thumb ${isMusic ? 'square' : ''}">
              ${sanitizeMediaUrl(item.thumbnailUrl) ? `<img src="${escapeHtml(sanitizeMediaUrl(item.thumbnailUrl))}" alt="" loading="lazy" referrerpolicy="no-referrer" />` : ''}
            </div>
            <div class="playlist-track-info">
              <span class="playlist-track-title" title="${escapeHtml(item.title)}">${escapeHtml(item.title)}</span>
              <span class="playlist-track-author">${escapeHtml(item.author || playlist.author)}</span>
            </div>
            ${item.duration ? `<span class="playlist-track-duration tabular-nums">${escapeHtml(item.duration)}</span>` : ''}
          </div>
        `).join('')}
      </div>
    </section>

    <!-- Sticky Batch Action Bar -->
    ${selected.length > 0 ? `
      <div class="batch-action-bar">
        <span class="batch-action-summary tabular-nums">
          <strong>${selected.length}</strong> ${isMusic ? (selected.length === 1 ? 'track' : 'tracks') : (selected.length === 1 ? 'video' : 'videos')} queued for download
        </span>
        <button id="btnPlDownloadBatch" class="btn-primary" type="button">
          ${icon('download', 15)}
          <span>Download ${selected.length} ${isMusic ? (selected.length === 1 ? 'Track' : 'Tracks') : (selected.length === 1 ? 'Video' : 'Videos')}</span>
        </button>
      </div>
    ` : ''}
  `;

  host.appendChild(wrapper);

  wrapper.querySelectorAll<HTMLImageElement>('img').forEach((img) => {
    img.addEventListener('error', () => {
      img.style.display = 'none';
    });
  });

  // Option bindings
  wrapper.querySelectorAll<HTMLButtonElement>('[data-pl-mfmt]').forEach((b) => {
    b.addEventListener('click', () => {
      ui.musicFormat = b.dataset.plMfmt as 'MP3' | 'M4A' | 'OPUS';
      ui.quality = getBitrateOptions(ui.musicFormat)[0];
      app.renderCurrentView();
    });
  });
  wrapper.querySelectorAll<HTMLButtonElement>('[data-pl-vkind]').forEach((b) => {
    b.addEventListener('click', () => {
      ui.videoKind = b.dataset.plVkind as 'Video' | 'Audio Only';
      ui.quality = ui.videoKind === 'Audio Only' ? getBitrateOptions(ui.audioFormat)[0] : '1080p HD';
      app.renderCurrentView();
    });
  });
  wrapper.querySelectorAll<HTMLButtonElement>('[data-pl-cont]').forEach((b) => {
    b.addEventListener('click', () => {
      ui.container = b.dataset.plCont as 'MP4' | 'WEBM';
      app.renderCurrentView();
    });
  });
  wrapper.querySelectorAll<HTMLButtonElement>('[data-pl-afmt]').forEach((b) => {
    b.addEventListener('click', () => {
      ui.audioFormat = b.dataset.plAfmt as 'MP3' | 'M4A' | 'OPUS';
      ui.quality = getBitrateOptions(ui.audioFormat)[0];
      app.renderCurrentView();
    });
  });
  wrapper.querySelectorAll<HTMLButtonElement>('[data-pl-qual]').forEach((b) => {
    b.addEventListener('click', () => {
      ui.quality = b.dataset.plQual || '1080p HD';
      app.renderCurrentView();
    });
  });

  wrapper.querySelector<HTMLInputElement>('#chkPlAlbumArt')?.addEventListener('change', (e) => {
    ui.includeAlbumArt = (e.target as HTMLInputElement).checked;
  });
  wrapper.querySelector<HTMLInputElement>('#chkPlSubtitles')?.addEventListener('change', (e) => {
    ui.includeSubtitles = (e.target as HTMLInputElement).checked;
  });

  // Track toggles
  wrapper.querySelector('#btnPlSelectAll')?.addEventListener('click', () => {
    playlist.items.forEach((i) => (i.isSelected = true));
    app.renderCurrentView();
  });
  wrapper.querySelector('#btnPlDeselectAll')?.addEventListener('click', () => {
    playlist.items.forEach((i) => (i.isSelected = false));
    app.renderCurrentView();
  });
  wrapper.querySelectorAll<HTMLElement>('[data-pl-item]').forEach((row) => {
    row.addEventListener('click', (e) => {
      const idx = Number(row.dataset.plItem);
      const item = playlist.items[idx];
      if (!item) return;
      if ((e.target as HTMLElement).tagName === 'INPUT') {
        item.isSelected = (e.target as HTMLInputElement).checked;
      } else {
        item.isSelected = !item.isSelected;
      }
      app.renderCurrentView();
    });
  });

  // Enqueue batch
  wrapper.querySelector('#btnPlDownloadBatch')?.addEventListener('click', async () => {
    const picked = playlist.items.filter((i) => i.isSelected);
    if (picked.length === 0) return;

    const payloads: DownloadEnqueuePayload[] = picked.map((item) => {
      let ext: string;
      let formatDesc: string;

      if (isMusic) {
        ext = ui.musicFormat.toLowerCase();
        formatDesc = `YouTube Music · ${ui.musicFormat} · ${ui.quality}`;
      } else if (ui.videoKind === 'Audio Only') {
        ext = ui.audioFormat.toLowerCase();
        formatDesc = `YouTube · Audio · ${ui.audioFormat} · ${ui.quality}`;
      } else {
        ext = ui.container.toLowerCase();
        formatDesc = `YouTube · ${ui.container} · ${ui.quality}`;
      }

      return {
        url: item.url,
        platform: playlist.platform,
        title: item.title,
        author: item.author || playlist.author,
        album: isMusic ? playlist.title : null,
        thumbnailUrl: item.thumbnailUrl,
        formatDescription: formatDesc,
        extension: ext,
        includeSubtitles: ui.includeSubtitles,
        includeAlbumArt: ui.includeAlbumArt
      };
    });

    await app.enqueueBatch(payloads);
  });
}
