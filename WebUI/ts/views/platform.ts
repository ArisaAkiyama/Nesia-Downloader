/* =========================================================================
 * NESIA DOWNLOADER V3 — PLATFORM WORKSPACE (LINK BAR, PREVIEW & CAROUSEL)
 * ========================================================================= */

import type { NesiaApp } from '../app.js';
import { getPlatformIconSvg, icon } from '../icons.js';
import {
  CarouselMediaItem,
  DownloadEnqueuePayload,
  MediaMetadata,
  PlatformType
} from '../types.js';
import {
  escapeHtml,
  formatQualityLabel,
  normalizeDefaultQuality,
  platformDisplayName,
  platformPlaceholder,
  sanitizeMediaUrl
} from '../utils.js';

export interface PreviewSelectionState {
  mediaUrl: string;
  format: string;
  container: 'MP4' | 'WEBM';
  audioFormat: 'MP3' | 'M4A' | 'OPUS';
  quality: string;
  withoutWatermark: boolean;
  includeAlbumArt: boolean;
  includeSubtitles: boolean;
}

export function createInitialPreviewState(meta: MediaMetadata, defaultQualityPref: string): PreviewSelectionState {
  const state: PreviewSelectionState = {
    mediaUrl: meta.url,
    format: 'Video',
    container: 'MP4',
    audioFormat: 'MP3',
    quality: '1080p HD',
    withoutWatermark: true,
    includeAlbumArt: true,
    includeSubtitles: false
  };

  if (meta.platform === 'YouTubeMusic') {
    state.format = 'MP3';
    state.quality = '320 kbps';
    state.includeAlbumArt = true;
    return state;
  }

  if (meta.platform === 'YouTube') {
    state.format = 'Video';
    state.container = 'MP4';
    state.audioFormat = 'MP3';
    const firstVideo = (meta.availableOptions || []).find((o) => !o.isAudioOnly);
    state.quality = firstVideo?.label || '1080p HD';
    return state;
  }

  const isPhoto =
    meta.isCarousel ||
    meta.url.includes('/photo/') ||
    meta.selectedFormat === 'Foto' ||
    meta.selectedFormat === 'Photo' ||
    meta.contentType === 'Foto' ||
    meta.contentType === 'Photo';

  if (isPhoto) {
    state.format = 'Photo';
    state.quality = 'Original';
    return state;
  }

  state.format = 'Video';
  const videoOpts = (meta.availableOptions || []).filter((o) => !o.isAudioOnly);
  if (videoOpts.length > 0) {
    const pref = normalizeDefaultQuality(defaultQualityPref);
    if (pref === 'Data Saver') {
      state.quality = videoOpts[videoOpts.length - 1].label;
    } else if (pref === 'Medium' && videoOpts.length > 1) {
      state.quality = videoOpts[Math.floor(videoOpts.length / 2)].label;
    } else {
      state.quality = videoOpts[0].label;
    }
  } else {
    state.quality = '1080p HD';
  }

  return state;
}

function getAvailableFormats(meta: MediaMetadata): string[] {
  const isPhoto =
    meta.selectedFormat === 'Foto' ||
    meta.selectedFormat === 'Photo' ||
    meta.contentType === 'Foto' ||
    meta.contentType === 'Photo' ||
    meta.url.includes('/photo/');

  switch (meta.platform) {
    case 'YouTubeMusic':
      return ['MP3', 'M4A', 'OPUS'];
    case 'YouTube':
      return ['Video', 'Audio Only'];
    case 'Instagram':
    case 'X':
      return isPhoto ? ['Photo'] : ['Video', 'Audio Only (MP3)'];
    case 'TikTok':
      return isPhoto ? ['Photo', 'Audio Only (MP3)'] : ['Video', 'Audio Only (MP3)'];
    default:
      return ['Video', 'Audio Only (MP3)'];
  }
}

function isAudioFormat(meta: MediaMetadata, format: string): boolean {
  return (
    format.includes('Audio') ||
    format === 'MP3' ||
    format === 'M4A' ||
    format === 'OPUS' ||
    meta.platform === 'YouTubeMusic'
  );
}

function getQualityOptions(meta: MediaMetadata, state: PreviewSelectionState): string[] {
  if (meta.platform === 'YouTubeMusic' || (meta.platform === 'YouTube' && state.format === 'Audio Only')) {
    const codec = meta.platform === 'YouTubeMusic' ? state.format : state.audioFormat;
    if (codec === 'MP3') return ['320 kbps', '256 kbps', '192 kbps', '128 kbps'];
    if (codec === 'M4A') return ['256 kbps', '192 kbps', '128 kbps'];
    if (codec === 'OPUS') return ['Original Audio'];
    return ['320 kbps', '256 kbps', '192 kbps', '128 kbps'];
  }

  if (isAudioFormat(meta, state.format)) {
    return ['320 kbps', '256 kbps', '128 kbps'];
  }

  if (state.format === 'Photo') {
    return [];
  }

  const videoOpts = (meta.availableOptions || [])
    .filter((o) => !o.isAudioOnly)
    .map((o) => o.label)
    .filter((v, idx, arr) => v && arr.indexOf(v) === idx);

  if (videoOpts.length > 0) return videoOpts;
  return ['1080p HD', '720p', '480p', '360p'];
}

function getCleanTitle(meta: MediaMetadata): string {
  const raw = (meta.title || '').trim();
  const cleanAuthor = (meta.author || '').trim().replace(/^@/, '');
  const isFallback =
    !raw ||
    /^media tanpa judul$/i.test(raw) ||
    /^media /i.test(raw) ||
    /^tiktok (oleh|video by|video #)/i.test(raw) ||
    /^(foto|video|postingan) instagram oleh /i.test(raw) ||
    / on tiktok$/i.test(raw) ||
    (cleanAuthor.length > 0 && (raw.toLowerCase() === cleanAuthor.toLowerCase() || raw.toLowerCase() === `@${cleanAuthor.toLowerCase()}`));

  if (isFallback) {
    if (meta.isCarousel) {
      const count = meta.carouselItems?.length || meta.directDownloadUrls?.length || 0;
      return count > 0 ? `Carousel (${count} Items)` : 'Carousel';
    }
    if (meta.platform === 'TikTok') return meta.contentType === 'Foto' ? 'TikTok Photo' : 'TikTok Video';
    if (meta.platform === 'Instagram') {
      if (meta.contentType === 'Foto') return 'Instagram Photo';
      if (meta.contentType === 'Reel') return 'Instagram Reel';
      return 'Instagram Post';
    }
    return `${platformDisplayName(meta.platform)} Media`;
  }
  return raw;
}

function translateContentType(ct: string | undefined): string {
  switch ((ct || '').toLowerCase()) {
    case 'postingan': return 'Post';
    case 'foto': return 'Photo';
    case 'reel': return 'Reel';
    case 'story': return 'Story';
    case 'carousel': return 'Carousel';
    default: return ct || '';
  }
}

export function renderLinkBarHtml(
  platform: PlatformType,
  url: string,
  isLoading: boolean,
  errorMessage: string | null,
  detectedPlatform: PlatformType | null
): string {
  const activeIconPlat = detectedPlatform && detectedPlatform !== 'Unknown' ? detectedPlatform : platform;

  return `
    <div class="link-bar-wrap">
      <div class="link-command-bar">
        <span class="link-bar-icon ${detectedPlatform && detectedPlatform !== 'Unknown' ? 'detected' : ''}">
          ${getPlatformIconSvg(activeIconPlat, 16, '')}
        </span>
        <input id="linkUrlInput"
               class="link-bar-input"
               type="text"
               spellcheck="false"
               autocomplete="off"
               value="${escapeHtml(url)}"
               placeholder="${escapeHtml(platformPlaceholder(platform))}" />
        ${url ? `<button id="btnClearUrl" class="link-bar-clear" type="button" title="Clear link" aria-label="Clear link">${icon('close', 14)}</button>` : ''}
        <button id="btnPasteUrl" class="btn-ghost btn-sm" type="button" title="Paste from clipboard" ${isLoading ? 'disabled' : ''}>
          ${icon('paste', 14)}
          <span>Paste</span>
        </button>
        <button id="btnInspectUrl" class="btn-primary btn-sm" type="button" ${isLoading ? 'disabled' : ''}>
          ${isLoading ? `${icon('spinner', 14)}<span>Inspecting...</span>` : `<span>Inspect</span>`}
        </button>
      </div>
      ${errorMessage ? `
        <div class="link-error-banner" role="alert">
          ${icon('alert', 16)}
          <span>${escapeHtml(errorMessage)}</span>
        </div>` : ''}
    </div>
  `;
}

export function renderSkeletonPreviewHtml(): string {
  return `
    <div class="skeleton-card" aria-busy="true" aria-label="Inspecting media link">
      <div class="skeleton-box" style="width: 240px; height: 148px; flex-shrink: 0;"></div>
      <div style="flex: 1; display: flex; flex-direction: column; gap: 12px; justify-content: center;">
        <div class="skeleton-box" style="width: 32%; height: 14px;"></div>
        <div class="skeleton-box" style="width: 78%; height: 22px;"></div>
        <div class="skeleton-box" style="width: 48%; height: 14px;"></div>
        <div class="skeleton-box" style="width: 100%; height: 38px; margin-top: 8px;"></div>
      </div>
    </div>
  `;
}

export function renderOfflineStateHtml(isChecking: boolean): string {
  return `
    <div class="offline-state-screen" role="status" aria-live="polite">
      <h2 class="offline-state-title">No internet connection</h2>
      <p class="offline-state-desc">
        Check your connection. If the problem persists, try again later.
      </p>
      <div class="offline-state-actions">
        <button id="btnOfflineRefresh" class="offline-pill-btn" type="button" ${isChecking ? 'disabled' : ''}>
          ${isChecking ? `${icon('spinner', 14)}<span>Checking...</span>` : `<span>Refresh</span>`}
        </button>
        <button id="btnOfflineRetry" class="offline-text-btn" type="button" ${isChecking ? 'disabled' : ''}>
          Try again
        </button>
      </div>
    </div>
  `;
}

export function renderPlatformEmptyStateHtml(platform: PlatformType): string {
  const hint =
    platform === 'Instagram' || platform === 'TikTok'
      ? 'Paste a link or @username above.'
      : 'Paste a link above to inspect and download.';
  return `
    <div class="empty-state-box">
      <div class="empty-state-icon">
        ${getPlatformIconSvg(platform, 44, '')}
      </div>
      <div class="empty-state-desc">${hint}</div>
    </div>
  `;
}

export function renderSingleMediaPreview(
  app: NesiaApp,
  host: HTMLElement,
  meta: MediaMetadata,
  state: PreviewSelectionState
): void {
  const thumbUrl = sanitizeMediaUrl(
    meta.thumbnailUrl || (meta.isCarousel && meta.carouselItems[0]?.thumbnailUrl) || ''
  );

  const isSquare =
    meta.platform === 'YouTubeMusic' ||
    ((meta.platform === 'Instagram' || meta.platform === 'TikTok' || meta.platform === 'X') &&
      (state.format === 'Photo' || meta.isCarousel || meta.url.includes('/photo/')));
  const isVertical =
    !isSquare &&
    (meta.platform === 'TikTok' || (meta.platform === 'Instagram' && meta.contentType === 'Reel'));
  const ratioCls = isSquare ? 'ratio-square' : isVertical ? 'ratio-vertical' : 'ratio-video';

  const formats = getAvailableFormats(meta);
  const qualities = getQualityOptions(meta, state);
  const audioMode = isAudioFormat(meta, state.format);
  const selectedCarouselCount = (meta.carouselItems || []).filter((c) => c.isSelected).length;

  const ctaLabel = (() => {
    if (meta.isCarousel && !audioMode) {
      return selectedCarouselCount > 0
        ? `Download ${selectedCarouselCount} ${selectedCarouselCount === 1 ? 'Slide' : 'Slides'}`
        : 'Select at Least 1 Slide';
    }
    if (state.format === 'Photo') {
      return 'Download Photo';
    }
    const kind = audioMode ? 'Audio' : 'Video';
    return `Download ${kind} · ${formatQualityLabel(state.quality, audioMode)}`;
  })();

  const hasFormatChoice = formats.length > 1;
  const hasContainerChoice = meta.platform === 'YouTube' && state.format === 'Video';
  const hasCodecChoice = meta.platform === 'YouTube' && state.format === 'Audio Only';
  const hasQualityChoice = qualities.length > 1;
  const hasToggles =
    (meta.platform === 'TikTok' && state.format === 'Video') ||
    meta.platform === 'YouTubeMusic' ||
    (meta.platform === 'YouTube' && state.format === 'Audio Only') ||
    (meta.platform === 'YouTube' && state.format === 'Video' && meta.hasSubtitles);
  const showOptionsBox = !meta.isCarousel && (hasFormatChoice || hasContainerChoice || hasCodecChoice || hasQualityChoice || hasToggles);

  const wrapper = document.createElement('div');
  wrapper.style.display = 'flex';
  wrapper.style.flexDirection = 'column';
  wrapper.style.gap = '18px';

  wrapper.innerHTML = `
    <section class="studio-card">
      <div class="studio-thumb-wrap ${ratioCls}">
        <div class="studio-thumb-fallback">
          ${getPlatformIconSvg(meta.platform, 26, '')}
          <span>Preview</span>
        </div>
        ${thumbUrl ? `<img class="studio-thumb-img" src="${escapeHtml(thumbUrl)}" alt="" referrerpolicy="no-referrer" />` : ''}
        ${meta.duration ? `<span class="studio-thumb-badge tabular-nums">${icon('clock', 12)}${escapeHtml(meta.duration)}</span>` : meta.isCarousel ? `<span class="studio-thumb-badge tabular-nums">${meta.carouselItems.length} Slides</span>` : ''}
      </div>

      <div class="studio-body">
        <div>
          <div class="studio-meta-strip">
            <span class="studio-platform-tag">
              ${getPlatformIconSvg(meta.platform, 13, '')}
              <span>${escapeHtml(platformDisplayName(meta.platform))}</span>
            </span>
            ${meta.contentType ? `<span>·</span><span>${escapeHtml(translateContentType(meta.contentType))}</span>` : ''}
            ${state.format === 'Photo' && !meta.isCarousel ? `<span>·</span><span>Original JPG</span>` : ''}
            ${meta.platform === 'YouTube' && meta.hasSubtitles ? `<span>·</span><span class="status-pill success">Subtitles</span>` : ''}
          </div>
          <h2 class="studio-title" title="${escapeHtml(meta.title)}">${escapeHtml(getCleanTitle(meta))}</h2>
          <div class="studio-author">
            ${meta.author ? `@${escapeHtml(meta.author.replace(/^@/, ''))}` : ''}
            ${meta.album ? ` · ${escapeHtml(meta.album)}` : ''}
          </div>
        </div>

        ${showOptionsBox ? `
          <div class="studio-options-box">
            ${hasFormatChoice ? `
              <div class="option-row">
                <span class="option-label">Format</span>
                <div class="option-chips">
                  ${formats.map((f) => `
                    <button type="button" class="filter-pill ${state.format === f ? 'active' : ''}" data-select-format="${escapeHtml(f)}">
                      ${f === 'Photo' ? icon('photo', 13) : isAudioFormat(meta, f) ? icon('audio', 13) : icon('video', 13)}
                      <span>${escapeHtml(f)}</span>
                    </button>`).join('')}
                </div>
              </div>` : ''}

            ${hasContainerChoice ? `
              <div class="option-row">
                <span class="option-label">Container</span>
                <div class="option-chips">
                  ${(['MP4', 'WEBM'] as const).map((c) => `
                    <button type="button" class="filter-pill ${state.container === c ? 'active' : ''}" data-select-container="${c}">${c}</button>
                  `).join('')}
                </div>
              </div>` : ''}

            ${hasCodecChoice ? `
              <div class="option-row">
                <span class="option-label">Codec</span>
                <div class="option-chips">
                  ${(['MP3', 'M4A', 'OPUS'] as const).map((a) => `
                    <button type="button" class="filter-pill ${state.audioFormat === a ? 'active' : ''}" data-select-audio-fmt="${a}">${a}</button>
                  `).join('')}
                </div>
              </div>` : ''}

            ${hasQualityChoice ? `
              <div class="option-row">
                <span class="option-label">${audioMode ? 'Bitrate' : 'Quality'}</span>
                <div class="option-chips">
                  ${qualities.map((q) => `
                    <button type="button" class="filter-pill ${state.quality === q ? 'active' : ''}" data-select-quality="${escapeHtml(q)}">
                      ${escapeHtml(formatQualityLabel(q, audioMode))}
                    </button>`).join('')}
                </div>
              </div>` : ''}

            ${hasToggles ? `
              <div class="option-toggles">
                ${meta.platform === 'TikTok' && state.format === 'Video' ? `
                  <label class="checkbox-label">
                    <input type="checkbox" id="chkNoWatermark" ${state.withoutWatermark ? 'checked' : ''} />
                    <span>Watermark-free HD</span>
                  </label>` : ''}
                ${meta.platform === 'YouTubeMusic' || (meta.platform === 'YouTube' && state.format === 'Audio Only') ? `
                  <label class="checkbox-label">
                    <input type="checkbox" id="chkAlbumArt" ${state.includeAlbumArt ? 'checked' : ''} />
                    <span>Embed Album Art &amp; ID3 Tags</span>
                  </label>` : ''}
                ${meta.platform === 'YouTube' && state.format === 'Video' && meta.hasSubtitles ? `
                  <label class="checkbox-label">
                    <input type="checkbox" id="chkSubtitles" ${state.includeSubtitles ? 'checked' : ''} />
                    <span>Download Subtitles</span>
                  </label>` : ''}
              </div>` : ''}
          </div>
        ` : ''}

        <div class="studio-cta-row">
          <button id="btnStartSingleDownload"
                  class="btn-primary studio-cta-btn"
                  type="button"
                  ${meta.isCarousel && !audioMode && selectedCarouselCount === 0 ? 'disabled' : ''}>
            ${icon('download', 15)}
            <span>${escapeHtml(ctaLabel)}</span>
          </button>
          ${meta.isCarousel ? `<span class="studio-quality-note tabular-nums">${selectedCarouselCount} of ${meta.carouselItems.length} slides selected</span>` : ''}
        </div>
      </div>
    </section>

    ${meta.isCarousel && meta.carouselItems.length > 0 ? `
      <section class="section-flat">
        <div class="subnav-bar">
          <div class="subnav-tabs">
            <span class="subnav-tab active">
              <span>Slides</span>
              <span class="subnav-count tabular-nums">${meta.carouselItems.length}</span>
            </span>
          </div>
          <div class="subnav-actions">
            <button id="btnCarouselSelectAll" class="btn-ghost btn-sm" type="button">Select All</button>
            ${selectedCarouselCount > 0 ? `<button id="btnCarouselDeselectAll" class="btn-ghost btn-sm" type="button">Clear</button>` : ''}
          </div>
        </div>
        <div class="media-grid ${selectedCarouselCount > 0 ? 'has-selection' : ''}">
          ${meta.carouselItems.map((item) => `
            <div class="media-tile ${item.isSelected ? 'selected' : ''}" data-carousel-idx="${item.index}" title="Slide #${item.index} (${item.isVideo ? 'Video · MP4' : 'Photo · JPG'})">
              <div class="media-tile-thumb">
                <span style="color:var(--ink-muted); font-size:11px;">#${item.index}</span>
                ${sanitizeMediaUrl(item.thumbnailUrl) ? `<img src="${escapeHtml(sanitizeMediaUrl(item.thumbnailUrl))}" alt="" loading="lazy" referrerpolicy="no-referrer" />` : ''}
                <div class="media-tile-check">${icon('check', 12)}</div>
                <span class="media-tile-badge">${item.isVideo ? 'Video' : `#${item.index}`}</span>
                <button type="button" class="media-tile-quickdl" data-carousel-dl="${item.index}" title="Download slide #${item.index}">
                  ${icon('download', 14)}
                </button>
              </div>
            </div>
          `).join('')}
        </div>
      </section>
    ` : ''}
  `;

  host.appendChild(wrapper);

  // Image error fallback
  wrapper.querySelectorAll<HTMLImageElement>('img').forEach((img) => {
    img.addEventListener('error', () => {
      img.style.display = 'none';
    });
  });

  // Format / container / codec / quality bindings
  wrapper.querySelectorAll<HTMLButtonElement>('[data-select-format]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const fmt = btn.dataset.selectFormat || 'Video';
      state.format = fmt;
      const nextQualities = getQualityOptions(meta, state);
      if (nextQualities.length > 0) state.quality = nextQualities[0];
      app.renderCurrentView();
    });
  });

  wrapper.querySelectorAll<HTMLButtonElement>('[data-select-container]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.container = (btn.dataset.selectContainer as 'MP4' | 'WEBM') || 'MP4';
      app.renderCurrentView();
    });
  });

  wrapper.querySelectorAll<HTMLButtonElement>('[data-select-audio-fmt]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.audioFormat = (btn.dataset.selectAudioFmt as 'MP3' | 'M4A' | 'OPUS') || 'MP3';
      const nextQualities = getQualityOptions(meta, state);
      if (nextQualities.length > 0) state.quality = nextQualities[0];
      app.renderCurrentView();
    });
  });

  wrapper.querySelectorAll<HTMLButtonElement>('[data-select-quality]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.quality = btn.dataset.selectQuality || '1080p HD';
      app.renderCurrentView();
    });
  });

  wrapper.querySelector<HTMLInputElement>('#chkNoWatermark')?.addEventListener('change', (e) => {
    state.withoutWatermark = (e.target as HTMLInputElement).checked;
  });
  wrapper.querySelector<HTMLInputElement>('#chkAlbumArt')?.addEventListener('change', (e) => {
    state.includeAlbumArt = (e.target as HTMLInputElement).checked;
  });
  wrapper.querySelector<HTMLInputElement>('#chkSubtitles')?.addEventListener('change', (e) => {
    state.includeSubtitles = (e.target as HTMLInputElement).checked;
  });

  // In-place selection sync for direct-link carousel (zero thumbnail flash)
  const syncCarouselSelectionDom = (): void => {
    const selCount = meta.carouselItems.filter((c) => c.isSelected).length;
    const grid = wrapper.querySelector('.media-grid');
    grid?.classList.toggle('has-selection', selCount > 0);
    wrapper.querySelectorAll<HTMLElement>('[data-carousel-idx]').forEach((t) => {
      const idx = Number(t.dataset.carouselIdx);
      const c = meta.carouselItems.find((x) => x.index === idx);
      t.classList.toggle('selected', Boolean(c?.isSelected));
    });
    const ctaBtn = wrapper.querySelector<HTMLButtonElement>('#btnStartSingleDownload');
    if (ctaBtn) {
      ctaBtn.disabled = selCount === 0;
      const span = ctaBtn.querySelector('span');
      if (span) {
        span.textContent = selCount > 0 ? `Download ${selCount} Selected` : 'Select Slides to Download';
      }
    }
  };

  // Carousel controls
  wrapper.querySelector('#btnCarouselSelectAll')?.addEventListener('click', () => {
    meta.carouselItems.forEach((c) => (c.isSelected = true));
    syncCarouselSelectionDom();
  });
  wrapper.querySelector('#btnCarouselDeselectAll')?.addEventListener('click', () => {
    meta.carouselItems.forEach((c) => (c.isSelected = false));
    syncCarouselSelectionDom();
  });
  const proxyLightboxImage = async (url: string): Promise<string | null> => {
    try {
      const res = await app.bridge.invoke<{ dataUrl?: string }>('media:proxy-image', { url });
      return res?.dataUrl || null;
    } catch {
      return null;
    }
  };

  wrapper.querySelectorAll<HTMLElement>('[data-carousel-idx]').forEach((tile) => {
    const idx = Number(tile.dataset.carouselIdx);
    const slidePos = meta.carouselItems.findIndex((c) => c.index === idx);
    const target = slidePos >= 0 ? meta.carouselItems[slidePos] : undefined;
    if (!target) return;

    tile.querySelector<HTMLElement>('.media-tile-check')?.addEventListener('click', (e) => {
      e.stopPropagation();
      target.isSelected = !target.isSelected;
      syncCarouselSelectionDom();
    });

    tile.addEventListener('click', () => {
      // If selection mode is already active (>= 1 selected), clicking any tile toggles selection instead of opening lightbox
      if (meta.carouselItems.some((c) => c.isSelected)) {
        target.isSelected = !target.isSelected;
        syncCarouselSelectionDom();
        return;
      }

      const slides = meta.carouselItems
        .map((c) => ({
          url: sanitizeMediaUrl(c.mediaUrl || c.thumbnailUrl),
          isVideo: Boolean(c.isVideo) || /\.mp4(\?|$)/i.test(c.mediaUrl || '')
        }))
        .filter((s) => Boolean(s.url));
      if (slides.length === 0) return;

      app.lightbox.open({
        slides,
        startIndex: Math.max(0, slidePos),
        proxyImage: proxyLightboxImage,
        onDownload: (activeIdx) => {
          const activeSlide = meta.carouselItems[activeIdx];
          if (activeSlide) void enqueueSingleCarouselSlide(app, meta, activeSlide);
        }
      });
    });
  });
  wrapper.querySelectorAll<HTMLButtonElement>('[data-carousel-dl]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      const idx = Number(btn.dataset.carouselDl);
      const target = meta.carouselItems.find((c) => c.index === idx);
      if (target) {
        void enqueueSingleCarouselSlide(app, meta, target);
      }
    });
  });

  // Main Download CTA
  wrapper.querySelector('#btnStartSingleDownload')?.addEventListener('click', () => {
    void enqueuePrimaryDownload(app, meta, state);
  });
}

async function enqueueSingleCarouselSlide(
  app: NesiaApp,
  meta: MediaMetadata,
  slide: CarouselMediaItem
): Promise<void> {
  const ext = slide.isVideo ? 'mp4' : 'jpg';
  const payload: DownloadEnqueuePayload = {
    url: meta.url,
    platform: meta.platform,
    title: `${meta.title || 'Carousel'} (Slide ${slide.index})`,
    author: meta.author,
    album: meta.album,
    thumbnailUrl: slide.thumbnailUrl,
    formatDescription: `${platformDisplayName(meta.platform)} · ${ext.toUpperCase()} · Slide ${slide.index} (${slide.isVideo ? 'Video' : 'Photo'})`,
    extension: ext,
    isCarousel: false,
    directDownloadUrls: [slide.mediaUrl]
  };
  await app.enqueueSingle(payload);
}

async function enqueuePrimaryDownload(
  app: NesiaApp,
  meta: MediaMetadata,
  state: PreviewSelectionState
): Promise<void> {
  const audioMode = isAudioFormat(meta, state.format);

  if (meta.isCarousel && !audioMode) {
    const selected = meta.carouselItems.filter((c) => c.isSelected && c.mediaUrl);
    if (selected.length === 0) return;

    const ext = selected.every((c) => !c.isVideo)
      ? 'jpg'
      : selected.every((c) => c.isVideo)
        ? 'mp4'
        : 'zip/multi';

    const payload: DownloadEnqueuePayload = {
      url: meta.url,
      platform: meta.platform,
      title: meta.title || 'Carousel Media',
      author: meta.author,
      album: meta.album,
      thumbnailUrl: meta.thumbnailUrl || selected[0].thumbnailUrl,
      formatDescription: `${platformDisplayName(meta.platform)} · Carousel · ${selected.length} Items`,
      extension: ext,
      isCarousel: true,
      directDownloadUrls: selected.map((c) => c.mediaUrl)
    };
    await app.enqueueSingle(payload);
    return;
  }

  let ext = 'mp4';
  let formatDesc = '';

  if (meta.platform === 'YouTubeMusic') {
    ext = state.format.toLowerCase();
    formatDesc = `YouTube Music · ${state.format} · ${state.quality}`;
  } else if (meta.platform === 'YouTube') {
    if (state.format === 'Audio Only') {
      ext = state.audioFormat.toLowerCase();
      formatDesc = `YouTube · Audio · ${state.audioFormat} · ${state.quality}`;
    } else {
      ext = state.container.toLowerCase();
      formatDesc = `YouTube · ${state.container} · ${state.quality}`;
    }
  } else {
    ext = state.format === 'Photo' ? 'jpg' : audioMode ? 'mp3' : 'mp4';
    formatDesc = `${platformDisplayName(meta.platform)} · ${ext.toUpperCase()} · ${audioMode ? 'Audio 320 kbps' : state.format === 'Photo' ? 'Photo Original' : state.quality}`;
  }

  let directUrls = meta.directDownloadUrls ? [...meta.directDownloadUrls] : [];
  if (audioMode && meta.audioUrl) {
    directUrls = [meta.audioUrl];
  }

  const payload: DownloadEnqueuePayload = {
    url: meta.url,
    platform: meta.platform,
    title: getCleanTitle(meta),
    author: meta.author,
    album: meta.album,
    thumbnailUrl: meta.thumbnailUrl,
    formatDescription: formatDesc,
    extension: ext,
    isCarousel: false,
    includeSubtitles: state.includeSubtitles,
    includeAlbumArt: state.includeAlbumArt,
    directDownloadUrls: directUrls
  };

  await app.enqueueSingle(payload);
}
