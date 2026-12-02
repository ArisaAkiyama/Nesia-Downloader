/* =========================================================================
 * NESIA DOWNLOADER V3 — TIKTOK PROFILE WORKSPACE (PARITY WITH INSTAGRAM)
 * ========================================================================= */

import type { NesiaApp } from '../app.js';
import { icon } from '../icons.js';
import {
  DownloadEnqueuePayload,
  ProfileMediaCategory,
  ProfileMediaItem,
  TikTokProfileMetadata
} from '../types.js';
import { escapeHtml, formatCompactNumber, sanitizeMediaUrl } from '../utils.js';

export interface TikTokProfileUiState {
  activeCategory: ProfileMediaCategory | null;
  isLoadingMore: boolean;
  isBulkLoadingAll: boolean;
  isLoggingIn: boolean;
  isLoadingStories: boolean;
}

let activeObserver: IntersectionObserver | null = null;

export function disconnectTikTokObserver(): void {
  if (activeObserver) {
    activeObserver.disconnect();
    activeObserver = null;
  }
}

function isTikTokWebPageUrl(url: string | undefined): boolean {
  if (!url) return false;
  return /tiktok\.com\/@[^/]+\/(video|photo|story)\/\d+/i.test(url);
}

function looksLikeImageUrl(url: string): boolean {
  return /\.(jpe?g|png|webp|gif|heic)(\?|$)/i.test(url) || /photomode|tplv-photomode|tos-.*-i-/i.test(url);
}

export function renderTikTokProfileView(
  app: NesiaApp,
  host: HTMLElement,
  profile: TikTokProfileMetadata,
  ui: TikTokProfileUiState
): void {
  disconnectTikTokObserver();

  const countVideo = profile.items.filter((i) => i.category === 'Reels').length;
  const countPhoto = profile.items.filter((i) => i.category === 'Foto').length;
  const countStory = profile.items.filter((i) => i.category === 'Story').length;
  const feedLoadedCount = countVideo + countPhoto;

  const filtered = profile.items.filter((item) => {
    if (ui.activeCategory && item.category !== ui.activeCategory) return false;
    return true;
  });

  const selectedInView = filtered.filter((i) => i.isSelected);
  const totalSelected = profile.items.filter((i) => i.isSelected);
  const handle = profile.username.startsWith('@') ? profile.username : `@${profile.username}`;
  const avatarUrl = sanitizeMediaUrl(profile.avatarUrl);
  const isFeedTab = ui.activeCategory === null || ui.activeCategory === 'Reels' || ui.activeCategory === 'Foto';

  const wrapper = document.createElement('div');
  wrapper.style.display = 'flex';
  wrapper.style.flexDirection = 'column';
  wrapper.style.gap = '14px';

  wrapper.innerHTML = `
    <!-- Flat Editorial Profile Header -->
    <section class="profile-banner">
      <div class="profile-banner-left">
        <div class="profile-avatar">
          ${icon('user', 24)}
          ${avatarUrl ? `<img src="${escapeHtml(avatarUrl)}" alt="${escapeHtml(handle)}" referrerpolicy="no-referrer" />` : ''}
        </div>
        <div class="profile-info">
          <div class="profile-handle-row">
            <span class="profile-handle">${escapeHtml(handle)}</span>
            ${profile.isVerified ? `<span class="status-pill success">${icon('check-circle', 11)}Verified</span>` : ''}
            ${profile.isPrivate ? `<span class="status-pill amber">${icon('lock', 11)}Private</span>` : ''}
          </div>
          ${profile.nickname && profile.nickname.toLowerCase() !== profile.username.replace(/^@/, '').toLowerCase()
            ? `<span class="profile-fullname">${escapeHtml(profile.nickname)}</span>` : ''}
          <div class="profile-stats tabular-nums">
            <span><strong>${formatCompactNumber(Math.max(profile.videoCount || 0, feedLoadedCount))}</strong> posts</span>
            ${profile.followersCount > 0 ? `<span>·</span><span><strong>${formatCompactNumber(profile.followersCount)}</strong> followers</span>` : ''}
            ${profile.likesCount > 0 ? `<span>·</span><span><strong>${formatCompactNumber(profile.likesCount)}</strong> likes</span>` : ''}
          </div>
          ${profile.biography ? `<p class="profile-bio">${escapeHtml(profile.biography)}</p>` : ''}
        </div>
      </div>

      ${!profile.hasStoriesOrPinnedAccess ? `
        <button id="btnTtConnectAuth" class="btn-ghost btn-sm" type="button" ${ui.isLoggingIn ? 'disabled' : ''}>
          ${icon('key', 14)}
          <span>${ui.isLoggingIn ? 'Opening...' : app.auth.tikTokLoggedIn ? 'Verify Account' : 'Connect Account'}</span>
        </button>
      ` : ''}
    </section>

    <!-- Yomic Underline Sub-Nav Tabs -->
    <section class="subnav-bar">
      <div class="subnav-tabs">
        <button type="button" class="subnav-tab ${ui.activeCategory === null ? 'active' : ''}" data-tt-cat="">
          <span>All</span><span class="subnav-count tabular-nums">${profile.items.length}</span>
        </button>
        <button type="button" class="subnav-tab ${ui.activeCategory === 'Reels' ? 'active' : ''}" data-tt-cat="Reels">
          <span>Videos</span><span class="subnav-count tabular-nums">${countVideo}</span>
        </button>
        <button type="button" class="subnav-tab ${ui.activeCategory === 'Foto' ? 'active' : ''}" data-tt-cat="Foto">
          <span>Photos</span><span class="subnav-count tabular-nums">${countPhoto}</span>
        </button>
        <button type="button" class="subnav-tab ${ui.activeCategory === 'Story' ? 'active' : ''}" data-tt-cat="Story">
          <span>Stories</span><span class="subnav-count tabular-nums">${ui.isLoadingStories ? '…' : countStory}</span>
        </button>
      </div>

      <div class="subnav-actions">
        <button id="btnTtSelectAll" class="btn-ghost btn-sm" type="button">
          ${ui.activeCategory ? 'Select Category' : 'Select All'}
        </button>
        <button id="btnTtClearSel" class="btn-ghost btn-sm" type="button" style="${selectedInView.length > 0 ? '' : 'display:none;'}">Clear</button>
      </div>
    </section>

    <!-- Grid or Session Gate / Empty -->
    ${filtered.length === 0 ? renderTikTokEmptyOrGate(app, profile, ui) : `
      <div class="media-grid ${totalSelected.length > 0 ? 'has-selection' : ''}">
        ${filtered.map((item) => renderTikTokTileHtml(item)).join('')}
      </div>
    `}

    <!-- Infinite Scroll Sentinel & Load Controls -->
    ${isFeedTab && (profile.hasMore || ui.isBulkLoadingAll) ? `
      <div id="tiktokScrollSentinel" class="load-more-footer">
        ${ui.isBulkLoadingAll ? `
          <button id="btnTtStopLoadAll" class="btn-danger btn-sm" type="button">
            ${icon('spinner', 14)}
            <span>Stop Loading (${feedLoadedCount} loaded)</span>
          </button>
        ` : `
          <button id="btnTtLoadMore" class="btn-secondary btn-sm" type="button" ${ui.isLoadingMore ? 'disabled' : ''}>
            ${ui.isLoadingMore ? `${icon('spinner', 14)}<span>Loading more posts...</span>` : `<span>Load More</span>`}
          </button>
          <button id="btnTtLoadAll" class="btn-ghost btn-sm" type="button" ${ui.isLoadingMore ? 'disabled' : ''}>
            <span>Load All Posts</span>
          </button>
        `}
      </div>
    ` : ''}

    <!-- Sticky Batch Action Bar -->
    <div id="ttBatchBar" class="batch-action-bar" style="${totalSelected.length > 0 ? '' : 'display:none;'}">
      <span id="ttBatchSummary" class="batch-action-summary tabular-nums">
        <strong>${totalSelected.length}</strong> ${totalSelected.length === 1 ? 'item' : 'items'} selected across profile
      </span>
      <div class="profile-selection-actions">
        <button id="btnTtDeselectEvery" class="btn-ghost btn-sm" type="button">Deselect All</button>
        <button id="btnTtBatchDownload" class="btn-primary" type="button">
          ${icon('download', 15)}
          <span id="ttBatchBtnLabel">Download ${totalSelected.length} ${totalSelected.length === 1 ? 'Item' : 'Items'}</span>
        </button>
      </div>
    </div>
  `;

  host.appendChild(wrapper);

  wrapper.querySelectorAll<HTMLImageElement>('img').forEach((img) => {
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
          if (res && res.dataUrl) {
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

  // Tabs (with strictly on-demand Stories fetch for Safe Anti-Detection)
  wrapper.querySelectorAll<HTMLButtonElement>('[data-tt-cat]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const cat = btn.dataset.ttCat || '';
      ui.activeCategory = cat ? (cat as ProfileMediaCategory) : null;
      app.renderCurrentView();
      if (ui.activeCategory === 'Story' && !profile.storiesLoaded && !ui.isLoadingStories && profile.hasStoriesOrPinnedAccess) {
        void app.loadTikTokStories();
      }
    });
  });

  // In-place selection sync (zero DOM teardown, zero thumbnail flash)
  const syncSelectionDom = (): void => {
    const selVisible = filtered.filter((i) => i.isSelected).length;
    const selAll = profile.items.filter((i) => i.isSelected);
    const grid = wrapper.querySelector('.media-grid');
    grid?.classList.toggle('has-selection', selAll.length > 0);

    wrapper.querySelectorAll<HTMLElement>('[data-tt-item-id]').forEach((tile) => {
      const id = tile.dataset.ttItemId;
      const item = profile.items.find((i) => i.id === id);
      tile.classList.toggle('selected', Boolean(item?.isSelected));
    });

    const clearBtn = wrapper.querySelector<HTMLElement>('#btnTtClearSel');
    if (clearBtn) clearBtn.style.display = selVisible > 0 ? '' : 'none';

    const batchBar = wrapper.querySelector<HTMLElement>('#ttBatchBar');
    if (batchBar) batchBar.style.display = selAll.length > 0 ? '' : 'none';

    const summary = wrapper.querySelector<HTMLElement>('#ttBatchSummary');
    if (summary) {
      summary.innerHTML = `<strong>${selAll.length}</strong> ${selAll.length === 1 ? 'item' : 'items'} selected across profile`;
    }
    const btnLabel = wrapper.querySelector<HTMLElement>('#ttBatchBtnLabel');
    if (btnLabel) {
      btnLabel.textContent = `Download ${selAll.length} ${selAll.length === 1 ? 'Item' : 'Items'}`;
    }
  };

  // Selection
  wrapper.querySelector('#btnTtSelectAll')?.addEventListener('click', () => {
    filtered.forEach((i) => (i.isSelected = true));
    syncSelectionDom();
  });
  wrapper.querySelector('#btnTtClearSel')?.addEventListener('click', () => {
    filtered.forEach((i) => (i.isSelected = false));
    syncSelectionDom();
  });
  wrapper.querySelector('#btnTtDeselectEvery')?.addEventListener('click', () => {
    profile.items.forEach((i) => (i.isSelected = false));
    syncSelectionDom();
  });

  const proxyLightboxImage = async (url: string): Promise<string | null> => {
    try {
      const res = await app.bridge.invoke<{ dataUrl?: string }>('media:proxy-image', { url });
      return res?.dataUrl || null;
    } catch {
      return null;
    }
  };

  // Checkbox click toggles selection in-place; clicking photo/video opens fullscreen lightbox
  wrapper.querySelectorAll<HTMLElement>('[data-tt-item-id]').forEach((tile) => {
    const id = tile.dataset.ttItemId;
    const item = profile.items.find((i) => i.id === id);
    if (!item) return;

    tile.querySelector<HTMLElement>('.media-tile-check')?.addEventListener('click', (e) => {
      e.stopPropagation();
      item.isSelected = !item.isSelected;
      syncSelectionDom();
    });

    tile.addEventListener('click', async () => {
      // If selection mode is already active (>= 1 selected), clicking any tile toggles selection instead of opening lightbox
      if (profile.items.some((i) => i.isSelected)) {
        item.isSelected = !item.isSelected;
        syncSelectionDom();
        return;
      }

      const hasDirectCarousel = item.carouselUrls && item.carouselUrls.length > 0 && !isTikTokWebPageUrl(item.carouselUrls[0]);
      const hasDirectMedia = Boolean(item.mediaUrl) && !isTikTokWebPageUrl(item.mediaUrl);
      if (!hasDirectCarousel && !hasDirectMedia) {
        tile.style.opacity = '0.72';
        try {
          await app.resolveTikTokItemForLightbox(item);
        } finally {
          tile.style.opacity = '';
        }
      }

      const rawUrls = (item.carouselUrls && item.carouselUrls.length > 0 && !isTikTokWebPageUrl(item.carouselUrls[0]))
        ? item.carouselUrls
        : (!isTikTokWebPageUrl(item.mediaUrl) && item.mediaUrl)
          ? [item.mediaUrl]
          : [item.thumbnailUrl].filter(Boolean);

      const posterUrl = sanitizeMediaUrl(item.thumbnailUrl);
      const slides = rawUrls
        .map((u) => sanitizeMediaUrl(u))
        .filter(Boolean)
        .map((url) => ({
          url,
          poster: posterUrl || undefined,
          isVideo: !looksLikeImageUrl(url) && (item.isVideo || /\.mp4(\?|$)|\/video\/|mime_type=video/i.test(url))
        }));
      if (slides.length === 0) return;

      app.lightbox.open({
        slides,
        startIndex: 0,
        proxyImage: proxyLightboxImage,
        onDownload: (activeSlideIdx) => {
          if (slides.length > 1 && slides[activeSlideIdx]) {
            const active = slides[activeSlideIdx];
            void enqueueSingleTikTokSlide(app, profile, item, active.url, active.isVideo, activeSlideIdx + 1);
          } else {
            void enqueueTikTokItems(app, profile, [item]);
          }
        }
      });
    });
  });

  wrapper.querySelectorAll<HTMLButtonElement>('[data-tt-quick-dl]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      const id = btn.dataset.ttQuickDl;
      const item = profile.items.find((i) => i.id === id);
      if (item) {
        void enqueueTikTokItems(app, profile, [item]);
      }
    });
  });

  // Batch download
  wrapper.querySelector('#btnTtBatchDownload')?.addEventListener('click', () => {
    const selected = profile.items.filter((i) => i.isSelected);
    if (selected.length > 0) {
      void enqueueTikTokItems(app, profile, selected);
    }
  });

  // Auth buttons (banner + gate)
  const triggerAuth = async (): Promise<void> => {
    ui.isLoggingIn = true;
    app.renderCurrentView();
    try {
      const res = await app.loginTikTok();
      if (res.success) {
        await app.reloadTikTokProfileWithSession(res.sessionId);
      }
    } finally {
      ui.isLoggingIn = false;
      app.renderCurrentView();
    }
  };

  wrapper.querySelector('#btnTtConnectAuth')?.addEventListener('click', () => void triggerAuth());
  wrapper.querySelector('#btnTtGateAuth')?.addEventListener('click', () => void triggerAuth());
  wrapper.querySelector('#btnTtGateReload')?.addEventListener('click', () => {
    void app.reloadTikTokProfileWithSession('');
  });

  // Pagination & Safe Load All
  wrapper.querySelector('#btnTtLoadMore')?.addEventListener('click', () => {
    void app.loadMoreTikTokProfileItems();
  });
  wrapper.querySelector('#btnTtLoadAll')?.addEventListener('click', () => {
    void app.startTikTokLoadAll();
  });
  wrapper.querySelector('#btnTtStopLoadAll')?.addEventListener('click', () => {
    void app.cancelTikTokLoadAll();
  });

  // Infinite scroll observer (matching Instagram guard: only on feed tabs with >= 6 items)
  const sentinel = wrapper.querySelector<HTMLElement>('#tiktokScrollSentinel');
  const canAutoObserve = isFeedTab && filtered.length >= 6;
  if (sentinel && canAutoObserve && profile.hasMore && !ui.isLoadingMore && !ui.isBulkLoadingAll) {
    const scrollRoot = document.getElementById('viewContainer');
    activeObserver = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          disconnectTikTokObserver();
          void app.loadMoreTikTokProfileItems();
        }
      },
      { root: scrollRoot, rootMargin: '320px' }
    );
    activeObserver.observe(sentinel);
  }
}

function renderTikTokEmptyOrGate(
  app: NesiaApp,
  profile: TikTokProfileMetadata,
  ui: TikTokProfileUiState
): string {
  if (ui.activeCategory === 'Story' && ui.isLoadingStories) {
    return `
      <div class="empty-state-box">
        <div class="empty-state-icon">${icon('spinner', 32)}</div>
        <div class="empty-state-title">Loading stories...</div>
        <div class="empty-state-desc">Fetching active TikTok stories safely.</div>
      </div>
    `;
  }

  if (ui.activeCategory === 'Story' && !profile.hasStoriesOrPinnedAccess) {
    const loggedIn = app.auth.tikTokLoggedIn;
    return `
      <div class="session-gate-card">
        <div class="empty-state-icon">${icon('key', 22)}</div>
        <div class="empty-state-title">
          ${loggedIn ? 'Session Verification Needed for Stories' : 'Connect TikTok to Unlock Stories'}
        </div>
        <p class="empty-state-desc">
          ${loggedIn
            ? 'TikTok requires re-verification or a fresh sign-in for this session. Open the mini-browser below to verify or switch accounts.'
            : 'TikTok restricts Stories to signed-in accounts. Connect once via the built-in mini-browser (a secondary account is recommended).'}
        </p>
        <div class="empty-state-actions">
          <button id="btnTtGateAuth" class="btn-primary" type="button" ${ui.isLoggingIn ? 'disabled' : ''}>
            ${icon(ui.isLoggingIn ? 'spinner' : 'login', 15)}
            <span>${ui.isLoggingIn ? 'Opening Browser...' : loggedIn ? 'Open Mini-Browser' : 'Connect TikTok Account'}</span>
          </button>
          ${loggedIn ? `<button id="btnTtGateReload" class="btn-secondary" type="button">${icon('refresh', 14)}<span>Reload</span></button>` : ''}
        </div>
      </div>
    `;
  }

  return `
    <div class="empty-state-box">
      <div class="empty-state-icon">${icon('video', 22)}</div>
      <div class="empty-state-title">No Posts in This Category</div>
      <div class="empty-state-desc">Switch categories above or load additional posts from this profile.</div>
    </div>
  `;
}

function renderTikTokTileHtml(item: ProfileMediaItem): string {
  const thumb = sanitizeMediaUrl(item.thumbnailUrl);
  const badge = item.isCarousel
    ? `${item.carouselCount > 0 ? item.carouselCount : ''} Slides`.trim()
    : item.category === 'Story'
      ? 'Story'
      : item.isVideo
        ? 'Video'
        : 'Photo';

  const label = item.title || item.shortcode || badge;
  const carouselIconSvg = `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" aria-hidden="true"><rect x="3" y="3" width="13.5" height="13.5" rx="3.2" fill="currentColor"/><path d="M19.5 8.5V16.8C19.5 18.2912 18.2912 19.5 16.8 19.5H8.5" stroke="currentColor" stroke-width="2" stroke-linecap="round"/></svg>`;
  const indicatorHtml = item.isCarousel
    ? `<span class="media-tile-indicator" title="${escapeHtml(badge)}">${carouselIconSvg}</span>`
    : badge !== 'Video'
      ? `<span class="media-tile-badge" title="${escapeHtml(badge)}">${escapeHtml(badge)}</span>`
      : '';

  return `
    <div class="media-tile ${item.isSelected ? 'selected' : ''}" data-tt-item-id="${escapeHtml(item.id)}" title="${escapeHtml(label)} (${item.isVideo ? 'MP4' : 'JPG'})">
      <div class="media-tile-thumb vertical">
        <span style="color:var(--ink-muted);">${icon(item.isVideo ? 'video' : 'photo', 24)}</span>
        ${thumb ? `<img src="${escapeHtml(thumb)}" alt="" loading="lazy" referrerpolicy="no-referrer" />` : ''}
        <div class="media-tile-check">${icon('check', 12)}</div>
        ${indicatorHtml}
        <button type="button" class="media-tile-quickdl" data-tt-quick-dl="${escapeHtml(item.id)}" title="Download this item">
          ${icon('download', 14)}
        </button>
      </div>
    </div>
  `;
}

async function enqueueSingleTikTokSlide(
  app: NesiaApp,
  profile: TikTokProfileMetadata,
  item: ProfileMediaItem,
  slideUrl: string,
  isVideo: boolean,
  slideNumber: number
): Promise<void> {
  const ext = isVideo ? 'mp4' : 'jpg';
  const author = profile.username;
  const subCat =
    item.category === 'Story'
      ? 'Story'
      : item.category === 'Foto'
        ? 'Photos'
        : 'Video';
  const baseTitle = item.title && !/^\d{12,}$/.test(item.title) ? item.title : `TikTok @${author}`;
  const payload: DownloadEnqueuePayload = {
    url: slideUrl,
    platform: 'TikTok',
    title: `${baseTitle} - Slide ${slideNumber}`,
    author,
    thumbnailUrl: item.thumbnailUrl,
    formatDescription: `TikTok · ${isVideo ? 'Video' : 'Photo'} · Slide ${slideNumber}`,
    extension: ext,
    subCategory: subCat,
    directDownloadUrls: [slideUrl],
    isCarousel: false
  };
  await app.enqueueSingle(payload);
}

async function enqueueTikTokItems(
  app: NesiaApp,
  profile: TikTokProfileMetadata,
  items: ProfileMediaItem[]
): Promise<void> {
  const author = profile.username;
  const payloads: DownloadEnqueuePayload[] = items.map((item) => {
    const ext = item.isVideo ? 'mp4' : 'jpg';
    const suffix = item.shortcode && !/^\d{15,}$/.test(item.shortcode) ? item.shortcode : item.id.slice(0, 8);
    const hasDirectCarousel = item.isCarousel && item.carouselUrls?.length > 0 && !isTikTokWebPageUrl(item.carouselUrls[0]);
    const hasDirectSingle = Boolean(item.mediaUrl) && !isTikTokWebPageUrl(item.mediaUrl) && !item.isCarousel;
    const directUrls = hasDirectCarousel
      ? item.carouselUrls
      : hasDirectSingle
        ? [item.mediaUrl]
        : [];

    const subCat =
      item.category === 'Foto'
        ? 'Photos'
        : item.category === 'Story'
          ? 'Story'
          : item.category === 'Highlight'
            ? 'Pinned'
            : 'Video';

    const formatDesc = item.isCarousel
      ? `TikTok · Carousel (${Math.max(item.carouselCount, directUrls.length)} Files)`
      : `TikTok · ${subCat} · ${item.isVideo ? 'MP4' : 'JPG'}`;

    const sourceUrl = isTikTokWebPageUrl(item.mediaUrl)
      ? item.mediaUrl
      : `https://www.tiktok.com/@${author}/${item.isVideo ? 'video' : 'photo'}/${item.shortcode || item.id}`;

    return {
      url: sourceUrl,
      platform: 'TikTok',
      title: item.title || `TikTok @${author} - ${suffix}`,
      author,
      thumbnailUrl: item.thumbnailUrl,
      formatDescription: formatDesc,
      extension: ext,
      subCategory: subCat,
      directDownloadUrls: directUrls,
      isCarousel: item.isCarousel
    };
  });

  await app.enqueueBatch(payloads);
}
